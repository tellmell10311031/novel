@echo off
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo csc.exe was not found. .NET Framework 4.x is required.
  pause
  exit /b 1
)

"%CSC%" /nologo /langversion:5 /codepage:65001 /target:winexe /optimize+ /out:GbfRemote.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs
if errorlevel 1 (
  echo.
  echo Build failed. Please copy the messages above.
  pause
  exit /b 1
)

echo.
echo Build succeeded: GbfRemote.exe
echo Double-click GbfRemote.exe to start.
pause
