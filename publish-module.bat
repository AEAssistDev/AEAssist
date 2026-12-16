@echo off
rem =====================================================================
rem  publish-module.bat - publish optional modules without releasing Core
rem
rem  Thin launcher delegating to tools\publish-module.ps1.
rem  Does NOT modify version.json, run release-notes check, or git push.
rem
rem  Usage:
rem    publish-module.bat timelines
rem    publish-module.bat timeline-skills
rem    publish-module.bat all
rem    publish-module.bat timelines -DryRun
rem    publish-module.bat timeline-skills -RebuildAcr -NoPrompt
rem    publish-module.bat timelines -ModuleVersion 1.0.8 -Force
rem
rem  NOTE: keep this file ASCII-only. cmd.exe parses batch files with the
rem  OEM code page, so non-ASCII text here breaks the parser on some hosts.
rem =====================================================================
setlocal
cd /d "%~dp0"

set "EXITCODE=0"

where powershell >nul 2>nul
if errorlevel 1 (
  echo [ERR] powershell not found.
  set "EXITCODE=1"
  goto done
)

powershell -NoProfile -ExecutionPolicy Bypass -File "tools\publish-module.ps1" %*
set "EXITCODE=%ERRORLEVEL%"

:done
endlocal & exit /b %EXITCODE%
