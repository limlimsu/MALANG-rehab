@echo off
rem MALANG therapist web dashboard (booth demo) - double-click to run
chcp 65001 >nul
cd /d "%~dp0"
python server.py %*
if errorlevel 1 pause
