@echo off
rem Build GbfRemote.exe with the C# compiler bundled with Windows (.NET Framework 4.x).
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" echo csc.exe not found. Please check that .NET Framework 4.x is installed.
if not exist "%CSC%" pause
if not exist "%CSC%" exit /b 1
"%CSC%" /nologo /langversion:5 /target:winexe /out:GbfRemote.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\*.cs
if errorlevel 1 echo Build FAILED. Please send the messages above to the developer.
if errorlevel 1 pause
if errorlevel 1 exit /b 1
echo Build OK: GbfRemote.exe
pause
