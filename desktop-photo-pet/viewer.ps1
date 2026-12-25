param(
    [string]$Folder = '',
    [int]$Seconds = 30,
    [int]$Threshold = 6,
    [int]$Monitor = 0,
    [double]$FadeSeconds = 1.0
)
# 写真・動画をサブモニター全画面で1件ずつ表示するビューア (PowerShell 5.1 + .NET Framework 標準のみ)
$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch {}

$here = $PSScriptRoot
if ([string]::IsNullOrEmpty($here)) { $here = (Get-Location).Path }   # run.bat から読み込んだ場合
if ([string]::IsNullOrWhiteSpace($Folder)) { $Folder = $env:DPP_FOLDER }
if ([string]::IsNullOrWhiteSpace($Folder)) {
    $Folder = Join-Path $env:USERPROFILE 'Documents\mitene-backup\mitene_photos'
}
$Folder = $Folder.Trim().TrimEnd('"')

if (-not (Test-Path -LiteralPath $Folder -PathType Container)) {
    Write-Host ''
    Write-Host "フォルダが見つかりません: $Folder" -ForegroundColor Red
    Write-Host '別のフォルダを使うときは run.bat の後ろにフォルダを付けて起動してください。'
    Write-Host '例: run.bat "D:\写真\mitene_photos"'
    exit 1
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class NativeWin
{
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
'@

# 画面の拡大率が違うモニターでもピクセル単位で正しく並べるため、先に DPI 対応を宣言する
try { [void][NativeWin]::SetProcessDpiAwarenessContext([IntPtr](-4)) }
catch { try { [void][NativeWin]::SetProcessDPIAware() } catch {} }

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms, System.Drawing
Add-Type -Path (Join-Path $here 'Grouper.cs') -ReferencedAssemblies System.Drawing

# ---------- 1. ファイルを探す ----------
Write-Host "フォルダを調べています: $Folder"
[Grouper]::Scan($Folder)
$photoCount = [Grouper]::PhotoFiles.Count
$videoCount = [Grouper]::VideoFiles.Count
Write-Host ("写真・動画: {0}件 (写真 {1} / 動画 {2})" -f ($photoCount + $videoCount), $photoCount, $videoCount)
if ([Grouper]::SniffedFiles -gt 0) {
    Write-Host ("  拡張子が不明なため中身で調べたファイル: {0}件" -f [Grouper]::SniffedFiles)
}
if ([Grouper]::UnreadableDirs -gt 0) {
    Write-Host ("  読めなかったフォルダ: {0}件" -f [Grouper]::UnreadableDirs) -ForegroundColor Yellow
}
if ([Grouper]::SkippedByExt.Count -gt 0) {
    $skippedTotal = 0
    $parts = @()
    foreach ($kv in ([Grouper]::SkippedByExt.GetEnumerator() | Sort-Object Value -Descending)) {
        $skippedTotal += $kv.Value
        if ($parts.Count -lt 15) { $parts += ("{0}={1}" -f $kv.Key, $kv.Value) }
    }
    Write-Host ("  写真・動画ではないため対象外: {0}件 ({1})" -f $skippedTotal, ($parts -join ', '))
}
if (($photoCount + $videoCount) -eq 0) {
    Write-Host '表示できる写真・動画がありません。' -ForegroundColor Red
    exit 1
}

# ---------- 2. 似たカットをグループ化 (結果はキャッシュ再利用) ----------
$cacheDir = Join-Path $env:LOCALAPPDATA 'desktop-photo-pet'
$cachePath = Join-Path $cacheDir 'hash-cache.tsv'
Write-Host '似ているカットを調べています (初回は時間がかかります。2回目以降はキャッシュを使います)...'
$groups = [Grouper]::Build($cachePath, $Threshold)
Write-Host ("グループ数: {0} / キャッシュ再利用: {1}件 / 計算に失敗した写真: {2}件 (飛ばして続行)" -f $groups.Count, [Grouper]::CacheHits, [Grouper]::FailedTotal)
foreach ($ex in [Grouper]::FailedExamples) { Write-Host "  失敗例: $ex" -ForegroundColor Yellow }
if ($groups.Count -eq 0) { Write-Host '表示できるものがありません。' -ForegroundColor Red; exit 1 }

# ---------- 3. 表示するモニターを決める ----------
$screens = [System.Windows.Forms.Screen]::AllScreens
$target = $null
if ($Monitor -ge 1 -and $Monitor -le $screens.Length) {
    $target = $screens[$Monitor - 1]
} else {
    foreach ($s in $screens) { if (-not $s.Primary) { $target = $s; break } }
    if ($null -eq $target) { $target = $screens[0] }
}
$b = $target.Bounds
Write-Host ("表示するモニター: {0} ({1}x{2})  Esc で終了 / クリックで次へ" -f $target.DeviceName, $b.Width, $b.Height)

# ---------- 4. ウィンドウ ----------
$script:Rand = New-Object System.Random
$script:Groups = $groups
$script:Recent = New-Object 'System.Collections.Generic.Queue[int]'
$script:Busy = $true
$script:Pending = $null
$script:DisplayFail = 0
$script:CurKind = 0
$fadeDur = [TimeSpan]::FromSeconds([Math]::Max(0.05, $FadeSeconds))

$window = New-Object System.Windows.Window
$window.WindowStyle = 'None'
$window.ResizeMode = 'NoResize'
$window.ShowInTaskbar = $false
$window.Topmost = $true
$window.Background = [System.Windows.Media.Brushes]::Black
$window.Cursor = [System.Windows.Input.Cursors]::None
$window.WindowStartupLocation = 'Manual'
$window.Left = $b.X
$window.Top = $b.Y
$window.Width = 400
$window.Height = 300

$grid = New-Object System.Windows.Controls.Grid
$grid.Background = [System.Windows.Media.Brushes]::Black
$img = New-Object System.Windows.Controls.Image
$img.Stretch = 'Uniform'
$img.Visibility = 'Collapsed'
$media = New-Object System.Windows.Controls.MediaElement
$media.LoadedBehavior = 'Manual'
$media.UnloadedBehavior = 'Manual'
$media.Stretch = 'Uniform'
$media.Visibility = 'Collapsed'
$overlay = New-Object System.Windows.Shapes.Rectangle
$overlay.Fill = [System.Windows.Media.Brushes]::White
$overlay.IsHitTestVisible = $false
$overlay.Opacity = 1.0
[void]$grid.Children.Add($img)
[void]$grid.Children.Add($media)
[void]$grid.Children.Add($overlay)
$window.Content = $grid

function Place-Window {
    $h = (New-Object System.Windows.Interop.WindowInteropHelper($window)).Handle
    if ($h -ne [IntPtr]::Zero) {
        # HWND_TOPMOST(-1), SWP_NOACTIVATE(0x10) | SWP_SHOWWINDOW(0x40)
        [void][NativeWin]::SetWindowPos($h, [IntPtr](-1), $b.X, $b.Y, $b.Width, $b.Height, 0x50)
    }
}
$window.Add_SourceInitialized({ Place-Window })
$window.Add_ContentRendered({ Place-Window })

# ---------- 5. 選び方: グループを均等に選び、グループ内は都度ランダム ----------
function Pick-Item {
    $n = $script:Groups.Count
    $keep = 0
    if ($n -gt 6) { $keep = 5 } elseif ($n -gt 1) { $keep = 1 }
    $g = $script:Rand.Next($n)
    if ($keep -gt 0) {
        $guard = 0
        while ($script:Recent.Contains($g) -and $guard -lt 100) { $g = $script:Rand.Next($n); $guard++ }
        $script:Recent.Enqueue($g)
        while ($script:Recent.Count -gt $keep) { [void]$script:Recent.Dequeue() }
    }
    $members = $script:Groups[$g]
    return [string]$members[$script:Rand.Next($members.Length)]
}

function Load-Photo([string]$path) {
    try {
        $fs = [System.IO.File]::OpenRead($path)
        try {
            $dec = [System.Windows.Media.Imaging.BitmapDecoder]::Create($fs, 'Default', 'OnLoad')
            $frame = $dec.Frames[0]
        } finally { $fs.Dispose() }
        $angle = 0
        try {
            $o = $frame.Metadata.GetQuery('/app1/ifd/{ushort=274}')
            if ($o -eq 3) { $angle = 180 } elseif ($o -eq 6) { $angle = 90 } elseif ($o -eq 8) { $angle = 270 }
        } catch {}
        $src = $frame
        if ($angle -ne 0) {
            $src = New-Object System.Windows.Media.Imaging.TransformedBitmap($frame, (New-Object System.Windows.Media.RotateTransform($angle)))
        }
        $src.Freeze()
        return $src
    } catch {
        return $null
    }
}

function Reset-View {
    $img.Source = $null
    $img.Visibility = 'Collapsed'
    try { $media.Stop() } catch {}
    try { $media.Close() } catch {}
    $media.Source = $null
    $media.Visibility = 'Collapsed'
}

# 白へ / 白から フェード。$to=1 で白へ、$to=0 で白から画像が浮かび上がる
function Fade-Overlay([double]$to, [scriptblock]$done) {
    $overlay.Opacity = $to
    $a = New-Object System.Windows.Media.Animation.DoubleAnimation
    $a.From = 1.0 - $to
    $a.To = $to
    $a.Duration = New-Object System.Windows.Duration($fadeDur)
    $a.FillBehavior = 'Stop'
    $ease = New-Object System.Windows.Media.Animation.QuadraticEase
    $ease.EasingMode = 'EaseInOut'
    $a.EasingFunction = $ease
    $a.Add_Completed({ & $done }.GetNewClosure())
    $overlay.BeginAnimation([System.Windows.UIElement]::OpacityProperty, $a)
}

$photoTimer = New-Object System.Windows.Threading.DispatcherTimer
$photoTimer.Interval = [TimeSpan]::FromSeconds([Math]::Max(1, $Seconds))
$photoTimer.Add_Tick({ $photoTimer.Stop(); Go-Next })

$openTimer = New-Object System.Windows.Threading.DispatcherTimer
$openTimer.Interval = [TimeSpan]::FromSeconds(10)
$openTimer.Add_Tick({ $openTimer.Stop(); Skip-Video })

function Skip-Video {
    if ($null -eq $script:Pending) { return }
    $script:Pending = $null
    $script:DisplayFail++
    Load-Next
}

function Show-Ready {
    # 画像が準備できたので白から浮かび上がらせる
    Fade-Overlay 0 {
        $script:Busy = $false
        if ($script:CurKind -eq 1) { $photoTimer.Start() }
    }
}

function Load-Next {
    for ($try = 0; $try -lt 60; $try++) {
        $p = Pick-Item
        if ([Grouper]::IsVideo($p)) {
            Reset-View
            $script:CurKind = 2
            $script:Pending = $p
            $media.Visibility = 'Visible'
            try {
                $media.Source = New-Object System.Uri($p)
                $media.Play()
                $openTimer.Start()
                return
            } catch {
                $script:Pending = $null
                $script:DisplayFail++
                continue
            }
        } else {
            $bmp = Load-Photo $p
            if ($null -eq $bmp) { $script:DisplayFail++; continue }
            Reset-View
            $script:CurKind = 1
            $img.Source = $bmp
            $img.Visibility = 'Visible'
            Show-Ready
            return
        }
    }
    # 何も表示できなかったとき
    $script:CurKind = 0
    Reset-View
    $script:Busy = $false
    $photoTimer.Start()
}

function Go-Next {
    if ($script:Busy) { return }
    $script:Busy = $true
    $photoTimer.Stop()
    $openTimer.Stop()
    Fade-Overlay 1 { Load-Next }
}

$media.Add_MediaOpened({
    if ($null -ne $script:Pending) {
        $openTimer.Stop()
        $script:Pending = $null
        Show-Ready
    }
})
$media.Add_MediaFailed({ $openTimer.Stop(); Skip-Video })
$media.Add_MediaEnded({
    if ((-not $script:Busy) -and $script:CurKind -eq 2) { Go-Next }
})

$window.Add_MouseLeftButtonDown({ Go-Next })
$window.Add_KeyDown({
    param($sender, $e)
    switch ($e.Key.ToString()) {
        'Escape' { $window.Close() }
        'Q'      { $window.Close() }
        'Space'  { Go-Next }
        'Right'  { Go-Next }
        'Return' { Go-Next }
    }
})
$window.Add_Loaded({ Load-Next })
$window.Add_Closed({
    $photoTimer.Stop(); $openTimer.Stop()
    try { $media.Close() } catch {}
})

[void]$window.ShowDialog()
if ($script:DisplayFail -gt 0) {
    Write-Host ("表示できずに飛ばした写真・動画: {0}件" -f $script:DisplayFail)
}
