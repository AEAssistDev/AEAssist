@echo off
setlocal EnableDelayedExpansion
set "SCRIPT_DIR=%~dp0"
set "NO_PAUSE=0"
set "PS_ARGS="
:parse_args
if "%~1"=="" goto run_ps
if /I "%~1"=="--no-pause" (
    set "NO_PAUSE=1"
) else if /I "%~1"=="-NoPause" (
    set "NO_PAUSE=1"
    set "PS_ARGS=!PS_ARGS! -NoPause"
) else (
    set "PS_ARGS=!PS_ARGS! %1"
)
shift
goto parse_args
:run_ps
powershell -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%install-skills.ps1"!PS_ARGS!
set "EXIT_CODE=%ERRORLEVEL%"
if "%NO_PAUSE%"=="0" pause
exit /b %EXIT_CODE%
