@echo off
rem Unattended work on the agreed specs, for Windows Task Scheduler (e.g. every 30 minutes).
rem Each run starts Claude Code headless with scripts\autopilot-prompt.md, which commits after every
rem step. Stops for good once docs\SPECS-DONE.md exists. Skips a run while the previous one is busy.
rem Logs: artifacts\autopilot\run-<date>-<time>.log
setlocal
cd /d "%~dp0"

set "LOGDIR=%~dp0artifacts\autopilot"
if not exist "%LOGDIR%" mkdir "%LOGDIR%"
for /f %%t in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"') do set "STAMP=%%t"
set "LOG=%LOGDIR%\run-%STAMP%.log"

if exist "docs\SPECS-DONE.md" (
    echo %STAMP% specs are complete; nothing to do. Remove the scheduled task. >> "%LOGDIR%\history.log"
    exit /b 0
)

rem One run at a time. A lock older than 3 hours is left over from a crashed run and is ignored.
set "LOCK=%LOGDIR%\running.lock"
if exist "%LOCK%" (
    powershell -NoProfile -Command "if ((Get-Date) - (Get-Item '%LOCK%').LastWriteTime -lt [TimeSpan]::FromHours(3)) { exit 1 }"
    if errorlevel 1 (
        echo %STAMP% previous run still busy; skipped. >> "%LOGDIR%\history.log"
        exit /b 0
    )
)
echo %STAMP% > "%LOCK%"
echo %STAMP% started. Log: %LOG% >> "%LOGDIR%\history.log"

rem Headless run. bypassPermissions lets it build, test, commit and run its checks without anyone
rem to approve them; the prompt's safety rules are what keep it inside this repository.
rem --max-budget-usd caps each run's spending; adjust to taste.
rem Git may use local folders and ssh (to push to origin, as the prompt allows), nothing else.
set "GIT_ALLOW_PROTOCOL=file:ssh"
set "GIT_SSH_COMMAND=ssh -o BatchMode=yes"
set "GIT_TERMINAL_PROMPT=0"
rem The GitHub CLI, only to read a failed build's log (scripts\wait-for-build.ps1); it must already be signed in.
if exist "%ProgramFiles%\GitHub CLI\gh.exe" set "PATH=%PATH%;%ProgramFiles%\GitHub CLI"
type "scripts\autopilot-prompt.md" | claude -p --permission-mode bypassPermissions --max-budget-usd 20 > "%LOG%" 2>&1
set "RESULT=%ERRORLEVEL%"

del "%LOCK%" >nul 2>&1
for /f %%t in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"') do set "DONE=%%t"
echo %DONE% finished with exit code %RESULT%. >> "%LOGDIR%\history.log"
if exist "docs\SPECS-DONE.md" echo %DONE% SPECS-DONE.md created: all specs complete. >> "%LOGDIR%\history.log"
exit /b %RESULT%
