@echo off
title iBridge - iOS 17 tunnel service
>nul 2>&1 net session
if %errorlevel% neq 0 (
  echo Requesting administrator rights for tunneld...
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
echo Starting pymobiledevice3 remote tunneld - keep this window open while iBridge runs.
echo This is only needed when iBridge tells you to use the tunnel fallback.
echo.
python -m pymobiledevice3 remote tunneld
pause
