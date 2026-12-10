[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$OutDir = "",
    [switch]$Zip
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $RepoRoot "Output\$Configuration\AcrSdk"
} else {
    $OutDir = [System.IO.Path]::GetFullPath($OutDir)
}

$HostCoreDir = Join-Path $RepoRoot "Output\$Configuration\AEAssist4\AEAssist4"
$ContractsDll = Join-Path $HostCoreDir "AEAssist4.CombatRoutine.Contracts.dll"
$ContractsXml = Join-Path $HostCoreDir "AEAssist4.CombatRoutine.Contracts.xml"
$JobPackContractsDll = Join-Path $HostCoreDir "AEAssist4.JobPack.Contracts.dll"
$AnalyzersDll = Join-Path $RepoRoot "src\AEAssist4.Analyzers\bin\x64\$Configuration\AEAssist4.Analyzers.dll"

$CommonDllCandidates = @(
    (Join-Path $RepoRoot "Output\$Configuration\ACR\BardAI\AEAssist4.ACR.Common.dll"),
    (Join-Path $RepoRoot "acr\src\AEAssist4.ACR.Common\bin\x64\$Configuration\AEAssist4.ACR.Common.dll")
)
$CommonDll = $CommonDllCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

$SdkSrcDir = Join-Path $RepoRoot "tools\acr-sdk"
$StarterSrc = Join-Path $SdkSrcDir "StarterAcr"
$ReadmeSrc = Join-Path $SdkSrcDir "README.md"
$VerifyBatSrc = Join-Path $SdkSrcDir "verify-acr.bat"
$SkillSrc = Join-Path $RepoRoot ".agents\skills\aeassist4-acr-author"

foreach ($required in @($ContractsDll, $ContractsXml, $JobPackContractsDll, $AnalyzersDll, $ReadmeSrc, $VerifyBatSrc, $StarterSrc, $SkillSrc)) {
    if (-not (Test-Path $required)) {
        throw "Required AcrSdk input not found: $required. Build AEAssist4.sln and acr/AEAssist.ACR.sln ($Configuration|x64) first."
    }
}
if ([string]::IsNullOrWhiteSpace($CommonDll) -or -not (Test-Path $CommonDll)) {
    throw "AEAssist4.ACR.Common.dll not found under Output\$Configuration\ACR or acr\src\AEAssist4.ACR.Common\bin\x64\$Configuration. Build acr/AEAssist.ACR.sln first."
}

if (Test-Path $OutDir) {
    Remove-Item -Recurse -Force $OutDir
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# 1. Copy top-level README & verify-acr wrapper.
Copy-Item -Path $ReadmeSrc -Destination (Join-Path $OutDir "README.md") -Force
Copy-Item -Path $VerifyBatSrc -Destination (Join-Path $OutDir "verify-acr.bat") -Force

# 2. Populate lib/ with minimal contracts, ACR.Common, and analyzers.
$LibDest = Join-Path $OutDir "lib"
New-Item -ItemType Directory -Force -Path $LibDest | Out-Null
foreach ($libFile in @($ContractsDll, $ContractsXml, $JobPackContractsDll, $CommonDll, $AnalyzersDll)) {
    Copy-Item -Path $libFile -Destination $LibDest -Force
}

# 3. Populate StarterAcr/ excluding any local bin/ or obj/ directories.
$StarterDest = Join-Path $OutDir "StarterAcr"
Copy-Item -Path $StarterSrc -Destination $StarterDest -Recurse -Force
foreach ($subDir in @("bin", "obj")) {
    $stale = Join-Path $StarterDest $subDir
    if (Test-Path $stale) {
        Remove-Item -Recurse -Force $stale
    }
}

# 4. Copy aeassist4-acr-author skill.
Copy-Item -Path $SkillSrc -Destination $OutDir -Recurse -Force

Write-Host "OK   packaged AcrSdk -> $OutDir"

if ($Zip) {
    $ZipPath = "$OutDir.zip"
    if (Test-Path $ZipPath) {
        Remove-Item -Force $ZipPath
    }
    Compress-Archive -Path (Join-Path $OutDir "*") -DestinationPath $ZipPath -Force
    Write-Host "OK   archived -> $ZipPath"
}
