@echo off

cd /D "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0verify_installer_languages.ps1"
if errorlevel 1 exit /b 1

ISCC /V:1 /O..\Output setup_dev.iss
