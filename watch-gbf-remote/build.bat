@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc.exe was not found. Please enable .NET Framework 4.x.
  pause
  exit /b 1
)

"%CSC%" /nologo /target:winexe /codepage:65001 /out:WatchGbfRemote.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll Program.cs
if errorlevel 1 (
  echo.
  echo Build FAILED.
  pause
  exit /b 1
)

echo.
echo Build OK: WatchGbfRemote.exe
echo Double-click WatchGbfRemote.exe to start.
pause
