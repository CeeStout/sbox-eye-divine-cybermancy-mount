@echo off
rem Install the E.Y.E. mount. Optional argument: your s&box folder, if it isn't found automatically.
set "PS=powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\mount.ps1" -Action Install"
if "%~1"=="" (%PS%) else (%PS% -SboxPath "%~1")
if errorlevel 1 (pause ^& exit /b 1)
pause
