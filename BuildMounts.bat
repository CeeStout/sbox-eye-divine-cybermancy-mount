@echo off
rem Builds every mount project (.sbproj) below this folder with the s&box engine's SboxBuild tool.
rem Needs an s&box engine source checkout, with FACEPUNCH_ENGINE pointing at its engine folder.
rem The built mount is written to that checkout's game\mounts\ folder.
setlocal enabledelayedexpansion

if not defined FACEPUNCH_ENGINE (
    echo FACEPUNCH_ENGINE is not set. Point it at your s^&box engine source checkout's engine folder.
    exit /b 1
)

set "PROJECTS="
for /r "%~dp0" %%P in (*.sbproj) do set PROJECTS=!PROJECTS! "%%P"
if not defined PROJECTS (
    echo No .sbproj found under %~dp0
    exit /b 1
)

pushd "%FACEPUNCH_ENGINE%\.." || exit /b 1
dotnet run --project .\engine\Tools\SboxBuild\SboxBuild.csproj -- build-mount --project !PROJECTS!
set "RESULT=%errorlevel%"
popd
exit /b %RESULT%
