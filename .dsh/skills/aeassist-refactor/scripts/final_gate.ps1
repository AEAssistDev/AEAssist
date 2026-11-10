# Full release gate for the whole-repo comment/prune pass.
# Mirrors docs/combat-routine-release-baseline.md "CI" (sec 91-116) exactly.
# Local deviations (documented in that session):
#   * tests use the in-process xunit v3 runner instead of `dotnet test`
#     (VSTest testhost hits Win32Exception(5): access denied on this box)
#   * $env:TEMP/$env:TMP redirected (the default temp dir is not writable to test proc)
#   * Summarize-Gate.ps1 invoked via [scriptblock]::Create + env vars (its $Out is empty with -File)
# Do NOT use artifacts/gate-run.ps1 — it references removed projects (Planner.Tests / Planner.Cli / ACR.Shared).
$ErrorActionPreference = 'Continue'
$root = 'G:\Work\AEAssist4'
Set-Location $root
$env:TEMP = "$root\.tmp\ae4test"
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
$env:DOC_REFERENCE_SOFT = '1'
$log = "$root\artifacts\final-gate.log"
New-Item -ItemType Directory -Force -Path "$root\artifacts" | Out-Null
Remove-Item $log -ErrorAction SilentlyContinue
$fail = 0

function Rec([string]$name, [int]$code) {
    Add-Content $log "=== $name exit=$code"
    Write-Host ("{0,-34} exit={1}" -f $name, $code)
    if ($code -ne 0) { $script:fail = 1 }
}
function RunStep([string]$name, [string]$outFile, [scriptblock]$body) {
    Add-Content $log "=== BEGIN $name ==="
    & $body > "$root\artifacts\$outFile" 2>&1
    Rec $name $LASTEXITCODE
    Get-Content "$root\artifacts\$outFile" -Tail 12 | Add-Content $log
}

# 1. Build (Debug type-check + Release x64 + Experimental x64 last).
RunStep 'build debug' 'fg-build-debug.log' { dotnet build AEAssist4.sln -c Debug --nologo -v:q }
RunStep 'build release x64' 'fg-build-release.log' { dotnet build AEAssist4.sln -c Release -p:Platform=x64 --nologo -v:q }

$trainer = 'Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll'
$codegen = 'Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll'

# 2. Facts export + Codegen verify (serial: verify reads what export wrote).
RunStep 'facts export' 'fg-facts.log' { dotnet $trainer facts-export --out=artifacts/codegen/facts.json }
RunStep 'codegen verify' 'fg-codegen.log' { dotnet $codegen --verify --in=artifacts/codegen/facts.json --out=src/AEAssist4.CombatRoutine.Ai/Generated/Facts.g.cs }

# 3. A7 KPI read-only + gate summary.
RunStep 'eval kpi (read-only)' 'fg-kpi.log' {
    dotnet $trainer eval kpi --allow-research --suite=reference --thresholds=config/thresholds-7.5.json --json=artifacts/reports/kpi/ci.json
}
$env:GATE_KPI = 'artifacts/reports/kpi/ci.json'
$env:GATE_OUT = 'artifacts/reports/gate/gate-summary.json'
$env:GATE_NO_FAIL = '1'
$env:GATE_BENCH = ''
RunStep 'gate summary (read-only)' 'fg-summary.log' {
    $sb = [scriptblock]::Create((Get-Content "$root\tools\gate\Summarize-Gate.ps1" -Raw -Encoding UTF8))
    & $sb
}

# 4. Test suites (in-process). DOC_REFERENCE_SOFT=1 turns the soft doc-ref net hard.
RunStep 'CombatRoutine.Tests' 'fg-test-crt.log' {
    & 'test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.exe' -automated -noColor
}
RunStep 'CombatRoutine.Fidelity' 'fg-test-fid.log' {
    & 'test/AEAssist4.CombatRoutine.Fidelity/bin/x64/Release/AEAssist4.CombatRoutine.Fidelity.exe' -automated -noColor
}
RunStep 'Analyzers.Tests' 'fg-test-an.log' {
    & 'test/AEAssist4.Analyzers.Tests/bin/x64/Release/AEAssist4.Analyzers.Tests.exe' -automated -noColor
}

# 5. ACR end-to-end acceptance (must use Output/Release DLL).
RunStep 'AI run (six phases)' 'fg-airun.log' {
    dotnet Output/Release/Simulator/AEAssist4.Simulator.dll --ai-run
}

# 6. Benchmark gate.
RunStep 'Benchmark gate' 'fg-bench.log' {
    dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks
}

# 7. Experimental configuration build — MUST be last (overwrites the Release ACR package).
RunStep 'build experimental x64' 'fg-build-exp.log' { dotnet build AEAssist4.sln -c Experimental -p:Platform=x64 --nologo -v:q }

Write-Host ''
Write-Host ("FINAL: {0}" -f $(if ($script:fail) { 'FAIL' } else { 'ALL PASS' }))
Add-Content $log ("=== FINAL {0} ===" -f $(if ($script:fail) { 'FAIL' } else { 'ALL PASS' }))
exit $script:fail
