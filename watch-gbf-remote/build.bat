@echo off
rem Builds GbfRemote.exe with the csc.exe that ships with Windows (.NET Framework 4.x).
rem Nothing needs to be installed.
cd /d "%~dp0"

set CSC=%windir%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%windir%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" goto nocsc

"%CSC%" /nologo /langversion:5 /codepage:65001 /target:winexe /platform:anycpu /out:GbfRemote.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\*.cs
if errorlevel 1 goto failed

echo.
echo Build OK: GbfRemote.exe was created. Double-click it to start.
pause
exit /b 0

:nocsc
echo csc.exe was not found. Please check that .NET Framework 4 is installed.
pause
exit /b 1

:failed
echo.
echo Build FAILED. Please send the error lines above to the developer.
pause
exit /b 1
