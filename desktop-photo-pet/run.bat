@echo off
chcp 65001 >nul
cd /d "%~dp0"
set "DPP_FOLDER=%~1"
rem viewer.ps1 is read explicitly as UTF-8 so that Japanese text is not garbled on PowerShell 5.1
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -Command "& ([scriptblock]::Create([IO.File]::ReadAllText('viewer.ps1',[Text.Encoding]::UTF8)))"
if errorlevel 1 pause
