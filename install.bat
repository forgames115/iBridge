@echo off
setlocal
title iBridge installer
echo ==============================================
echo  iBridge installer  (iPhone - PC over USB)
echo ==============================================
echo.

where py >nul 2>nul
if %errorlevel%==0 (set "PY=py -3") else (
  where python >nul 2>nul
  if %errorlevel%==0 (set "PY=python") else (
    echo Python was not found.
    echo Install Python 3.10 or newer from https://www.python.org/downloads/
    echo IMPORTANT: tick "Add python.exe to PATH" in the Python installer.
    pause
    exit /b 1
  )
)

%PY% -c "import sys; sys.exit(0 if sys.version_info >= (3, 10) else 1)"
if %errorlevel% neq 0 (
  echo Python 3.10 or newer is required. Please update Python first.
  pause
  exit /b 1
)

echo Installing Python dependencies - first run takes about a minute...
%PY% -m pip install --upgrade pip
%PY% -m pip install -r "%~dp0requirements.txt"
if %errorlevel% neq 0 (
  echo.
  echo pip install failed - check your internet connection and run this file again.
  pause
  exit /b 1
)

echo.
echo Checking for a connected iPhone...
%PY% -m pymobiledevice3 usbmux list
echo.
echo If your iPhone was NOT listed above, install the Apple USB driver by
echo installing iTunes from https://www.apple.com/itunes/download/win64
echo (the Microsoft Store "Apple Devices" app is NOT enough for iOS 17.0-17.3.1).
echo.
echo Install complete! Double-click start.bat to run iBridge.
pause
