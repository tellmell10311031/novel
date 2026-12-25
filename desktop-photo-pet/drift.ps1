# デスクトップを漂う写真・動画ビューア（Windows 標準の PowerShell + WPF だけで動作）
param(
    [string]$Folder = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'mitene-backup\mitene_photos'),
    [int]$Seconds = 30,      # 写真の表示秒数（動画は最後まで再生）
    [int]$Threshold = 6,     # 似ているとみなす距離（小さいほど厳しい）
    [int]$Size = 360,        # 窓の大きさ（横幅）
    [switch]$Mute,           # 動画の音を消す
    [switch]$Rebuild         # グループ化キャッシュを作り直す
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Drawing

if (-not (Test-Path -LiteralPath $Folder)) {
    Write-Host "フォルダが見つかりません: $Folder"
    Write-Host "-Folder で写真フォルダを指定してください。"
    Read-Host "Enter キーで閉じます"; exit 1
}

Add-Type -ReferencedAssemblies System.Drawing -Path (Join-Path $PSScriptRoot 'Grouper.cs')

$cacheDir = Join-Path $env:LOCALAPPDATA 'desktop-photo-pet'
$cache = Join-Path $cacheDir 'hash-cache.tsv'
if ($Rebuild -and (Test-Path $cache)) { Remove-Item $cache }

Write-Host "写真を調べています（初回は時間がかかります。2回目以降はキャッシュを使います）..."
$build = [Func[object]]{ , [Grouper]::Build($Folder, $cache, $Threshold) }
$task = [System.Threading.Tasks.Task[object]]::Run($build)
while (-not $task.IsCompleted) {
    Start-Sleep -Milliseconds 1000
    Write-Host ("  計算 {0} / {1} 枚 （キャッシュ利用 {2} 枚）" -f [Grouper]::Done, [Grouper]::Total, [Grouper]::FromCache)
}
if ($task.IsFaulted) { Write-Host $task.Exception.InnerException.Message; Read-Host "Enter キーで閉じます"; exit 1 }
$script:groups = @($task.Result)
if ($script:groups.Count -eq 0) { Write-Host "写真・動画が見つかりませんでした。"; Read-Host "Enter キーで閉じます"; exit 1 }
Write-Host ("{0} 個のグループ（似たカットは1グループ1枚）を候補にします。起動します。" -f $script:groups.Count)

# --- 窓 ---
$h = [int]($Size * 0.75)
$win = New-Object System.Windows.Window
$win.WindowStyle = 'None'; $win.ResizeMode = 'NoResize'; $win.Topmost = $true
$win.ShowInTaskbar = $false; $win.Width = $Size; $win.Height = $h; $win.Background = [Windows.Media.Brushes]::Black
$grid = New-Object System.Windows.Controls.Grid
$img = New-Object System.Windows.Controls.Image; $img.Stretch = 'Uniform'
$media = New-Object System.Windows.Controls.MediaElement
$media.LoadedBehavior = 'Manual'; $media.UnloadedBehavior = 'Manual'; $media.Stretch = 'Uniform'
$media.Volume = 0.3; $media.IsMuted = [bool]$Mute; $media.Visibility = 'Collapsed'
[void]$grid.Children.Add($img); [void]$grid.Children.Add($media)
$win.Content = $grid

$menu = New-Object System.Windows.Controls.ContextMenu
$miNext = New-Object System.Windows.Controls.MenuItem; $miNext.Header = '次へ'
$miQuit = New-Object System.Windows.Controls.MenuItem; $miQuit.Header = '終了'
[void]$menu.Items.Add($miNext); [void]$menu.Items.Add($miQuit)
$win.ContextMenu = $menu

$wa = [System.Windows.SystemParameters]::WorkArea
$rnd = New-Object System.Random
$script:bag = New-Object System.Collections.Generic.Queue[int]
$script:fails = 0
$script:vx = 0.6; $script:vy = 0.4   # 1コマ(約33ms)あたりのピクセル
$win.Left = $wa.Left + $rnd.Next(0, [Math]::Max(1, [int]($wa.Width - $Size)))
$win.Top = $wa.Top + $rnd.Next(0, [Math]::Max(1, [int]($wa.Height - $h)))
if ($rnd.Next(2)) { $script:vx = -$script:vx }
if ($rnd.Next(2)) { $script:vy = -$script:vy }

$photoTimer = New-Object System.Windows.Threading.DispatcherTimer
$photoTimer.Interval = [TimeSpan]::FromSeconds($Seconds)

function Get-NextPath {
    if ($script:bag.Count -eq 0) {
        # グループ単位でシャッフル（1グループ＝1回）
        $order = 0..($script:groups.Count - 1) | Sort-Object { $rnd.Next() }
        foreach ($i in $order) { $script:bag.Enqueue($i) }
    }
    $g = $script:groups[$script:bag.Dequeue()]
    return $g[$rnd.Next($g.Count)]
}

function Show-Next {
    $photoTimer.Stop()
    $media.Stop(); $media.Source = $null
    for ($try = 0; $try -lt 30; $try++) {
        $p = Get-NextPath
        if (-not (Test-Path -LiteralPath $p)) { continue }
        try {
            if ([Grouper]::IsVideo($p)) {
                $img.Source = $null; $img.Visibility = 'Collapsed'; $media.Visibility = 'Visible'
                $media.Source = New-Object Uri($p)
                $media.Play()
            } else {
                $bmp = New-Object System.Windows.Media.Imaging.BitmapImage
                $bmp.BeginInit(); $bmp.CacheOption = 'OnLoad'; $bmp.DecodePixelWidth = $Size * 2
                $bmp.UriSource = New-Object Uri($p); $bmp.EndInit(); $bmp.Freeze()
                $media.Visibility = 'Collapsed'; $img.Visibility = 'Visible'; $img.Source = $bmp
                $photoTimer.Start()
            }
            $anim = New-Object System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0, [TimeSpan]::FromSeconds(1.5))
            $grid.BeginAnimation([System.Windows.UIElement]::OpacityProperty, $anim)
            return
        } catch { }
    }
    Write-Host "表示できるファイルが見つかりませんでした。"; $win.Close()
}

$photoTimer.Add_Tick({ Show-Next })
$media.Add_MediaOpened({ $script:fails = 0 })
$media.Add_MediaEnded({ Show-Next })                       # 動画は最後まで再生してから次へ
$media.Add_MediaFailed({                                   # 再生できない動画は飛ばす
    $script:fails++
    if ($script:fails -gt 20) { $win.Close() } else { Show-Next }
})
$win.Add_MouseLeftButtonUp({ Show-Next })                  # クリックで即入れ替え
$miNext.Add_Click({ Show-Next })
$miQuit.Add_Click({ $win.Close() })

$moveTimer = New-Object System.Windows.Threading.DispatcherTimer
$moveTimer.Interval = [TimeSpan]::FromMilliseconds(33)
$moveTimer.Add_Tick({
    $l = $win.Left + $script:vx; $t = $win.Top + $script:vy
    if ($l -lt $wa.Left) { $l = $wa.Left; $script:vx = [Math]::Abs($script:vx) }
    elseif ($l + $win.Width -gt $wa.Right) { $l = $wa.Right - $win.Width; $script:vx = -[Math]::Abs($script:vx) }
    if ($t -lt $wa.Top) { $t = $wa.Top; $script:vy = [Math]::Abs($script:vy) }
    elseif ($t + $win.Height -gt $wa.Bottom) { $t = $wa.Bottom - $win.Height; $script:vy = -[Math]::Abs($script:vy) }
    $win.Left = $l; $win.Top = $t
})

$win.Add_Loaded({ Show-Next; $moveTimer.Start() })
[void]$win.ShowDialog()
