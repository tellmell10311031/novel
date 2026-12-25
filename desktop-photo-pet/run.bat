@echo off
powershell -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0drift.ps1" %*
if errorlevel 1 pause
