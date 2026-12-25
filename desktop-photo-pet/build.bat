@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo 写真ビューアの exe を作っています...

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto nocsc

rem WPF は使わず、Windows フォームだけで作ります(参照するのは下の3つだけ)
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /out:PhotoViewer.exe /win32manifest:app.manifest /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll Grouper.cs Settings.cs Viewer.cs
if errorlevel 1 goto failed

echo.
echo できました: PhotoViewer.exe
echo 次からは PhotoViewer.exe をダブルクリックするだけで起動できます。
start "" "%~dp0PhotoViewer.exe"
timeout /t 3 >nul
exit /b 0

:nocsc
echo.
echo csc.exe が見つかりませんでした。Windows 標準の .NET Framework 4 が必要です。
pause
exit /b 1

:failed
echo.
echo コンパイルに失敗しました。上のエラー内容を確認してください。
pause
exit /b 1
