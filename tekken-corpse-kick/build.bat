@echo off
rem Builds TekkenCorpseKick.exe with csc.exe bundled in .NET Framework (no extra install).
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc.exe was not found. .NET Framework 4 is required.
  pause
  exit /b 1
)
cd /d "%~dp0"
"%CSC%" /nologo /target:winexe /langversion:5 /utf8output /out:TekkenCorpseKick.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll Program.cs
if errorlevel 1 (
  echo Build failed.
  pause
  exit /b 1
)
echo Done: TekkenCorpseKick.exe
pause
