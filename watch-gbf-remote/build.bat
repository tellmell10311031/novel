@echo off
chcp 65001 > nul
setlocal
cd /d "%~dp0"

rem .NET Framework 4 標準の csc.exe を使います（追加インストール不要）
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc.exe was not found. .NET Framework 4 is required.
  pause
  exit /b 1
)

echo Building WatchRemote.exe ...
"%CSC%" /nologo /target:winexe /out:WatchRemote.exe /codepage:65001 /optimize+ /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs
if errorlevel 1 (
  echo.
  echo Build FAILED. See the messages above.
  pause
  exit /b 1
)

echo.
echo Build OK: WatchRemote.exe
echo Double-click WatchRemote.exe to start.
pause
