# デスクトップを漂う写真・動画ビューア(1件だけ表示)
param(
    [string]$Folder = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'mitene-backup\mitene_photos'),
    [int]$Seconds = 30,      # 写真を表示する秒数(動画は最後まで再生)
    [int]$Threshold = 6,     # 似ているとみなす距離(大きいほど広くまとめる)
    [int]$MaxSize = 360,     # 窓の長辺の大きさ(ピクセル)
    [double]$Speed = 0.7     # 漂う速さ
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Drawing

if (-not (Test-Path -LiteralPath $Folder)) {
    Write-Host "フォルダが見つかりません: $Folder"
    Write-Host 'run.bat の後ろにフォルダを書くか、-Folder で指定してください。'
    Read-Host 'Enter キーで閉じます'
    exit 1
}

Add-Type -Path (Join-Path $PSScriptRoot 'Grouper.cs') -ReferencedAssemblies System.Drawing
$cacheDir = Join-Path $env:LOCALAPPDATA 'desktop-photo-pet'
$log = [Action[string]] { param($m) Write-Host $m }
$script:groups = [Grouper]::Build($Folder, $cacheDir, $Threshold, $log)
if ($script:groups.Count -eq 0) {
    Write-Host '写真・動画が見つかりませんでした。'
    Read-Host 'Enter キーで閉じます'
    exit 1
}
Write-Host '表示を始めます。右クリックで終了できます。'

$script:rng = New-Object System.Random
$script:recent = New-Object System.Collections.Generic.Queue[int]
$script:mode = ''

# まずグループを均等な確率で選び、次にそのグループ内の1件を毎回ランダムに選ぶ。
# 連写の多い場面が出やすくならないよう、グループの大きさは確率に影響しない。
# 直近に出したグループは避ける(同じ場面が続かないように)。
function Pick-File {
    $n = $script:groups.Count
    $avoid = [Math]::Min(5, [int][Math]::Floor($n / 2))
    do { $gi = $script:rng.Next($n) } while ($script:recent.Contains($gi) -and $n -gt 1)
    $script:recent.Enqueue($gi)
    while ($script:recent.Count -gt $avoid) { [void]$script:recent.Dequeue() }
    $g = $script:groups[$gi]
    return $g[$script:rng.Next($g.Count)]
}

# ---- 窓 ----
$win = New-Object System.Windows.Window
$win.WindowStyle = 'None'; $win.AllowsTransparency = $true
$win.Background = [Windows.Media.Brushes]::Transparent
$win.Topmost = $true; $win.ShowInTaskbar = $false; $win.ResizeMode = 'NoResize'
$win.Width = $MaxSize; $win.Height = $MaxSize * 0.75
$border = New-Object System.Windows.Controls.Border
$border.CornerRadius = New-Object System.Windows.CornerRadius(6)
$border.BorderThickness = New-Object System.Windows.Thickness(3)
$border.BorderBrush = [Windows.Media.Brushes]::White
$border.Background = [Windows.Media.Brushes]::Black
$border.ClipToBounds = $true
$grid = New-Object System.Windows.Controls.Grid
$img = New-Object System.Windows.Controls.Image
$img.Stretch = 'Uniform'
$media = New-Object System.Windows.Controls.MediaElement
$media.LoadedBehavior = 'Manual'; $media.UnloadedBehavior = 'Manual'
$media.Stretch = 'Uniform'; $media.Visibility = 'Collapsed'
[void]$grid.Children.Add($img); [void]$grid.Children.Add($media)
$border.Child = $grid
$win.Content = $border

$menu = New-Object System.Windows.Controls.ContextMenu
$miNext = New-Object System.Windows.Controls.MenuItem; $miNext.Header = '次へ'
$miQuit = New-Object System.Windows.Controls.MenuItem; $miQuit.Header = '終了'
[void]$menu.Items.Add($miNext); [void]$menu.Items.Add($miQuit)
$win.ContextMenu = $menu

$area = [System.Windows.SystemParameters]::WorkArea
$script:x = $area.Left + 80; $script:y = $area.Top + 80
$ang = $script:rng.NextDouble() * 2 * [Math]::PI
$script:vx = [Math]::Cos($ang) * $Speed; $script:vy = [Math]::Sin($ang) * $Speed

function Resize-Window([double]$w, [double]$h) {
    if ($w -le 0 -or $h -le 0) { $w = 4; $h = 3 }
    $s = [Math]::Min($MaxSize / $w, $MaxSize / $h)
    $win.Width = [Math]::Max(120, $w * $s + 6)
    $win.Height = [Math]::Max(90, $h * $s + 6)
    $script:x = [Math]::Min($script:x, $area.Right - $win.Width)
    $script:y = [Math]::Min($script:y, $area.Bottom - $win.Height)
}

function Fade-In {
    $a = New-Object System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0, [TimeSpan]::FromSeconds(1.5))
    $win.BeginAnimation([System.Windows.Window]::OpacityProperty, $a)
}

$photoTimer = New-Object System.Windows.Threading.DispatcherTimer
$photoTimer.Interval = [TimeSpan]::FromSeconds($Seconds)
$openTimer = New-Object System.Windows.Threading.DispatcherTimer   # 動画が開けないときの保険
$openTimer.Interval = [TimeSpan]::FromSeconds(15)

function Show-Next {
    $photoTimer.Stop(); $openTimer.Stop()
    $media.Stop(); $media.Source = $null; $script:mode = ''
    for ($i = 0; $i -lt 10; $i++) {
        $f = Pick-File
        try {
            if ([Grouper]::IsVideo($f)) {
                $img.Visibility = 'Collapsed'; $media.Visibility = 'Visible'
                $script:mode = 'video'
                $media.Source = New-Object System.Uri($f)
                $media.Play()
                $openTimer.Start()
            } else {
                $bmp = New-Object System.Windows.Media.Imaging.BitmapImage
                $bmp.BeginInit()
                $bmp.CacheOption = 'OnLoad'
                $bmp.DecodePixelWidth = $MaxSize * 2
                $bmp.UriSource = New-Object System.Uri($f)
                $bmp.EndInit()
                $media.Visibility = 'Collapsed'; $img.Visibility = 'Visible'
                $img.Source = $bmp
                Resize-Window $bmp.PixelWidth $bmp.PixelHeight
                $script:mode = 'photo'
                $photoTimer.Start()
            }
            Fade-In
            return
        } catch { continue }   # 読めないファイルは飛ばす
    }
}

$photoTimer.Add_Tick({ Show-Next })
$openTimer.Add_Tick({ $openTimer.Stop(); Show-Next })           # 開けない動画は飛ばす
$media.Add_MediaOpened({
    $openTimer.Stop()
    Resize-Window $media.NaturalVideoWidth $media.NaturalVideoHeight
})
$media.Add_MediaEnded({ if ($script:mode -eq 'video') { Show-Next } })   # 最後まで再生したら次へ
$media.Add_MediaFailed({ if ($script:mode -eq 'video') { Show-Next } })
$border.Add_MouseLeftButtonUp({ Show-Next })
$miNext.Add_Click({ Show-Next })
$miQuit.Add_Click({ $win.Close() })

# ---- 漂う動き ----
$moveTimer = New-Object System.Windows.Threading.DispatcherTimer
$moveTimer.Interval = [TimeSpan]::FromMilliseconds(33)
$moveTimer.Add_Tick({
    $script:x += $script:vx; $script:y += $script:vy
    $maxX = $area.Right - $win.Width; $maxY = $area.Bottom - $win.Height
    if ($script:x -lt $area.Left) { $script:x = $area.Left; $script:vx = [Math]::Abs($script:vx) }
    if ($script:x -gt $maxX) { $script:x = $maxX; $script:vx = -[Math]::Abs($script:vx) }
    if ($script:y -lt $area.Top) { $script:y = $area.Top; $script:vy = [Math]::Abs($script:vy) }
    if ($script:y -gt $maxY) { $script:y = $maxY; $script:vy = -[Math]::Abs($script:vy) }
    $win.Left = $script:x; $win.Top = $script:y
})

$win.Add_Loaded({ Show-Next; $moveTimer.Start() })
[void]$win.ShowDialog()
