@echo off
setlocal
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc.exe was not found. Please check that .NET Framework 4.x is installed.
  pause
  exit /b 1
)

"%CSC%" /nologo /target:winexe /platform:anycpu /langversion:5 /codepage:65001 /out:TekkenCorpseKick.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\*.cs
if errorlevel 1 (
  echo.
  echo Build FAILED.
  pause
  exit /b 1
)

echo.
echo Build OK: TekkenCorpseKick.exe
pause
