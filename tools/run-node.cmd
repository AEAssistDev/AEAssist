@echo off
setlocal
set "runtime="
where.exe node.exe >nul 2>&1
if not errorlevel 1 goto usepath
for /f "delims=" %%n in ('git config --local --get aeassist.nodePath 2^>nul') do set "runtime=%%n"
if not exist "%runtime%" (
    echo Node.js 20+ required. Check PATH or aeassist.nodePath; see CONTRIBUTING.md. 1>&2
    exit /b 1
)
"%runtime%" %*
exit /b %errorlevel%
:usepath
node.exe %*
exit /b %errorlevel%
