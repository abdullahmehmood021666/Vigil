@echo off
setlocal
cd /d "%~dp0"
title Vigil startup and logs

echo Starting Vigil. This window will show startup progress and app logs.
echo Keep it open while you use the app. Close it to stop local mode.
echo Use Start-Vigil.bat -LAN to enable access on a trusted private network.
echo Use Start-Vigil.bat -Docker to start the Docker Compose version.
echo Use Start-Vigil.bat -AdminPassword to set your local administrator password privately.
echo.

powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -NoExit -File "%~dp0scripts\Start-Vigil.ps1" %*

endlocal
