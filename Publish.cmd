@echo off
rem Double-click: builds the latest Haraka.exe and installs it over the running one (see publish.ps1).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0publish.ps1" %*
if errorlevel 1 (echo. & echo Publishing failed: see the messages above.)
echo.
pause
