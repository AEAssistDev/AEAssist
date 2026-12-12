@echo off
rem =====================================================================
rem  publish-release.bat - build every artifact and publish a new version
rem
rem  Thin double-click launcher; the whole flow lives in
rem  tools\publish-release.ps1:
rem    1. build-release.bat (Release/x64 host + ACR + skills + OSS bundle)
rem    2. build tools\AEAssist4.ReleaseTool
rem    3. publish to COS with config\local\release.json
rem    4. commit + push the auto-incremented version.json to git
rem    5. show a final dialog: published / failed (with the error excerpt)
rem
rem  Usage:
rem    publish-release.bat                   publish version.json, then bump patch
rem    publish-release.bat -NoPrompt         no final dialog (CI / scripting)
rem    publish-release.bat -ConfigFile x.json  use another release config
rem
rem  Config (bucket / region / prefix / secretId / secretKey / source / acr):
rem    config\local\release.json
rem  Copy tools\AEAssist4.ReleaseTool\release.config.example.json and fill it in.
rem  Set AEASSIST4_RELEASE_CONFIG to use another path.
rem
rem  Version:
rem    version.json at the repo root stores the NEXT version (e.g. 1.0.0).
rem    After a successful publish the tool bumps the patch (1.0.1) and the
rem    PowerShell script commits + pushes that file. Failed publishes leave
rem    version.json untouched, so a retry publishes the same version.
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

powershell -NoProfile -ExecutionPolicy Bypass -File "tools\publish-release.ps1" %*
set "EXITCODE=%ERRORLEVEL%"

:done
endlocal & exit /b %EXITCODE%
