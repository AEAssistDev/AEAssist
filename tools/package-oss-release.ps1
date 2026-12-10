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
$AcrSrc = Join-Path $RepoRoot "Output\$Configuration\ACR"
$LoaderManifestPath = Join-Path $RepoRoot "Output\$Configuration\AEAssist4\AEAssist4.Loader.json"
$ContractVersionSource = Join-Path $RepoRoot "src\AEAssist4.CombatRoutine.Contracts\Identity\PackageIdentity.cs"

if (-not (Test-Path (Join-Path $CoreSrc "AEAssist4.dll"))) {
    throw "Core output not found: $CoreSrc. Build AEAssist4.sln ($Configuration|x64) first."
}
if (-not (Test-Path $ResourcesSrc)) {
    throw "Core Resources directory not found: $ResourcesSrc. Build AEAssist4.sln ($Configuration|x64) first."
}
if (-not (Test-Path $AcrSrc)) {
    throw "ACR output directory not found: $AcrSrc. Build acr/AEAssist.ACR.sln ($Configuration|x64) first."
}

if (Test-Path $OutDir) {
    Remove-Item -Recurse -Force $OutDir
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$CoreDest = Join-Path $OutDir "Core"
$ResourcesDest = Join-Path $OutDir "Resources"
$AcrDest = Join-Path $OutDir "ACR"
New-Item -ItemType Directory -Force -Path $CoreDest, $ResourcesDest, $AcrDest | Out-Null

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

# 3. Stage ACR package directories (only managed DLLs and optional PDBs).
$AcrPackageCount = 0
Get-ChildItem -Path $AcrSrc -Directory | Sort-Object Name | ForEach-Object {
    $pkgName = $_.Name
    $pkgSrcFull = $_.FullName
    $pkgDest = Join-Path $AcrDest $pkgName
    New-Item -ItemType Directory -Force -Path $pkgDest | Out-Null

    Get-ChildItem -Path $pkgSrcFull -Recurse -File | ForEach-Object {
        if ($AllowedExtensions -notcontains $_.Extension.ToLowerInvariant()) {
            return
        }
        $rel = $_.FullName.Substring($pkgSrcFull.Length).TrimStart('\', '/')
        $destPath = Join-Path $pkgDest $rel
        $destDir = Split-Path -Parent $destPath
        if (-not (Test-Path $destDir)) {
            New-Item -ItemType Directory -Force -Path $destDir | Out-Null
        }
        Copy-Item -Path $_.FullName -Destination $destPath -Force
    }

    if (Test-Path (Join-Path $pkgDest "$pkgName.dll")) {
        $AcrPackageCount++
    }
}

# 4. Pre-upload hygiene and contract assertions.
$RequiredFiles = @(
    "Core\AEAssist4.dll",
    "Core\AEAssist4.CombatRoutine.Contracts.dll",
    "Core\AEAssist4.JobPack.Contracts.dll",
    "Resources\Spells\Icon\iconframe.png"
)
foreach ($req in $RequiredFiles) {
    $reqPath = Join-Path $OutDir $req
    if (-not (Test-Path $reqPath)) {
        throw "Required OSS release file missing: $req"
    }
}
if ($AcrPackageCount -lt 1) {
    throw "No valid ACR package (<PkgName>/<PkgName>.dll) found under $AcrDest"
}

$ForbiddenAcrContracts = @("AEAssist4.CombatRoutine.Contracts.dll", "AEAssist4.JobPack.Contracts.dll")
foreach ($forbidden in $ForbiddenAcrContracts) {
    $hits = Get-ChildItem -Path $AcrDest -Recurse -File -Filter $forbidden
    if ($hits) {
        throw "Forbidden host contract found under ACR staging: $($hits[0].FullName)"
    }
}

$RuntimeGeneratedDirs = @("Log", "Timelines", "OnlineData", "CombatRoutine")
$OutDirFull = (Resolve-Path $OutDir).Path

Get-ChildItem -Path $OutDirFull -Recurse -Directory | ForEach-Object {
    $relDir = $_.FullName.Substring($OutDirFull.Length).TrimStart('\', '/')
    $segments = $relDir -split '[\\/]'
    if ($RuntimeGeneratedDirs -contains $segments[0]) {
        throw "Runtime-generated directory must not be staged for OSS upload: $relDir"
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
    if ($file.Extension -in @(".xml", ".json")) {
        throw "Unexpected metadata file in OSS payload before manifest generation: $rel"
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
            } elseif ($relPosix -match '^ACR/([^/]+)/') {
                "acr:$($Matches[1])"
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

$Manifest = [ordered]@{
    schemaVersion       = 1
    contractVersion     = $ContractVersion
    minLoaderVersion    = $MinLoaderVersion
    runtimeIgnoredPaths = @("Log/", "Timelines/", "OnlineData/", "CombatRoutine/")
    files               = $FileEntries
}

$ManifestJson = ($Manifest | ConvertTo-Json -Depth 5) -replace "`r`n", "`n"
$ManifestPath = Join-Path $OutDirFull "manifest.json"
[System.IO.File]::WriteAllText($ManifestPath, $ManifestJson + "`n", (New-Object System.Text.UTF8Encoding($false)))

$TotalBytes = ($StagedFiles | Measure-Object -Property Length -Sum).Sum
$TotalMB = [math]::Round($TotalBytes / 1MB, 2)
Write-Host ("OK   packaged OssRelease -> {0} ({1} files, {2} MB, {3} ACR packages)" -f $OutDirFull, $FileEntries.Count, $TotalMB, $AcrPackageCount)
