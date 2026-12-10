# 全仓删减重构后的收尾门禁：转发到 tools/gate/gate-run.ps1 -Tier full -Subset all，并追加文档链与行号引用检查。
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
Set-Location $root

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\gate\gate-run.ps1') -Tier full -Subset all
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'docs\conventions\check-agents-chains.ps1')
exit $LASTEXITCODE
