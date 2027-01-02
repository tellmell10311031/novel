@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto nocsc
echo Building GbfRemote.exe ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /langversion:5 /out:GbfRemote.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs
if errorlevel 1 goto failed
echo.
echo Done. Double-click GbfRemote.exe to start.
pause
exit /b 0

:nocsc
echo csc.exe was not found. .NET Framework 4.x is required.
pause
exit /b 1

:failed
echo.
echo Build failed. Please check the error messages above.
pause
exit /b 1
