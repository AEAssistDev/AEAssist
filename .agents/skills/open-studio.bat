@echo off
setlocal
set "SCRIPT_DIR=%~dp0"
set "CLI="

if defined AEASSIST4_TIMELINE_CLI (
    if exist "%AEASSIST4_TIMELINE_CLI%" set "CLI=%AEASSIST4_TIMELINE_CLI%"
)
if not defined CLI (
    if exist "%SCRIPT_DIR%cli\AEAssist4.Timeline.Validator.dll" set "CLI=%SCRIPT_DIR%cli\AEAssist4.Timeline.Validator.dll"
)
if not defined CLI (
    if exist "cli\AEAssist4.Timeline.Validator.dll" set "CLI=cli\AEAssist4.Timeline.Validator.dll"
)
if not defined CLI (
    if exist "%SCRIPT_DIR%..\..\Output\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll" set "CLI=%SCRIPT_DIR%..\..\Output\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll"
)
if not defined CLI (
    if exist "Output\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll" set "CLI=Output\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll"
)

if not defined CLI (
    echo [ERROR] AEAssist4.Timeline.Validator.dll not found.
    echo Checked AEASSIST4_TIMELINE_CLI, .\cli\, and .\Output\Tools\Timeline.Validator\.
    pause
    exit /b 2
)

dotnet "%CLI%" studio %*
set "EXIT_CODE=%ERRORLEVEL%"
if not "%EXIT_CODE%"=="0" pause
exit /b %EXIT_CODE%
