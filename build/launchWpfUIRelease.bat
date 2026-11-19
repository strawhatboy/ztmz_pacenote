@echo off
setlocal
set "appDir=%~dp0..\src\ZTMZ.PacenoteTool.WpfGUI\bin\Release\net10.0-windows"
set "appExe=%appDir%\ZTMZ.PacenoteTool.WpfGUI.exe"
if not exist "%appExe%" (
    echo WPF executable not found. Build the Release configuration first.
    exit /b 1
)

icacls "%appExe%" /setintegritylevel M >nul
if errorlevel 1 (
    echo Could not restore the executable's normal integrity label.
    exit /b 1
)
start "" /D "%appDir%" "%appExe%"
exit /b %errorlevel%
