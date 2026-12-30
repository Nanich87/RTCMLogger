@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build_so.ps1" %*
pause
