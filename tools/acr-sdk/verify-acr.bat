@echo off
setlocal
set "CLI=%AEASSIST4_TIMELINE_CLI%"
if not "%CLI%"=="" if exist "%CLI%" goto found

set "CLI=%~dp0..\TimelineSkills\cli\AEAssist4.Timeline.Validator.dll"
if exist "%CLI%" goto found

set "CFG=%LocalAppData%\AEAssist4\timeline-cli.json"
if exist "%CFG%" (
  for /f "usebackq delims=" %%I in (`powershell -NoProfile -Command "try { $j = Get-Content -Raw -LiteralPath '%CFG%' | ConvertFrom-Json; if ($j.cliDllPath) { $j.cliDllPath } } catch {}" 2^>nul`) do (
    set "CLI=%%I"
  )
)
if not "%CLI%"=="" if exist "%CLI%" goto found

set "CLI=%~dp0..\..\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll"
if exist "%CLI%" goto found

echo [ERR] AEAssist4.Timeline.Validator.dll not found.
echo       Run TimelineSkills install-skills.bat or set AEASSIST4_TIMELINE_CLI.
exit /b 2

:found
dotnet "%CLI%" verify-acr %*
exit /b %errorlevel%
