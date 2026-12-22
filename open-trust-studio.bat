@echo off
setlocal
set "ROOT_DIR=%~dp0"
set "STUDIO_DLL=%ROOT_DIR%Output\Tools\TrustStudio\AEAssist4.TrustStudio.dll"
set "STUDIO_PROJ=%ROOT_DIR%tools\AEAssist4.TrustStudio\AEAssist4.TrustStudio.csproj"

if not exist "%STUDIO_DLL%" (
    echo [TrustStudio] Output binary not found. Building AEAssist4.TrustStudio ^(Release x64^)...
    dotnet build "%STUDIO_PROJ%" -c Release -p:Platform=x64
    if errorlevel 1 (
        echo [ERROR] Failed to build AEAssist4.TrustStudio.
        pause
        exit /b 1
    )
)

echo [TrustStudio] Launching AEAssist4 Trust Studio...
dotnet "%STUDIO_DLL%" %*
set "EXIT_CODE=%ERRORLEVEL%"
if not "%EXIT_CODE%"=="0" pause
exit /b %EXIT_CODE%
