@echo off
setlocal
call "%~dp0buildWithoutLaunch.bat"
if errorlevel 1 exit /b 1

call "%~dp0launchWpfUIRelease.bat"
exit /b %errorlevel%
