@echo off
cd /d "%~dp0"
set "DPP_DIR=%~dp0"
rem drift.ps1 is UTF-8 without BOM, so it is read explicitly as UTF-8.
powershell -NoProfile -ExecutionPolicy Bypass -STA -Command "& ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $env:DPP_DIR 'drift.ps1'),[Text.Encoding]::UTF8))) %*"
if errorlevel 1 pause
