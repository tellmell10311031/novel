@echo off
chcp 65001 >nul
cd /d "%~dp0"
setlocal

set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FW%\csc.exe" (
  echo csc.exe が見つかりませんでした。Windows 10/11 に標準で入っているはずです。
  pause
  exit /b 1
)

echo PhotoViewer.exe を作っています...
"%FW%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /out:PhotoViewer.exe /win32manifest:app.manifest ^
 /reference:"%FW%\WPF\PresentationCore.dll" ^
 /reference:"%FW%\WPF\PresentationFramework.dll" ^
 /reference:"%FW%\WPF\WindowsBase.dll" ^
 /reference:"%FW%\System.Xaml.dll" ^
 /reference:System.Windows.Forms.dll ^
 /reference:System.Drawing.dll ^
 Grouper.cs Settings.cs Viewer.cs
if errorlevel 1 (
  echo.
  echo 作成に失敗しました。上のエラーの内容を教えてください。
  pause
  exit /b 1
)

echo.
echo できました。PhotoViewer.exe をダブルクリックで起動できます。
if /i not "%~1"=="nolaunch" start "" "PhotoViewer.exe"
endlocal
