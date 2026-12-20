@echo off
title Racko - Build Windows
cd /d "%~dp0"
echo Building Builds\Windows\Racko.exe (close the Unity editor first)...
"C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Unity.exe" -batchmode -quit -projectPath "%~dp0." -executeMethod Racko.Editor.BuildScript.BuildWindows -logFile "%~dp0build.log"
if errorlevel 1 ( echo Build failed: see build.log ) else ( echo Done: Builds\Windows\Racko.exe )
pause
