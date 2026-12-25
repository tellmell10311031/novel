param(
    [string]$Folder = (Join-Path $env:USERPROFILE 'Documents\mitene-backup\mitene_photos'),
    [int]$Seconds = 30,
    [int]$Threshold = 6,
    [int]$MaxSize = 480,
    [int]$Speed = 25,
    [switch]$Sound
)

$ErrorActionPreference = 'Stop'

function Stop-WithMessage($msg) {
    Write-Host ''
    Write-Host $msg -ForegroundColor Red
    exit 1
}

try {
    if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
        Stop-WithMessage '「run.bat」から起動してください(PowerShell を -STA で起動する必要があります)。'
    }

    Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
    Add-Type -AssemblyName System.Drawing

    # ---- C# 部分のコンパイル ----
    if (-not ('Grouper' -as [type])) {
        $src = [IO.File]::ReadAllText((Join-Path $(if ($env:DPP_DIR) { $env:DPP_DIR } else { $PSScriptRoot }) 'Grouper.cs'), [Text.Encoding]::UTF8)
        try {
            Add-Type -TypeDefinition $src -ReferencedAssemblies 'System.Drawing'
        } catch {
            Stop-WithMessage ("Grouper.cs のコンパイルに失敗しました: " + $_.Exception.Message)
        }
    }

    # ---- フォルダ確認 ----
    Write-Host "対象フォルダ: $Folder"
    if (-not (Test-Path -LiteralPath $Folder -PathType Container)) {
        Stop-WithMessage ("フォルダが見つかりません: $Folder`n" +
            "run.bat の後ろにフォルダを付けて起動してください。例: run.bat `"D:\photos`"")
    }

    # ---- 走査 ----
    Write-Host 'ファイルを探しています...'
    $scan = [Grouper]::Scan($Folder)
    Write-Host ("  写真: {0}件 / 動画: {1}件" -f $scan.Images.Count, $scan.Videos.Count)
    if ($scan.DirErrors -gt 0) { Write-Host ("  読めなかったフォルダ: {0}件" -f $scan.DirErrors) -ForegroundColor Yellow }
    if ($scan.FileErrors -gt 0) { Write-Host ("  読めなかったファイル: {0}件" -f $scan.FileErrors) -ForegroundColor Yellow }
    if ($scan.Skipped.Count -gt 0) {
        $total = 0
        foreach ($v in $scan.Skipped.Values) { $total += $v }
        Write-Host ("  写真・動画ではないため対象外: {0}件(拡張子別の上位)" -f $total)
        $scan.Skipped.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 10 | ForEach-Object {
            $name = $_.Key
            if ($name -eq '') { $name = '(拡張子なし)' }
            Write-Host ("    {0} : {1}件" -f $name, $_.Value)
        }
    }
    if (($scan.Images.Count + $scan.Videos.Count) -eq 0) {
        Stop-WithMessage '表示できる写真・動画が見つかりませんでした。'
    }

    # ---- 似ているか調べる(キャッシュ再利用) ----
    $cacheDir = Join-Path $env:LOCALAPPDATA 'desktop-photo-pet'
    $cachePath = Join-Path $cacheDir 'hash-cache.tsv'
    $job = [Grouper]::CreateJob($scan, $cachePath)
    Write-Host ("似ているか調べる計算: 前回の結果を再利用 {0}枚 / 新たに計算 {1}枚" -f $job.FromCache, $job.Total)
    if ($job.Total -gt 0) {
        Write-Host '  初回は時間がかかります。途中で閉じても、次回は続きから始まります。'
        $job.Start()
        $lastSave = Get-Date
        while ($job.Running) {
            Start-Sleep -Milliseconds 500
            Write-Host -NoNewline ("`r  計算中... {0} / {1}  (失敗 {2})   " -f $job.Done, $job.Total, $job.Failed)
            if (((Get-Date) - $lastSave).TotalSeconds -ge 60) {
                $job.Save()
                $lastSave = Get-Date
            }
        }
        Write-Host ("`r  計算完了: {0} / {1}                              " -f $job.Done, $job.Total)
        $job.Save()
    }
    if ($job.Failed -gt 0) {
        Write-Host ("  計算に失敗した写真: {0}枚(1枚ずつ別のグループとして扱い、続行します)" -f $job.Failed) -ForegroundColor Yellow
        foreach ($s in $job.ErrorSamples) { Write-Host "    例: $s" }
    }

    $res = $job.GetGroups($Threshold)
    $groups = @($res.Groups)
    Write-Host ("グループ数: {0}(写真 {1} グループ + 動画 {2}本)" -f $groups.Count, $res.ImageGroups, $scan.Videos.Count)
    if ($groups.Count -eq 0) { Stop-WithMessage '表示できる候補がありません。' }

    $videoSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($v in $scan.Videos) { [void]$videoSet.Add($v) }

    Write-Host ''
    Write-Host '表示を始めます。クリックで次へ / 右クリックで終了メニュー / Esc で終了'

    # ---- ウィンドウ ----
    $rand = New-Object Random
    $script:recent = New-Object System.Collections.ArrayList
    $script:skippedCount = 0
    $script:consecutiveFails = 0
    $script:vx = 0.0
    $script:vy = 0.0

    $win = New-Object Windows.Window
    $win.WindowStyle = 'None'
    $win.ResizeMode = 'NoResize'
    $win.AllowsTransparency = $true
    $win.Background = [Windows.Media.Brushes]::Black
    $win.Topmost = $true
    $win.ShowActivated = $false
    $win.Title = 'desktop-photo-pet'
    $win.WindowStartupLocation = 'Manual'
    $win.Opacity = 0
    $win.Width = $MaxSize
    $win.Height = [Math]::Round($MaxSize * 0.75)

    $wa = [Windows.SystemParameters]::WorkArea
    $win.Left = $wa.Left + ($wa.Width - $win.Width) * $rand.NextDouble()
    $win.Top = $wa.Top + ($wa.Height - $win.Height) * $rand.NextDouble()
    $angle = $rand.NextDouble() * 2 * [Math]::PI
    $script:vx = [Math]::Cos($angle) * $Speed
    $script:vy = [Math]::Sin($angle) * $Speed

    $grid = New-Object Windows.Controls.Grid
    $img = New-Object Windows.Controls.Image
    $img.Stretch = 'Uniform'
    $me = New-Object Windows.Controls.MediaElement
    $me.LoadedBehavior = 'Manual'
    $me.UnloadedBehavior = 'Manual'
    $me.Stretch = 'Uniform'
    $me.Visibility = 'Collapsed'
    if ($Sound) { $me.Volume = 0.5 } else { $me.Volume = 0 }
    [void]$grid.Children.Add($img)
    [void]$grid.Children.Add($me)
    $win.Content = $grid

    $photoTimer = New-Object Windows.Threading.DispatcherTimer
    $photoTimer.Interval = [TimeSpan]::FromSeconds($Seconds)
    $watchdog = New-Object Windows.Threading.DispatcherTimer
    $watchdog.Interval = [TimeSpan]::FromSeconds(20)
    $moveTimer = New-Object Windows.Threading.DispatcherTimer
    $moveTimer.Interval = [TimeSpan]::FromMilliseconds(33)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $script:lastMs = 0

    function Pick-File {
        $n = $groups.Count
        $limit = [Math]::Min(5, [int][Math]::Floor($n / 2))
        do { $gi = $rand.Next($n) } while ($script:recent.Contains($gi))
        [void]$script:recent.Add($gi)
        while ($script:recent.Count -gt $limit) { $script:recent.RemoveAt(0) }
        $g = $groups[$gi]
        return $g[$rand.Next($g.Length)]
    }

    function Set-Fit($w, $h) {
        if ($w -le 0 -or $h -le 0) { $w = 4; $h = 3 }
        $scale = $MaxSize / [Math]::Max($w, $h)
        $win.Width = [Math]::Max(120, [Math]::Round($w * $scale))
        $win.Height = [Math]::Max(90, [Math]::Round($h * $scale))
        $area = [Windows.SystemParameters]::WorkArea
        if ($win.Left + $win.Width -gt $area.Right) { $win.Left = [Math]::Max($area.Left, $area.Right - $win.Width) }
        if ($win.Top + $win.Height -gt $area.Bottom) { $win.Top = [Math]::Max($area.Top, $area.Bottom - $win.Height) }
    }

    function Start-Fade {
        $anim = New-Object Windows.Media.Animation.DoubleAnimation
        $anim.From = 0.0
        $anim.To = 1.0
        $anim.Duration = New-Object Windows.Duration ([TimeSpan]::FromSeconds(1.5))
        $win.BeginAnimation([Windows.Window]::OpacityProperty, $anim)
    }

    function Get-Rotation($path) {
        # EXIF の向き(JPEG のみ)。読めなければ回転なし。
        try {
            $ext = [IO.Path]::GetExtension($path).ToLowerInvariant()
            if ($ext -ne '.jpg' -and $ext -ne '.jpeg' -and $ext -ne '.jpe' -and $ext -ne '.jfif') { return 0 }
            $fs = [IO.File]::OpenRead($path)
            try {
                $f = [Windows.Media.Imaging.BitmapFrame]::Create($fs, 'DelayCreation', 'None')
                $o = $f.Metadata.GetQuery('/app1/ifd/{ushort=274}')
                switch ([int]$o) { 3 { return 180 } 6 { return 90 } 8 { return 270 } default { return 0 } }
            } finally { $fs.Dispose() }
        } catch { return 0 }
    }

    function Load-Image($path) {
        $fs = [IO.File]::OpenRead($path)
        try {
            $bi = New-Object Windows.Media.Imaging.BitmapImage
            $bi.BeginInit()
            $bi.CacheOption = 'OnLoad'
            $bi.DecodePixelWidth = 960
            $bi.StreamSource = $fs
            $bi.EndInit()
            $bi.Freeze()
        } finally { $fs.Dispose() }
        $src = $bi
        $rot = Get-Rotation $path
        if ($rot -ne 0) {
            try {
                $tb = New-Object Windows.Media.Imaging.TransformedBitmap
                $tb.BeginInit()
                $tb.Source = $bi
                $tb.Transform = New-Object Windows.Media.RotateTransform ([double]$rot)
                $tb.EndInit()
                $tb.Freeze()
                $src = $tb
            } catch { $src = $bi }
        }
        return $src
    }

    function Stop-Media {
        $photoTimer.Stop()
        $watchdog.Stop()
        try { $me.Stop(); $me.Close() } catch { }
        $me.Visibility = 'Collapsed'
    }

    function Show-Next {
        Stop-Media
        for ($t = 0; $t -lt 30; $t++) {
            $path = Pick-File
            if ($videoSet.Contains($path)) {
                $img.Source = $null
                $me.Visibility = 'Visible'
                $script:videoOpened = $false
                try {
                    $me.Source = New-Object Uri ($path)
                    $me.Play()
                    $watchdog.Start()
                    return
                } catch {
                    $script:skippedCount++
                    continue
                }
            } else {
                try {
                    $src = Load-Image $path
                } catch {
                    $script:skippedCount++
                    continue
                }
                $img.Source = $src
                Set-Fit $src.PixelWidth $src.PixelHeight
                Start-Fade
                $script:consecutiveFails = 0
                $photoTimer.Start()
                return
            }
        }
        Write-Host '表示できるファイルが見つからないため終了します。'
        $win.Close()
    }

    function Skip-Current {
        $script:skippedCount++
        $script:consecutiveFails++
        if ($script:consecutiveFails -gt 50) {
            Write-Host '動画が続けて再生できないため終了します。'
            $win.Close()
            return
        }
        Show-Next
    }

    $photoTimer.Add_Tick({ Show-Next })
    $watchdog.Add_Tick({ $watchdog.Stop(); Skip-Current })
    $me.Add_MediaOpened({
        $watchdog.Stop()
        $script:consecutiveFails = 0
        Set-Fit $me.NaturalVideoWidth $me.NaturalVideoHeight
        Start-Fade
    })
    $me.Add_MediaEnded({ Show-Next })
    $me.Add_MediaFailed({ param($s, $e) $e.Handled = $true; Skip-Current })

    $moveTimer.Add_Tick({
        $now = $clock.ElapsedMilliseconds
        $dt = ($now - $script:lastMs) / 1000.0
        $script:lastMs = $now
        if ($dt -gt 0.25) { $dt = 0.25 }
        $area = [Windows.SystemParameters]::WorkArea
        $x = $win.Left + $script:vx * $dt
        $y = $win.Top + $script:vy * $dt
        if ($x -lt $area.Left) { $x = $area.Left; $script:vx = [Math]::Abs($script:vx) }
        elseif ($x + $win.Width -gt $area.Right) { $x = $area.Right - $win.Width; $script:vx = -[Math]::Abs($script:vx) }
        if ($y -lt $area.Top) { $y = $area.Top; $script:vy = [Math]::Abs($script:vy) }
        elseif ($y + $win.Height -gt $area.Bottom) { $y = $area.Bottom - $win.Height; $script:vy = -[Math]::Abs($script:vy) }
        $win.Left = $x
        $win.Top = $y
    })

    $win.Add_MouseLeftButtonDown({ Show-Next })
    $win.Add_KeyDown({ param($s, $e) if ($e.Key -eq 'Escape') { $win.Close() } })

    $menu = New-Object Windows.Controls.ContextMenu
    $miNext = New-Object Windows.Controls.MenuItem
    $miNext.Header = '次へ'
    $miNext.Add_Click({ Show-Next })
    $miExit = New-Object Windows.Controls.MenuItem
    $miExit.Header = '終了'
    $miExit.Add_Click({ $win.Close() })
    [void]$menu.Items.Add($miNext)
    [void]$menu.Items.Add($miExit)
    $win.ContextMenu = $menu

    $win.Add_Loaded({
        $script:lastMs = $clock.ElapsedMilliseconds
        $moveTimer.Start()
        Show-Next
    })
    $win.Add_Closed({
        $moveTimer.Stop()
        Stop-Media
    })

    [void]$win.ShowDialog()
    if ($script:skippedCount -gt 0) {
        Write-Host ("表示できず飛ばしたファイル: {0}件" -f $script:skippedCount)
    }
}
catch {
    Write-Host ''
    Write-Host ("エラー: " + $_.Exception.Message) -ForegroundColor Red
    Write-Host $_.ScriptStackTrace
    exit 1
}
