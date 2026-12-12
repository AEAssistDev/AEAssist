[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$OutDir = "",
    [switch]$IncludePdb
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $RepoRoot "Output\$Configuration\OssRelease"
} else {
    $OutDir = [System.IO.Path]::GetFullPath($OutDir)
}

$CoreSrc = Join-Path $RepoRoot "Output\$Configuration\AEAssist4\Core"
$ResourcesSrc = Join-Path $CoreSrc "Resources"
$TimelineSkillsSrc = Join-Path $RepoRoot "Output\$Configuration\TimelineSkills"
$TimelinesSrc = Join-Path $RepoRoot "acr\config\timelines\_baseline"
$LoaderManifestPath = Join-Path $RepoRoot "Output\$Configuration\AEAssist4\AEAssist4.Loader.json"
$ContractVersionSource = Join-Path $RepoRoot "src\AEAssist4.CombatRoutine.Contracts\Identity\PackageIdentity.cs"

if (-not (Test-Path (Join-Path $CoreSrc "AEAssist4.dll"))) {
    throw "Core output not found: $CoreSrc. Build AEAssist4.sln ($Configuration|x64) first."
}
if (-not (Test-Path $ResourcesSrc)) {
    throw "Core Resources directory not found: $ResourcesSrc. Build AEAssist4.sln ($Configuration|x64) first."
}
if (-not (Test-Path (Join-Path $TimelineSkillsSrc "cli\AEAssist4.Timeline.Validator.dll")) -or
    -not (Test-Path (Join-Path $TimelineSkillsSrc "open-studio.bat"))) {
    throw "TimelineSkills output not found or incomplete: $TimelineSkillsSrc. Run tools/package-timeline-skills.ps1 ($Configuration) first."
}

if (-not (Test-Path (Join-Path $TimelinesSrc "timeline-repo.json"))) {
    throw "Official baseline timeline repository not found: $TimelinesSrc. Expected timeline-repo.json under acr/config/timelines/_baseline."
}

if (Test-Path $OutDir) {
    Remove-Item -Recurse -Force $OutDir
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$CoreDest = Join-Path $OutDir "Core"
$ResourcesDest = Join-Path $OutDir "Resources"
$TimelineSkillsDest = Join-Path $OutDir "TimelineSkills"
$TimelinesDest = Join-Path $OutDir "Timelines\_baseline"
New-Item -ItemType Directory -Force -Path $CoreDest, $ResourcesDest, $TimelineSkillsDest, $TimelinesDest | Out-Null

# 1. Stage Core runtime assemblies (excluding Resources, Loader, docs XML, deps.json, and optional PDBs).
$AllowedExtensions = if ($IncludePdb) { @(".dll", ".pdb") } else { @(".dll") }
$CoreSrcFull = (Resolve-Path $CoreSrc).Path
$ResourcesSrcPrefix = (Resolve-Path $ResourcesSrc).Path.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar

Get-ChildItem -Path $CoreSrcFull -Recurse -File | ForEach-Object {
    $full = $_.FullName
    if ($full.StartsWith($ResourcesSrcPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        return
    }
    if ($_.Name -like "AEAssist4.Loader.*") {
        return
    }
    if ($AllowedExtensions -notcontains $_.Extension.ToLowerInvariant()) {
        return
    }

    $rel = $full.Substring($CoreSrcFull.Length).TrimStart('\', '/')
    $destPath = Join-Path $CoreDest $rel
    $destDir = Split-Path -Parent $destPath
    if (-not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    }
    Copy-Item -Path $full -Destination $destPath -Force
}

# 2. Stage static Resources tree once at the runtime root.
$ResourcesSrcFull = (Resolve-Path $ResourcesSrc).Path
Get-ChildItem -Path $ResourcesSrcFull -Recurse -File | ForEach-Object {
    $rel = $_.FullName.Substring($ResourcesSrcFull.Length).TrimStart('\', '/')
    $destPath = Join-Path $ResourcesDest $rel
    $destDir = Split-Path -Parent $destPath
    if (-not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    }
    Copy-Item -Path $_.FullName -Destination $destPath -Force
}

# 3. Stage TimelineSkills bundle (excluding *.xml and optional PDBs).
$TimelineSkillsSrcFull = (Resolve-Path $TimelineSkillsSrc).Path
$TimelineSkillsExcludedExtensions = if ($IncludePdb) { @(".xml") } else { @(".xml", ".pdb") }
Get-ChildItem -Path $TimelineSkillsSrcFull -Recurse -File | ForEach-Object {
    if ($TimelineSkillsExcludedExtensions -contains $_.Extension.ToLowerInvariant()) {
        return
    }
    $rel = $_.FullName.Substring($TimelineSkillsSrcFull.Length).TrimStart('\', '/')
    $destPath = Join-Path $TimelineSkillsDest $rel
    $destDir = Split-Path -Parent $destPath
    if (-not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    }
    Copy-Item -Path $_.FullName -Destination $destPath -Force
}

# 3b. Stage the official baseline timeline repository (`Timelines/_baseline`, schema v1 manifest + schema v4 axes).
# 副本轴为发布必需项；职业轴（jobs/）允许整目录缺失——官方职业轴正在重排，空仓库只带副本轴。
$TimelinesSrcFull = (Resolve-Path $TimelinesSrc).Path
foreach ($child in @("timeline-repo.json", "encounters")) {
    $source = Join-Path $TimelinesSrcFull $child
    if (-not (Test-Path $source)) {
        throw "Official baseline timeline content missing: $source"
    }
    Copy-Item -Path $source -Destination $TimelinesDest -Recurse -Force
}
$JobsSource = Join-Path $TimelinesSrcFull "jobs"
if (Test-Path $JobsSource) {
    Copy-Item -Path $JobsSource -Destination $TimelinesDest -Recurse -Force
}
$EncounterCount = @(Get-ChildItem -Path (Join-Path $TimelinesDest "encounters") -Recurse -File -Filter "*.encounter.json").Count
$JobCount = 0
if (Test-Path (Join-Path $TimelinesDest "jobs")) {
    $JobCount = @(Get-ChildItem -Path (Join-Path $TimelinesDest "jobs") -Recurse -File -Filter "*.job.json").Count
}
if ($EncounterCount -lt 1) {
    throw "Official baseline timeline repository is empty (encounters=$EncounterCount)."
}
if ($JobCount -lt 1) {
    Write-Warning "Official baseline timeline repository ships encounters only (no *.job.json under jobs/)."
}

# 4. Pre-upload hygiene and contract assertions.
$RequiredFiles = @(
    "Core\AEAssist4.dll",
    "Core\AEAssist4.CombatRoutine.Contracts.dll",
    "Core\AEAssist4.Jobs.dll",
    "Resources\Spells\Icon\iconframe.png",
    "TimelineSkills\open-studio.bat",
    "TimelineSkills\cli\AEAssist4.Timeline.Validator.dll",
    "Timelines\_baseline\timeline-repo.json"
)
foreach ($req in $RequiredFiles) {
    $reqPath = Join-Path $OutDir $req
    if (-not (Test-Path $reqPath)) {
        throw "Required OSS release file missing: $req"
    }
}

$RuntimeGeneratedDirs = @("Log", "OnlineData", "CombatRoutine", "ACR")
$OutDirFull = (Resolve-Path $OutDir).Path

Get-ChildItem -Path $OutDirFull -Recurse -Directory | ForEach-Object {
    $relDir = $_.FullName.Substring($OutDirFull.Length).TrimStart('\', '/')
    $segments = $relDir -split '[\\/]'
    if (@($segments | Where-Object { $RuntimeGeneratedDirs -contains $_ }).Count -gt 0) {
        throw "Runtime-generated or external directory must not be staged for OSS upload: $relDir"
    }
}

$StagedFiles = Get-ChildItem -Path $OutDirFull -Recurse -File
foreach ($file in $StagedFiles) {
    $rel = $file.FullName.Substring($OutDirFull.Length).TrimStart('\', '/')
    if ($rel -match '[^\x00-\x7F]') {
        throw "Non-ASCII path is not allowed in OSS staging: $rel"
    }
    if ($file.Name -like "AEAssist4.Loader.*") {
        throw "Loader file must not be staged in OSS payload: $rel"
    }
    if ($file.Extension -eq ".xml") {
        throw "Unexpected XML metadata file in OSS payload: $rel"
    }
    if ($file.Extension -eq ".log") {
        throw "Runtime log file must not be staged for OSS upload: $rel"
    }
    if ($file.Extension -eq ".json" -and ($rel.StartsWith("Core\", [System.StringComparison]::OrdinalIgnoreCase) -or $rel.StartsWith("Resources\", [System.StringComparison]::OrdinalIgnoreCase))) {
        throw "Unexpected metadata JSON file under Core/Resources in OSS payload: $rel"
    }
    if (-not $IncludePdb -and $file.Extension -eq ".pdb") {
        throw "Unexpected PDB file in OSS payload without -IncludePdb: $rel"
    }
}

# 5. Resolve deterministic metadata & write manifest.json (sorted ordinal, no timestamps, UTF-8 without BOM).
$ContractVersion = 2
if (Test-Path $ContractVersionSource) {
    $contractText = Get-Content -Path $ContractVersionSource -Raw
    if ($contractText -match 'public\s+const\s+int\s+Current\s*=\s*(\d+)\s*;') {
        $ContractVersion = [int]$Matches[1]
    }
}

$MinLoaderVersion = "0.0.0.1"
if (Test-Path $LoaderManifestPath) {
    $loaderJson = Get-Content -Path $LoaderManifestPath -Raw | ConvertFrom-Json
    if ($loaderJson.AssemblyVersion) {
        $MinLoaderVersion = [string]$loaderJson.AssemblyVersion
    }
}

$Sha256 = [System.Security.Cryptography.SHA256]::Create()
try {
    $FileEntries = @(
        $StagedFiles |
        ForEach-Object {
            $relPosix = $_.FullName.Substring($OutDirFull.Length).TrimStart('\', '/') -replace '\\', '/'
            $moduleName = if ($relPosix.StartsWith("Core/", [System.StringComparison]::Ordinal)) {
                "core"
            } elseif ($relPosix.StartsWith("Resources/", [System.StringComparison]::Ordinal)) {
                "resources"
            } elseif ($relPosix.StartsWith("TimelineSkills/", [System.StringComparison]::Ordinal)) {
                "timeline-skills"
            } elseif ($relPosix.StartsWith("Timelines/", [System.StringComparison]::Ordinal)) {
                "timelines"
            } else {
                "other"
            }

            $stream = [System.IO.File]::OpenRead($_.FullName)
            try {
                $hashBytes = $Sha256.ComputeHash($stream)
            } finally {
                $stream.Dispose()
            }
            $hashHex = ([System.BitConverter]::ToString($hashBytes) -replace '-', '').ToLowerInvariant()

            [ordered]@{
                path   = $relPosix
                module = $moduleName
                size   = [int64]$_.Length
                sha256 = $hashHex
            }
        } |
        Sort-Object { [string]$_.path } -Culture ([System.Globalization.CultureInfo]::InvariantCulture)
    )
} finally {
    $Sha256.Dispose()
}

# 可选内容包：默认带官方时间轴数据，时间轴创作 CLI 默认按需安装；体积/文件数由清单直接统计。
$OptionalModuleDefaults = [ordered]@{
    "timelines"       = @{ displayKey = "updater.optional.timelines"; defaultSelected = $true }
    "timeline-skills" = @{ displayKey = "updater.optional.timelineSkills"; defaultSelected = $false }
}

$OptionalModules = @(
    foreach ($optionalId in $OptionalModuleDefaults.Keys) {
        $optionalFiles = @($FileEntries | Where-Object { $_.module -eq $optionalId })
        if ($optionalFiles.Count -eq 0) { continue }
        $optionalBytes = [int64]0
        foreach ($optionalFile in $optionalFiles) { $optionalBytes += [int64]$optionalFile.size }
        [ordered]@{
            id              = $optionalId
            displayKey      = $OptionalModuleDefaults[$optionalId].displayKey
            defaultSelected = [bool]$OptionalModuleDefaults[$optionalId].defaultSelected
            fileCount       = $optionalFiles.Count
            sizeBytes       = $optionalBytes
        }
    }
)

$Manifest = [ordered]@{
    schemaVersion       = 1
    contractVersion     = $ContractVersion
    minLoaderVersion    = $MinLoaderVersion
    runtimeIgnoredPaths = @("Log/", "OnlineData/", "CombatRoutine/", "ACR/")
    optionalModules     = $OptionalModules
    files               = $FileEntries
}

$ManifestJson = ($Manifest | ConvertTo-Json -Depth 5) -replace "`r`n", "`n"
$ManifestPath = Join-Path $OutDirFull "manifest.json"
[System.IO.File]::WriteAllText($ManifestPath, $ManifestJson + "`n", (New-Object System.Text.UTF8Encoding($false)))

$TotalBytes = ($StagedFiles | Measure-Object -Property Length -Sum).Sum
$TotalMB = [math]::Round($TotalBytes / 1MB, 2)
Write-Host ("OK   packaged OssRelease -> {0} ({1} files, {2} MB, includes Core + Resources + TimelineSkills + Timelines)" -f $OutDirFull, $FileEntries.Count, $TotalMB)
