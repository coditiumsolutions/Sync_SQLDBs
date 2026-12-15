@echo off
cd /d "%~dp0"
if not exist logs mkdir logs
echo Running Admin outside IIS to show startup errors...
echo.
DatabaseSync.Admin.exe
echo.
echo Exit code: %ERRORLEVEL%
pause
