@echo off
chcp 65001 > nul
cd /d "%~dp0"
where py > nul 2>&1 && (py -3 mitene_backup.py %* & goto end)
where python > nul 2>&1 && (python mitene_backup.py %* & goto end)
echo Python was not found. See README.md to install Python.
:end
pause
