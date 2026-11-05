@echo off
setlocal
title iBridge
cd /d "%~dp0"
where py >nul 2>nul && (set "PY=py -3") || set "PY=python"

echo Starting iBridge - a window with your iPhone screen will open shortly.
echo Keep this console open while using iBridge. Press Ctrl+C here to stop.
echo.
%PY% -m ibridge %*
if errorlevel 1 pause
