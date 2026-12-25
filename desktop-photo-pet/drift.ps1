param(
    [string]$Folder = '',
    [int]$Seconds = 30,
    [int]$Threshold = 6,
    [int]$Size = 420
)

$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Drawing

# 既定のフォルダ: C:\Users\<ユーザー>\Documents\mitene-backup\mitene_photos
# (OneDrive 配下の「ドキュメント」ではなく、ユーザーフォルダ直下の Documents を見ます)
if (-not $Folder) {
    $Folder = Join-Path $env:USERPROFILE 'Documents\mitene-backup\mitene_photos'
}

if (-not (Test-Path -LiteralPath $Folder -PathType Container)) {
    Write-Host "写真フォルダが見つかりません: $Folder" -ForegroundColor Red
    Write-Host 'フォルダを指定して起動してください。例:  run.bat -Folder "D:\photos"'
    Read-Host 'Enter キーで閉じます'
    exit 1
}

$src = Get-Content -LiteralPath (Join-Path $env:DPP_DIR 'Grouper.cs') -Raw -Encoding UTF8
if (-not ('Grouper' -as [type])) {
    Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing
}

# ---------- 走査 ----------
Write-Host "写真フォルダ: $Folder"
Write-Host '写真・動画を探しています...'
$scan = [Grouper]::Scan($Folder)
$total = $scan.Photos.Count + $scan.Videos.Count
Write-Host ("写真・動画: {0}件 (写真 {1} / 動画 {2})" -f $total, $scan.Photos.Count, $scan.Videos.Count)
if ($scan.Skipped.Count -gt 0) {
    $skipTotal = 0
    foreach ($v in $scan.Skipped.Values) { $skipTotal += $v }
    Write-Host ("対象外にしたファイル: {0}件 (拡張子ごとの内訳)" -f $skipTotal) -ForegroundColor Yellow
    $scan.Skipped.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 15 | ForEach-Object {
        Write-Host ("    {0} : {1}件" -f $_.Key, $_.Value)
    }
}
if ($scan.DirErrors -gt 0) {
    Write-Host ("読めなかったフォルダ/一覧: {0}か所 (飛ばして続行)" -f $scan.DirErrors) -ForegroundColor Yellow
}
if ($total -eq 0) {
    Write-Host '表示できる写真・動画が見つかりませんでした。' -ForegroundColor Red
    Read-Host 'Enter キーで閉じます'
    exit 1
}

# ---------- グループ化 (キャッシュ再利用) ----------
$cacheDir = Join-Path $env:LOCALAPPDATA 'desktop-photo-pet'
$cachePath = Join-Path $cacheDir 'hash-cache.tsv'
$task = [Grouper]::BuildAsync($scan.Photos, $scan.Videos, $cachePath, $Threshold)
$lastShown = -1
while (-not $task.IsCompleted) {
    Start-Sleep -Milliseconds 700
    $d = [Grouper]::Done; $t = [Grouper]::Total
    if ($t -gt 0 -and $d -ne $lastShown) {
        Write-Host ("似ているか調べるための計算: {0} / {1}枚" -f $d, $t)
        $lastShown = $d
    }
}
if ($task.IsFaulted) {
    $ex = $task.Exception.Flatten().InnerException
    Write-Host ("グループ化に失敗しました: {0}" -f $ex.Message) -ForegroundColor Red
    Read-Host 'Enter キーで閉じます'
    exit 1
}
$res = $task.Result
Write-Host ("似ているかの計算: 新規 {0}枚 / キャッシュ再利用 {1}枚" -f $res.Computed, $res.Reused)
if ($res.HashFailed -gt 0) {
    Write-Host ("計算に失敗した写真: {0}枚 (壊れた/未対応の形式。飛ばして続行し、1枚ずつ別扱いにします)" -f $res.HashFailed) -ForegroundColor Yellow
}
$groups = $res.Groups.ToArray()
$videoSet = $res.VideoSet
Write-Host ("グループ数: {0}" -f $groups.Count)
if ($groups.Count -eq 0) { Read-Host 'Enter キーで閉じます'; exit 1 }

# ---------- 抽選: グループを均等に選び、グループ内は毎回ランダムに1枚 ----------
$rng = New-Object System.Random
$recent = New-Object System.Collections.Generic.Queue[int]
$recentMax = [Math]::Min(5, [int]($groups.Count / 2))
function Pick-File {
    $gi = 0
    for ($k = 0; $k -lt 20; $k++) {
        $gi = $rng.Next($groups.Count)
        if (-not $recent.Contains($gi)) { break }
    }
    $recent.Enqueue($gi)
    while ($recent.Count -gt $recentMax -and $recent.Count -gt 0) { [void]$recent.Dequeue() }
    $g = $groups[$gi]
    return $g[$rng.Next($g.Length)]
}

# ---------- 表示ウィンドウ ----------
$wa = [System.Windows.SystemParameters]::WorkArea
$win = New-Object System.Windows.Window
$win.WindowStyle = 'None'
$win.ResizeMode = 'NoResize'
$win.Topmost = $true
$win.ShowInTaskbar = $false
$win.AllowsTransparency = $true
$win.Background = [System.Windows.Media.Brushes]::Black
$win.Width = $Size; $win.Height = $Size
$win.WindowStartupLocation = 'Manual'

$grid = New-Object System.Windows.Controls.Grid
$img = New-Object System.Windows.Controls.Image
$img.Stretch = 'Uniform'
$media = New-Object System.Windows.Controls.MediaElement
$media.LoadedBehavior = 'Manual'
$media.UnloadedBehavior = 'Manual'
$media.Stretch = 'Uniform'
[void]$grid.Children.Add($img)
[void]$grid.Children.Add($media)
$win.Content = $grid

$menu = New-Object System.Windows.Controls.ContextMenu
$miNext = New-Object System.Windows.Controls.MenuItem; $miNext.Header = '次へ'
$miExit = New-Object System.Windows.Controls.MenuItem; $miExit.Header = '終了'
[void]$menu.Items.Add($miNext); [void]$menu.Items.Add($miExit)
$win.ContextMenu = $menu

$script:x = $wa.Left + $rng.NextDouble() * [Math]::Max(1, $wa.Width - $Size)
$script:y = $wa.Top + $rng.NextDouble() * [Math]::Max(1, $wa.Height - $Size)
$script:vx = 0.6 * $(if ($rng.Next(2)) { 1 } else { -1 })
$script:vy = 0.4 * $(if ($rng.Next(2)) { 1 } else { -1 })
$script:isVideo = $false
$script:failStreak = 0

function Fit-Window([double]$w, [double]$h) {
    if ($w -le 0 -or $h -le 0) { $w = 16; $h = 9 }
    $s = [Math]::Min($Size / $w, $Size / $h)
    $win.Width = [Math]::Max(120, $w * $s)
    $win.Height = [Math]::Max(120, $h * $s)
}

function Fade-In {
    $a = New-Object System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0, [TimeSpan]::FromSeconds(1.5))
    $win.BeginAnimation([System.Windows.Window]::OpacityProperty, $a)
}

$photoTimer = New-Object System.Windows.Threading.DispatcherTimer
$photoTimer.Interval = [TimeSpan]::FromSeconds($Seconds)
$openTimer = New-Object System.Windows.Threading.DispatcherTimer   # 動画が開けないときの保険
$openTimer.Interval = [TimeSpan]::FromSeconds(20)

function Show-Next {
    $photoTimer.Stop(); $openTimer.Stop()
    try { $media.Stop() } catch { }
    $media.Source = $null
    $img.Source = $null

    for ($try = 0; $try -lt 30; $try++) {
        $path = Pick-File
        $script:isVideo = $videoSet.Contains($path)
        try {
            if ($script:isVideo) {
                $u = $path.Replace('%', '%25').Replace('#', '%23')
                $media.Source = New-Object System.Uri($u)
                $media.Play()
                $openTimer.Start()   # 開けたら MediaOpened でサイズ調整・フェードイン
                return
            } else {
                $fs = [System.IO.File]::OpenRead($path)
                try {
                    $bmp = New-Object System.Windows.Media.Imaging.BitmapImage
                    $bmp.BeginInit()
                    $bmp.CacheOption = 'OnLoad'
                    $bmp.StreamSource = $fs
                    $bmp.EndInit()
                    $bmp.Freeze()
                } finally { $fs.Close() }
                $img.Source = $bmp
                Fit-Window $bmp.PixelWidth $bmp.PixelHeight
                Fade-In
                $photoTimer.Start()
                return
            }
        } catch {
            # 開けない写真・動画は飛ばして次を選ぶ
            continue
        }
    }
    Write-Host '表示できるファイルが見つかりませんでした。' -ForegroundColor Red
    $win.Close()
}

$photoTimer.add_Tick({ Show-Next })
$openTimer.add_Tick({ Show-Next })
$media.add_MediaOpened({
    $openTimer.Stop()
    Fit-Window $media.NaturalVideoWidth $media.NaturalVideoHeight
    Fade-In
})
$media.add_MediaEnded({ Show-Next })        # 動画は最後まで再生してから次へ
$media.add_MediaFailed({ Show-Next })

$win.add_MouseLeftButtonDown({ Show-Next })
$miNext.add_Click({ Show-Next })
$miExit.add_Click({ $win.Close() })
$win.add_KeyDown({ if ($_.Key -eq 'Escape') { $win.Close() } })

# ゆっくり漂う
$move = New-Object System.Windows.Threading.DispatcherTimer
$move.Interval = [TimeSpan]::FromMilliseconds(30)
$move.add_Tick({
    $script:x += $script:vx
    $script:y += $script:vy
    if ($script:x -lt $wa.Left) { $script:x = $wa.Left; $script:vx = [Math]::Abs($script:vx) }
    if ($script:x + $win.ActualWidth -gt $wa.Right) { $script:x = $wa.Right - $win.ActualWidth; $script:vx = -[Math]::Abs($script:vx) }
    if ($script:y -lt $wa.Top) { $script:y = $wa.Top; $script:vy = [Math]::Abs($script:vy) }
    if ($script:y + $win.ActualHeight -gt $wa.Bottom) { $script:y = $wa.Bottom - $win.ActualHeight; $script:vy = -[Math]::Abs($script:vy) }
    $win.Left = $script:x
    $win.Top = $script:y
})

$win.Left = $script:x
$win.Top = $script:y
$win.add_Loaded({ Show-Next; $move.Start() })
Write-Host '表示を開始しました。クリックで次へ、右クリックで終了できます。'
[void]$win.ShowDialog()
