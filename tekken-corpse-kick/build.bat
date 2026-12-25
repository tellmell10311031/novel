@echo off
rem Tekken Corpse Kick - build with csc.exe (.NET Framework 4.x, no extra install)
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc.exe was not found. .NET Framework 4.x is required.
  pause
  exit /b 1
)
"%CSC%" /nologo /target:winexe /codepage:65001 /out:TekkenCorpseKick.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll Program.cs
if errorlevel 1 (
  echo Build FAILED.
  pause
  exit /b 1
)
echo Build OK: TekkenCorpseKick.exe
pause
