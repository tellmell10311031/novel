@echo off
rem Start the drifting photo viewer. Optional argument: photo folder.
if "%~1"=="" (
  powershell -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0drift.ps1"
) else (
  powershell -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0drift.ps1" -Folder "%~1"
)
if errorlevel 1 pause
