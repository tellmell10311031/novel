@echo off
setlocal
chcp 65001 >nul
pushd "%~dp0"

set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FW%\csc.exe" (
  echo csc.exe was not found. .NET Framework 4.x is required.
  echo csc.exe が見つかりません。.NET Framework 4.x が必要です。
  pause
  popd
  exit /b 1
)

echo PhotoViewer.exe を作っています...
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /out:PhotoViewer.exe /win32manifest:app.manifest ^
  /r:"%FW%\System.dll" /r:"%FW%\System.Core.dll" /r:"%FW%\System.Drawing.dll" /r:"%FW%\System.Windows.Forms.dll" ^
  /r:"%FW%\System.Xaml.dll" /r:"%FW%\WindowsBase.dll" ^
  /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" ^
  Grouper.cs Settings.cs Viewer.cs
if errorlevel 1 (
  echo.
  echo 失敗しました。上のエラー内容を教えてください。
  pause
  popd
  exit /b 1
)

echo.
echo できました: PhotoViewer.exe
echo 次回からは PhotoViewer.exe をダブルクリックするだけで起動できます。
start "" "%~dp0PhotoViewer.exe"
popd
endlocal
