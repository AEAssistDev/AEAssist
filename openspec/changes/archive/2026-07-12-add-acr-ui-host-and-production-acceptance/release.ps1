$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path

Push-Location $repoRoot
try {
    & openspec validate --changes --strict --no-interactive
    if ($LASTEXITCODE -ne 0) { throw 'Release gate failed: OpenSpec validation' }
    & dotnet build AEAssist4.sln --configuration Release
    if ($LASTEXITCODE -ne 0) { throw 'Release gate failed: Release build' }
    & dotnet test AEAssist4.sln --configuration Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Release gate failed: tests' }
}
finally {
    Pop-Location
}
