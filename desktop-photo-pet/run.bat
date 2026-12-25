@echo off
rem Usage: run.bat [photo folder] [-Seconds 30] [-Threshold 6] [-Monitor 0]
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0viewer.ps1" %*
if errorlevel 1 pause
