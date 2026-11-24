@echo off
setlocal
pushd "%~dp0.." || exit /b 1
set "output=%~1"
if not defined output set "output=artifacts\avalonia-nativeaot"
dotnet publish src\ZTMZ.PacenoteTool.Avalonia -c Release -r win-x64 -p:PublishProfile=NativeAot -m:1 -o "%output%"
set "result=%errorlevel%"
popd
exit /b %result%
