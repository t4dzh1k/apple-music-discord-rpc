@echo off
cd /d "%~dp0"
if exist "%~dp0AppleMusicRPC.exe" (
    start "" "%~dp0AppleMusicRPC.exe" %*
    exit /b 0
)
if exist "artifacts\portable\AppleMusicRPC.exe" (
    start "" "artifacts\portable\AppleMusicRPC.exe" %*
    exit /b 0
)
echo This folder contains source code, not the ready-to-run app.
echo Open this project's GitHub Releases page and download AppleMusicRPC.exe.
echo Then double-click the downloaded EXE. No .NET installation is needed.
pause
exit /b 1
