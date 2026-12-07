@echo off
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\runtest.ps1" %*
exit /b %ERRORLEVEL%
