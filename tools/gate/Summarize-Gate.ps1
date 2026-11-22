# gate 汇总器（最小版，只读）：合并已有的 fflogs-benchmark JSON 与 eval kpi JSON，
# 给出一份机读报告与一个退出码。不重跑任何命令。
#
# 退出码：0 = 无硬项失败；1 = 至少一个硬项失败；2 = 输入缺失或无法解析。
# 硬项（与 docs/ai-acr/evaluation.md 的 KPI 门一致）：
#   - benchmark 的 ledgerClosed 为 false（ledger 不闭合）
#   - KPI 的 control-violations > 0
#   - KPI 的 dot-uptime < 0.95（该场未关 DoT 时）
# ai ratio 与 submission 提议线不计入退出码，只写进报告，待用户确认后再纳入。
#
# 用法：
#   pwsh -File tools\gate\Summarize-Gate.ps1 -Benchmarks <path,...> -Kpi <path> -Out <path>

# 输入经环境变量传入（不用 param 块，便于 scriptblock 方式调用，绕开未签名脚本的执行策略）：
#   GATE_BENCH  以逗号分隔的 benchmark JSON 路径
#   GATE_KPI    eval kpi JSON 路径（可空）
#   GATE_OUT    输出报告路径
$Benchmarks = @(($env:GATE_BENCH -split ',') | Where-Object { $_ })
$Kpi = $env:GATE_KPI
$Out = $env:GATE_OUT

$ErrorActionPreference = 'Stop'
$hardFailures = New-Object System.Collections.Generic.List[string]
$benchSummaries = New-Object System.Collections.Generic.List[object]

foreach ($path in $Benchmarks) {
    if (-not (Test-Path $path)) { Write-Error "benchmark JSON missing: $path"; exit 2 }
    $b = Get-Content $path -Raw | ConvertFrom-Json
    $closedRows = @($b.rows | Where-Object { -not $_.ledgerClosed }).Count
    if ($closedRows -gt 0) { $hardFailures.Add("$($b.axis): ledgerClosed=false on $closedRows row(s)") }
    $benchSummaries.Add([ordered]@{
        axis         = $b.axis
        input        = $b.input
        parses       = $b.parses
        aiRatio      = $b.aiRatio
        submission   = [math]::Round(($b.rows | Measure-Object -Property submissionRate -Average).Average, 4)
        ledgerClosed = ($closedRows -eq 0)
        procScript   = $b.procScript.assumptionLine
    })
}

$kpiSummary = $null
if ($Kpi) {
    if (-not (Test-Path $Kpi)) { Write-Error "kpi JSON missing: $Kpi"; exit 2 }
    $k = Get-Content $Kpi -Raw | ConvertFrom-Json
    $controlRow = $null; $dotRow = $null
    foreach ($ep in $k.episodes) {
        foreach ($row in $ep.metrics) {
            if ($row.id -eq 'control-violations' -and $row.status -eq 'measured' -and $row.value -gt 0) { $controlRow = $ep }
            if ($row.id -eq 'dot-uptime' -and $row.status -eq 'measured' -and $row.value -lt 0.95) { $dotRow = $ep }
        }
    }
    if ($controlRow) { $hardFailures.Add("KPI control-violations > 0 in an episode") }
    if ($dotRow) { $hardFailures.Add("KPI dot-uptime < 0.95 in an episode") }
    $kpiSummary = [ordered]@{ path = $Kpi; schemaVersion = $k.schemaVersion; formulaVersion = $k.formulaVersion }
}

$exit = if ($hardFailures.Count -gt 0) { 1 } else { 0 }
# GATE_NO_FAIL=1：只读接入（CI KPI 只读阶段）。硬项仍写进报告（exitCode 字段仍为 1），
# 但进程退出 0，job 不判红。
$reportOnly = ($env:GATE_NO_FAIL -eq '1')
$failArray = [string[]]$hardFailures.ToArray()
$benchArray = [object[]]$benchSummaries.ToArray()
$report = [ordered]@{
    schemaVersion = 'gate-summary-v1'
    exitCode      = $exit
    hardFailures  = $failArray
    benchmarks    = $benchArray
    kpi           = $kpiSummary
    note          = 'ai ratio and submission proposal lines are reported, not gated (pending user confirmation)'
}
$dir = Split-Path -Parent $Out
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
$report | ConvertTo-Json -Depth 6 | Set-Content -Path $Out -Encoding UTF8
Write-Output "gate exit=$exit hardFailures=$($hardFailures.Count) reportOnly=$reportOnly -> $Out"
# 不用 exit：在 scriptblock 里调用时裸 exit 会结束整个 shell。改为把码写进 $global:GateExitCode，
# CI 步骤里 reportOnly 时强制 0。
$global:GateExitCode = if ($reportOnly) { 0 } else { $exit }
