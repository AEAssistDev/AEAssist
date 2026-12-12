[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$OutDir = "",
    [string]$AcrDir = "",
    [switch]$Zip,
    [switch]$SkipCapabilityExport
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $RepoRoot "Output\$Configuration\TimelineSkills"
} else {
    $OutDir = [System.IO.Path]::GetFullPath($OutDir)
}

if ([string]::IsNullOrWhiteSpace($AcrDir)) {
    $AcrDir = Join-Path $RepoRoot "Output\$Configuration\ACR"
} else {
    $AcrDir = [System.IO.Path]::GetFullPath($AcrDir)
}

# 技能源统一在 .agents/skills/（与开发用技能同目录）；打包全部 5 个面向用户的 aeassist4-* 技能（4 个时间轴技能 + aeassist4-acr-author）。
$SkillsSrc = Join-Path $RepoRoot ".agents\skills"
$ValidatorOut = Join-Path $RepoRoot "Output\Tools\Timeline.Validator"
$ProfilesSrc = Join-Path $RepoRoot "acr\config\job-profiles"

if (-not (Test-Path $SkillsSrc)) {
    throw "Skills directory not found: $SkillsSrc"
}
if (-not (Test-Path (Join-Path $ValidatorOut "AEAssist4.Timeline.Validator.dll"))) {
    throw "Timeline.Validator output not found: $ValidatorOut. Build acr/AEAssist.ACR.sln first."
}

if (Test-Path $OutDir) {
    Remove-Item -Recurse -Force $OutDir
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# 1. Copy user-facing skills, installer scripts, & Python visualization scripts.
Get-ChildItem -Path $SkillsSrc -Directory -Filter "aeassist4-*" | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination $OutDir -Recurse -Force
}
Copy-Item -Path (Join-Path $SkillsSrc "scripts") -Destination $OutDir -Recurse -Force
Copy-Item -Path (Join-Path $SkillsSrc "timeline-bundle.README.md") -Destination (Join-Path $OutDir "README.md") -Force
Copy-Item -Path (Join-Path $SkillsSrc "install-skills.ps1") -Destination (Join-Path $OutDir "install-skills.ps1") -Force
Copy-Item -Path (Join-Path $SkillsSrc "install-skills.bat") -Destination (Join-Path $OutDir "install-skills.bat") -Force
Copy-Item -Path (Join-Path $SkillsSrc "open-studio.bat") -Destination (Join-Path $OutDir "open-studio.bat") -Force

# 2. Copy self-contained Timeline.Validator CLI into cli/ (runtime files + whitelisted data dirs only).
$CliDest = Join-Path $OutDir "cli"
New-Item -ItemType Directory -Force -Path $CliDest | Out-Null
Get-ChildItem -Path $ValidatorOut -File |
    Where-Object { $_.Extension -notin @(".pdb", ".xml") } |
    Copy-Item -Destination $CliDest -Force
foreach ($cliDataDir in @("job-profiles", "Resources", "zh-Hans")) {
    $src = Join-Path $ValidatorOut $cliDataDir
    if (Test-Path $src) {
        Copy-Item -Path $src -Destination $CliDest -Recurse -Force
    }
}

# 3. Copy job-profiles into job-profiles/.
$ProfilesDest = Join-Path $OutDir "job-profiles"
New-Item -ItemType Directory -Force -Path $ProfilesDest | Out-Null
if (Test-Path $ProfilesSrc) {
    Copy-Item -Path (Join-Path $ProfilesSrc "*.json") -Destination $ProfilesDest -Force
}

# 4. Export ACR capability manifests into capabilities/.
$CapsDest = Join-Path $OutDir "capabilities"
New-Item -ItemType Directory -Force -Path $CapsDest | Out-Null
if (-not $SkipCapabilityExport -and (Test-Path $AcrDir)) {
    $CliDll = Join-Path $CliDest "AEAssist4.Timeline.Validator.dll"
    & dotnet $CliDll export-capabilities --acr-dir $AcrDir --out-dir $CapsDest
    if ($LASTEXITCODE -ne 0) {
        throw "export-capabilities failed with exit code $LASTEXITCODE"
    }
}

# 5. Drop runtime logs re-created by the capability export.
$CliLog = Join-Path $CliDest "Log"
if (Test-Path $CliLog) {
    Remove-Item -Recurse -Force $CliLog
}
Get-ChildItem -Path $CliDest -Recurse -File -Filter "*.log" | Remove-Item -Force

Write-Host "OK   packaged TimelineSkills -> $OutDir"

if ($Zip) {
    $ZipPath = "$OutDir.zip"
    if (Test-Path $ZipPath) {
        Remove-Item -Force $ZipPath
    }
    Compress-Archive -Path (Join-Path $OutDir "*") -DestinationPath $ZipPath -Force
    Write-Host "OK   archived -> $ZipPath"
}
