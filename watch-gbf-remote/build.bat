@echo off
rem GbfRemote build script (uses csc.exe that comes with Windows. No extra install needed.)
setlocal
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc.exe was not found. Please check that .NET Framework 4 is installed.
  pause
  exit /b 1
)

"%CSC%" /nologo /langversion:5 /codepage:65001 /utf8output /target:winexe /optimize+ /out:GbfRemote.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\*.cs
if errorlevel 1 (
  echo.
  echo Build failed. Please send the messages above.
  pause
  exit /b 1
)

echo.
echo Build OK: GbfRemote.exe was created. Double-click it to start.
pause
