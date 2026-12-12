@echo off
rem =====================================================================
rem  publish-release.bat - build every artifact and publish a new version
rem
rem  Steps:
rem    1. call build-release.bat (Release/x64 host + ACR + skills + OSS bundle)
rem    2. run ReleaseTool CLI with config/local/release.json
rem    3. commit + push the auto-incremented version.json to git
rem
rem  Usage:
rem    publish-release.bat            publish version.json, then bump patch
rem    publish-release.bat pause      keep the window open at the end
rem
rem  Config (bucket / region / prefix / secretId / secretKey / source / acr):
rem    config\local\release.json
rem  Copy tools\AEAssist4.ReleaseTool\release.config.example.json and fill it in.
rem  Set AEASSIST4_RELEASE_CONFIG to use another path.
rem
rem  Version:
rem    version.json at the repo root stores the NEXT version (e.g. 1.0.0).
rem    After a successful publish the CLI bumps the patch (1.0.1) and this
rem    script commits + pushes that file. Failed publishes leave it untouched.
rem
rem  NOTE: keep this file ASCII-only. cmd.exe parses batch files with the
rem  OEM code page, so non-ASCII text here breaks the parser on some hosts.
rem =====================================================================
setlocal
cd /d "%~dp0"

set "EXITCODE=0"
set "INTERACTIVE=0"
if /i "%~1"=="pause" set "INTERACTIVE=1"

set "CONFIG=%AEASSIST4_RELEASE_CONFIG%"
if "%CONFIG%"=="" set "CONFIG=config\local\release.json"
if not exist "%CONFIG%" (
  echo [ERR] Config not found: %CONFIG%
  echo [HINT] copy tools\AEAssist4.ReleaseTool\release.config.example.json to %CONFIG%
  echo        then fill bucket / region / secretId / secretKey.
  set "EXITCODE=1"
  goto done
)

set "VERSION_FILE=version.json"
if not exist "%VERSION_FILE%" (
  echo [ERR] Version file not found: %VERSION_FILE%
  echo [HINT] add version.json with a version such as 1.0.0.
  set "EXITCODE=1"
  goto done
)

where dotnet >nul 2>nul
if errorlevel 1 (
  echo [ERR] dotnet not found. Install the .NET 10 SDK and put it on PATH.
  set "EXITCODE=1"
  goto done
)

echo ============================================================
echo  AEAssist4 publish
echo    repo    : %CD%
echo    config  : %CONFIG%
echo    version : from %VERSION_FILE%  (auto bumps patch on success)
echo ============================================================

rem Incremental build; packaging scripts rebuild staging and reject runtime logs.
call build-release.bat
if errorlevel 1 (
  echo.
  echo [ERR] build failed; publish skipped.
  set "EXITCODE=1"
  goto done
)

echo.
echo === build release tool ===
dotnet build tools\AEAssist4.ReleaseTool -c Release -p:Platform=x64 -nologo -v:m
if errorlevel 1 (
  echo [ERR] release tool build failed.
  set "EXITCODE=1"
  goto done
)

if not exist "Output\Tools\ReleaseTool\AEAssist4.ReleaseTool.dll" (
  echo.
  echo [ERR] ReleaseTool output not found after build: Output\Tools\ReleaseTool\AEAssist4.ReleaseTool.dll
  set "EXITCODE=1"
  goto done
)

echo.
echo === publish ===
dotnet "Output\Tools\ReleaseTool\AEAssist4.ReleaseTool.dll" --publish --config "%CONFIG%" --version-file "%VERSION_FILE%"
set "PUBLISH_EXIT=%ERRORLEVEL%"
if not "%PUBLISH_EXIT%"=="0" (
  echo.
  echo [ERR] publish failed with exit code %PUBLISH_EXIT%.
  echo [HINT] version.json was not bumped; safe to retry.
  set "EXITCODE=1"
  goto done
)

echo.
echo === commit version.json ===
where git >nul 2>nul
if errorlevel 1 (
  echo [WARN] git not found; version.json was bumped but not committed.
  set "EXITCODE=1"
  goto done
)

git add -- "%VERSION_FILE%"
git diff --cached --quiet -- "%VERSION_FILE%"
if errorlevel 1 (
  git commit -m "chore(release): bump %VERSION_FILE%" -- "%VERSION_FILE%"
  if errorlevel 1 (
    echo [WARN] git commit failed; commit version.json manually.
    set "EXITCODE=1"
    goto done
  )
) else (
  echo [INFO] version.json has no staged change.
)

git push
if errorlevel 1 (
  echo.
  echo [WARN] git push failed; publish succeeded, push the commit manually.
  set "EXITCODE=1"
  goto done
)

echo.
echo ============================================================
echo  publish finished (see %VERSION_FILE%)
echo ============================================================

:done
if not "%EXITCODE%"=="0" echo exit code %EXITCODE%
if "%INTERACTIVE%"=="1" pause
endlocal & exit /b %EXITCODE%
