@echo off
rem Desktop photo pet launcher. Usage: run.bat [folder]
rem drift.ps1 is re-saved as UTF-8 with BOM into %TEMP% so Windows PowerShell 5.1 reads Japanese correctly.
set "DPP_DIR=%~dp0"
set "DPP_RUN=%TEMP%\desktop-photo-pet-run.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -Command "$t=[IO.File]::ReadAllText($env:DPP_DIR+'drift.ps1',[Text.Encoding]::UTF8); [IO.File]::WriteAllText($env:DPP_RUN,$t,(New-Object Text.UTF8Encoding $true))"
if errorlevel 1 goto fail
powershell -NoProfile -ExecutionPolicy Bypass -STA -File "%DPP_RUN%" %*
if errorlevel 1 goto fail
exit /b 0
:fail
pause
exit /b 1
