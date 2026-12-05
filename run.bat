@echo off
rem Builds the in-repo extensions and starts ObjectWorld with them loaded (no approval prompts).
rem Usage: run.bat [world.oworld.json] [--safe-mode] [--run <world> [--trust] [--locked]]
setlocal
cd /d "%~dp0"

tasklist /fi "imagename eq ObjectWorld.Desktop.exe" | find /i "ObjectWorld.Desktop.exe" >nul
if not errorlevel 1 (
    echo ObjectWorld is already running. Close it first: a running copy locks the files the build replaces.
    exit /b 1
)

rem Each extension build copies its output to artifacts\extensions.
for /d %%D in (extensions\*) do (
    if exist "%%D\*.csproj" (
        dotnet build "%%D" -v q -nologo || exit /b 1
    )
)

dotnet run --project src\ObjectWorld.Desktop -- --extensions artifacts\extensions --trust-extension-folder artifacts\extensions %*
