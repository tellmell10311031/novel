# サブモニター全画面フォトビューア (Windows PowerShell 5.1 + .NET Framework 標準のみ)
param(
    [Parameter(Position = 0)]
    [string]$Folder = (Join-Path $env:USERPROFILE 'Documents\mitene-backup\mitene_photos'),
    [int]$Seconds = 30,      # 写真を表示する秒数 (動画は最後まで再生)
    [int]$Threshold = 6,     # 似ているとみなす距離 (大きいほど広くまとめる)
    [int]$Monitor = 0        # 0=自動(メイン以外を優先) / 1,2,...=モニター番号を指定
)

$ErrorActionPreference = 'Stop'

try {
    $here = Split-Path -Parent $MyInvocation.MyCommand.Path

    Add-Type -AssemblyName System.Windows.Forms, System.Drawing, PresentationFramework, PresentationCore, WindowsBase
    Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition ([IO.File]::ReadAllText((Join-Path $here 'Grouper.cs')))

    # ピクセル単位で画面サイズを扱うため、最初に DPI 対応にする
    [NativeWin]::EnableDpiAware()

    if (-not (Test-Path -LiteralPath $Folder -PathType Container)) {
        Write-Host "写真フォルダが見つかりません: $Folder" -ForegroundColor Red
        Write-Host '例: run.bat "D:\写真フォルダ"'
        exit 1
    }

    # ---- 1. 走査 ----
    Write-Host "フォルダを調べています: $Folder"
    $scan = [Grouper]::Scan($Folder)
    Write-Host ("  ファイル総数: {0} 件 / 写真: {1} 件 / 動画: {2} 件" -f $scan.TotalFiles, $scan.PhotoCount, $scan.VideoCount)
    if ($scan.SniffedCount -gt 0) { Write-Host ("  拡張子が不明で、中身から判定したもの: {0} 件" -f $scan.SniffedCount) }
    if ($scan.UnreadableDirs -gt 0) { Write-Host ("  読めなかったフォルダ: {0} 件" -f $scan.UnreadableDirs) -ForegroundColor Yellow }
    if ($scan.UnreadableFiles -gt 0) { Write-Host ("  読めなかったファイル: {0} 件" -f $scan.UnreadableFiles) -ForegroundColor Yellow }
    if ($scan.SkippedByExt.Count -gt 0) {
        $skipText = ($scan.SkippedByExt.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 15 | ForEach-Object { '{0}={1}' -f $_.Key, $_.Value }) -join ' / '
        Write-Host "  写真・動画ではないため対象外 (拡張子=件数): $skipText"
    }
    if ($scan.Entries.Count -eq 0) {
        Write-Host '表示できる写真・動画がありません。' -ForegroundColor Red
        exit 1
    }

    # ---- 2. 似たカットのグループ化 (ハッシュはキャッシュ再利用) ----
    $cacheDir = Join-Path $env:LOCALAPPDATA 'desktop-photo-pet'
    $cacheFile = Join-Path $cacheDir 'hash-cache.tsv'
    [Grouper]::Start($scan.Entries, $cacheFile, $Threshold)
    while (-not [Grouper]::Finished) {
        $tot = [Grouper]::Total
        $dn = [Grouper]::Done
        if ($tot -gt 0) {
            Write-Progress -Activity '似ているカットを調べています (初回のみ時間がかかります)' -Status ("{0} / {1} 枚  (失敗 {2})" -f $dn, $tot, [Grouper]::NewFailed) -PercentComplete ([Math]::Min(100, [int](100.0 * $dn / $tot)))
        }
        Start-Sleep -Milliseconds 400
    }
    Write-Progress -Activity '似ているカットを調べています' -Completed
    if ([Grouper]::Error -ne '') { throw ('グループ化に失敗しました: ' + [Grouper]::Error) }

    $groups = [Grouper]::Groups
    Write-Host ("  キャッシュを再利用: {0} 枚 / 新しく計算: {1} 枚" -f [Grouper]::CacheHits, [Grouper]::Total)
    Write-Host ("  計算に失敗した写真: {0} 枚 (1枚ずつ別グループとして扱います)" -f [Grouper]::FailedTotal)
    foreach ($ex in [Grouper]::FailedExamples) { Write-Host "    例: $ex" }
    Write-Host ("  グループ数: {0}" -f $groups.Count)
    if ($groups.Count -eq 0) { Write-Host '表示できるものがありません。' -ForegroundColor Red; exit 1 }

    # ---- 3. 表示するモニターを決める ----
    $screens = [System.Windows.Forms.Screen]::AllScreens
    $target = $null
    if ($Monitor -ge 1 -and $Monitor -le $screens.Count) {
        $target = $screens[$Monitor - 1]
    } else {
        $target = $screens | Where-Object { -not $_.Primary } | Select-Object -First 1
        if ($null -eq $target) { $target = [System.Windows.Forms.Screen]::PrimaryScreen }
    }
    $b = $target.Bounds
    Write-Host ("  表示するモニター: {0} ({1}x{2}){3}" -f $target.DeviceName, $b.Width, $b.Height, $(if ($target.Primary) { ' ※メインのモニター' } else { '' }))
    Write-Host '  終了: Esc または Q / 次へ: クリック・Space・→ / 右クリックでメニュー'

    # ---- 4. ウィンドウ ----
    $win = New-Object System.Windows.Window
    $win.WindowStyle = 'None'
    $win.ResizeMode = 'NoResize'
    $win.ShowInTaskbar = $false
    $win.Topmost = $true
    $win.Background = [System.Windows.Media.Brushes]::Black
    $win.WindowStartupLocation = 'Manual'
    $win.Left = $b.X
    $win.Top = $b.Y
    $win.Width = $b.Width
    $win.Height = $b.Height

    $grid = New-Object System.Windows.Controls.Grid
    $grid.Background = [System.Windows.Media.Brushes]::Black
    $img = New-Object System.Windows.Controls.Image
    $img.Stretch = 'Uniform'
    $media = New-Object System.Windows.Controls.MediaElement
    $media.LoadedBehavior = 'Manual'
    $media.UnloadedBehavior = 'Manual'
    $media.Stretch = 'Uniform'
    $media.Visibility = 'Collapsed'
    [void]$grid.Children.Add($img)
    [void]$grid.Children.Add($media)
    $win.Content = $grid

    $rnd = New-Object System.Random
    $st = @{
        Recent  = New-Object 'System.Collections.Generic.List[int]'
        Bad     = New-Object 'System.Collections.Generic.HashSet[string]'
        Clock   = [System.Diagnostics.Stopwatch]::StartNew()
        IsVideo = $false
        Opened  = $false
        Skipped = 0
    }

    # グループを均等に選び、その中の1枚を毎回ランダムに選ぶ (直近5グループは避ける)
    function Pick-File {
        $n = $groups.Count
        for ($t = 0; $t -lt 60; $t++) {
            $gi = $rnd.Next($n)
            if ($n -gt 6 -and $st.Recent.Contains($gi)) { continue }
            $good = @($groups[$gi] | Where-Object { -not $st.Bad.Contains($_.Path) })
            if ($good.Count -eq 0) { continue }
            $st.Recent.Add($gi)
            if ($st.Recent.Count -gt 5) { $st.Recent.RemoveAt(0) }
            return $good[$rnd.Next($good.Count)]
        }
        return $null
    }

    function Load-Photo([string]$path) {
        $fs = [System.IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
        try {
            $frame = [System.Windows.Media.Imaging.BitmapFrame]::Create($fs, 'None', 'OnLoad')
        } finally { $fs.Dispose() }
        $angle = 0
        try {
            $o = [int]$frame.Metadata.GetQuery('/app1/ifd/{ushort=274}')
            if ($o -eq 6) { $angle = 90 } elseif ($o -eq 3) { $angle = 180 } elseif ($o -eq 8) { $angle = 270 }
        } catch { }
        if ($angle -eq 0) { return $frame }
        $tb = New-Object System.Windows.Media.Imaging.TransformedBitmap
        $tb.BeginInit()
        $tb.Source = $frame
        $tb.Transform = New-Object System.Windows.Media.RotateTransform($angle)
        $tb.EndInit()
        return $tb
    }

    # 表示できたら $true。動画は非同期なので開始できた時点で $true
    function Show-Item($f) {
        $media.Stop()
        $media.Source = $null
        if (-not (Test-Path -LiteralPath $f.Path)) { return $false }
        if ($f.IsVideo) {
            $st.IsVideo = $true
            $st.Opened = $false
            $img.Source = $null
            $img.Visibility = 'Collapsed'
            $media.Visibility = 'Visible'
            $media.Source = New-Object System.Uri($f.Path)
            $media.Play()
        } else {
            try { $bmp = Load-Photo $f.Path } catch { return $false }
            $st.IsVideo = $false
            $media.Visibility = 'Collapsed'
            $img.Source = $bmp
            $img.Visibility = 'Visible'
        }
        $st.Current = $f
        $st.Clock.Restart()
        return $true
    }

    function Show-Next {
        for ($i = 0; $i -lt 100; $i++) {
            $f = Pick-File
            if ($null -eq $f) { break }
            if (Show-Item $f) { return }
            [void]$st.Bad.Add($f.Path)
            $st.Skipped++
        }
        $win.Close()
    }

    $place = {
        $h = (New-Object System.Windows.Interop.WindowInteropHelper($win)).Handle
        [NativeWin]::PlaceTopmost($h, $b.X, $b.Y, $b.Width, $b.Height)
    }
    $win.Add_SourceInitialized($place)
    $win.Add_ContentRendered({
        & $place
        $win.Activate() | Out-Null
        Show-Next
        $timer.Start()
    })

    $media.Add_MediaOpened({ $st.Opened = $true })
    $media.Add_MediaEnded({ Show-Next })
    $media.Add_MediaFailed({
        if ($st.Current) { [void]$st.Bad.Add($st.Current.Path) }
        $st.Skipped++
        Show-Next
    })

    $win.Add_MouseLeftButtonDown({ Show-Next })
    $win.Add_KeyDown({
        param($s, $e)
        $k = [string]$e.Key
        if ($k -eq 'Escape' -or $k -eq 'Q') { $win.Close() }
        elseif ($k -eq 'Space' -or $k -eq 'Right' -or $k -eq 'Return') { Show-Next }
    })

    $menu = New-Object System.Windows.Controls.ContextMenu
    $mNext = New-Object System.Windows.Controls.MenuItem
    $mNext.Header = '次へ'
    $mNext.Add_Click({ Show-Next })
    $mExit = New-Object System.Windows.Controls.MenuItem
    $mExit.Header = '終了'
    $mExit.Add_Click({ $win.Close() })
    [void]$menu.Items.Add($mNext)
    [void]$menu.Items.Add($mExit)
    $win.ContextMenu = $menu

    # 写真は $Seconds 秒で次へ。動画は最後まで再生してから次へ (開けないまま15秒たったら飛ばす)
    $timer = New-Object System.Windows.Threading.DispatcherTimer
    $timer.Interval = [TimeSpan]::FromMilliseconds(250)
    $timer.Add_Tick({
        if ($st.IsVideo) {
            if (-not $st.Opened -and $st.Clock.Elapsed.TotalSeconds -gt 15) {
                if ($st.Current) { [void]$st.Bad.Add($st.Current.Path) }
                $st.Skipped++
                Show-Next
            }
        } elseif ($st.Clock.Elapsed.TotalSeconds -ge $Seconds) {
            Show-Next
        }
    })

    $win.Add_Closed({
        $timer.Stop()
        $media.Stop()
        $media.Source = $null
    })

    [void]$win.ShowDialog()
    if ($st.Skipped -gt 0) { Write-Host ("表示できず飛ばしたファイル: {0} 件" -f $st.Skipped) }
}
catch {
    Write-Host ('エラー: ' + $_.Exception.Message) -ForegroundColor Red
    if ($_.InvocationInfo) { Write-Host $_.InvocationInfo.PositionMessage }
    exit 1
}
