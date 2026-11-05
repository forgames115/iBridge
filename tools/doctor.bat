@echo off
cd /d "%~dp0.."
echo iBridge doctor - verifying your setup step by step...
echo.
where py >nul 2>nul
if %errorlevel%==0 (py doctor.py %*) else (python doctor.py %*)
echo.
pause
