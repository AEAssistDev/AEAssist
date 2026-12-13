[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$SourceDir = "",
    [string]$DestinationRoot = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Stage the official baseline timeline repository into the local development runtime layout
# (`Output/<Config>/Timelines/_baseline`), so a plugin or simulator launched from
# `Output/<Config>/` sees the same timelines the release package ships.
#
# `RuntimePathLayout.ResolveTimelinesDirectory` looks for `{RuntimeRoot}/Timelines` first and
# then falls back to the `Output/<Config>/Timelines` sibling, exactly like ACR and TimelineSkills.

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($SourceDir)) {
    $SourceDir = Join-Path $RepoRoot "Output\$Configuration\OssRelease\Timelines\_baseline"
} else {
    $SourceDir = [System.IO.Path]::GetFullPath($SourceDir)
}
if ([string]::IsNullOrWhiteSpace($DestinationRoot)) {
    $DestinationRoot = Join-Path $RepoRoot "Output\$Configuration\Timelines"
} else {
    $DestinationRoot = [System.IO.Path]::GetFullPath($DestinationRoot)
}

if (-not (Test-Path (Join-Path $SourceDir "timeline-repo.json"))) {
    throw "Packaged baseline timeline repository not found: $SourceDir. Run tools/package-oss-release.ps1 -Configuration $Configuration first."
}

# `_baseline` is the only build-owned repository. Third-party repositories a developer installed
# next to it are preserved, so re-running the build never deletes hand-installed timelines.
$Destination = Join-Path $DestinationRoot "_baseline"
if (Test-Path $Destination) {
    Remove-Item -Recurse -Force $Destination
}
New-Item -ItemType Directory -Force -Path $DestinationRoot | Out-Null

Copy-Item -Path $SourceDir -Destination $DestinationRoot -Recurse -Force

if (-not (Test-Path (Join-Path $Destination "timeline-repo.json"))) {
    throw "Staged dev timeline repository is incomplete: $Destination"
}

$EncounterCount = @(Get-ChildItem -Path (Join-Path $Destination "encounters") -Recurse -File -Filter "*.encounter.json").Count
if ($EncounterCount -lt 1) {
    throw "Staged dev timeline repository has no encounter axes: $Destination"
}
$JobCount = 0
$JobsDirectory = Join-Path $Destination "jobs"
if (Test-Path $JobsDirectory) {
    $JobCount = @(Get-ChildItem -Path $JobsDirectory -Recurse -File -Filter "*.job.json").Count
}

Write-Host ("OK   staged dev Timelines -> {0} ({1} encounter axes, {2} job axes)" -f $DestinationRoot, $EncounterCount, $JobCount)
