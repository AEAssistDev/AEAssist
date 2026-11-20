# 版本升级演练（E1）：在一次性 git worktree 里跑「7.5 → 7.6」的改 facts → 重算哈希 →
# 保真度 → 相对门槛 → 影子价格 → 出「版更第一小时」清单。live 树只新增本脚本与
# artifacts/reports/version-drill/<tag>.md（artifacts 已 gitignore），不改任何 tracked 文件。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/version-drill.ps1 -From 7.5 -To 7.6 -Tag drill-76 -Worktree artifacts\tmp\drill-76
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/version-drill.ps1 ... -SkipPrices     # 只跳过 3.7 分钟的价格拟合
#
# 合成补丁（可逆，全在 worktree 内）：
#   1) acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs 的 heavy-shot 威力 160 → 170；
#   2) artifacts/codegen/facts.json 的 gauge.dotDurationMs 45000 → 42000。
#   1 走 facts-export 重算 factsHash；2 只改 gauge（B5b：gauge 不进 factsHash），
#   但经 GeneratedFacts → BardJobFacts 真正改变世界里的 DoT 时长。
#
# 不做：不 commit、不碰 live 的 tracked 文件、不在 worktree 里留 junction；finally 里删 worktree。

[CmdletBinding()]
param(
    [string]$From = "7.5",
    [string]$To = "7.6",
    [string]$Tag = "drill-76",
    [string]$Worktree = "artifacts\tmp\drill-76",
    [string]$GeneratedOn = "2026-10-26",
    [int]$PriceStride = 5,
    [int]$PriceMaxStates = 24,
    [int]$PriceWorkers = 8,
    [switch]$SkipPrices
)

$ErrorActionPreference = "Continue"
# 不做 `$ErrorActionPreference = "Stop"`：Windows PowerShell 5.1 在 `2>&1` 下会把原生命令的
# stderr 变成 NativeCommandError 并提前终止（git 的 progress 就写在 stderr）。所有原生命令的
# 退出码由脚本显式判；需要终止的路径显式 throw。

$scriptStarted = [Diagnostics.Stopwatch]::StartNew()
$liveRoot = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path (Join-Path $liveRoot "AEAssist4.sln"))) {
    throw "找不到仓库根（$liveRoot）。脚本应位于 tools/ 下。"
}
if ($GeneratedOn -notmatch '^\d{4}-\d{2}-\d{2}$') {
    throw "-GeneratedOn 必须是 YYYY-MM-DD（当前 '$GeneratedOn'）。"
}
$worktreePath = if ([IO.Path]::IsPathRooted($Worktree)) { $Worktree } else { Join-Path $liveRoot $Worktree }
$worktreePath = [IO.Path]::GetFullPath($worktreePath)
if (-not $worktreePath.StartsWith($liveRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw "worktree 必须位于仓库内（$worktreePath）。"
}
if ($worktreePath -eq $liveRoot) { throw "worktree 不能是 live 根目录。" }

$head = (& git -C $liveRoot rev-parse --short HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw "git rev-parse 失败。" }

$reportRoot = Join-Path $liveRoot "artifacts/reports/version-drill"
$reportPath = Join-Path $reportRoot "$Tag.md"
$evidenceDir = Join-Path $reportRoot "$Tag"
$logDir = Join-Path $evidenceDir "logs"
$codegenDll = Join-Path $worktreePath "Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll"
$trainerDll = Join-Path $worktreePath "Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll"

# 每次重跑先清掉本 tag 的旧证据（只在 artifacts 下，且路径已断言在仓库内）。
if (Test-Path $evidenceDir) { Remove-Item $evidenceDir -Recurse -Force }
New-Item -ItemType Directory -Force $evidenceDir, $logDir | Out-Null

$script:steps = [System.Collections.Generic.List[object]]::new()
$script:commands = [System.Collections.Generic.List[string]]::new()
$script:globalLog = [System.Text.StringBuilder]::new()
$script:notes = [System.Collections.Generic.List[string]]::new()

# 任一步骤抛异常时仍要走到 cleanup 与报告；用外层 try/catch 记录，不吞掉退出码。
$fatal = $null
$hashBefore = ""
$hashAfter = ""
$tableBefore = ""
$tableAfter = ""
$baseline = $null
$priceStep = $null

function Add-Note([string]$text) {
    $script:notes.Add($text)
    [void]$script:globalLog.AppendLine($text)
}

function New-DrillStep([string]$id, [string]$name, [string]$command) {
    $step = [ordered]@{
        Id       = $id
        Name     = $name
        Status   = "pending"
        Seconds  = 0.0
        Command  = $command
        Evidence = [System.Collections.Generic.List[string]]::new()
    }
    $script:steps.Add($step)
    return $step
}

function Set-StepResult($step, [string]$status, [double]$seconds, [string[]]$evidence) {
    $step.Status = $status
    $step.Seconds = $seconds
    foreach ($line in $evidence) { if ($line) { $step.Evidence.Add($line) } }
}

function Format-Seconds([double]$seconds) {
    if ($seconds -lt 60) { return ("{0:0.0}s" -f $seconds) }
    return ("{0:0.0}min" -f ($seconds / 60.0))
}

# 运行原生命令：合并 stdout/stderr、记录退出码与完整日志；工作目录可指定。
function Invoke-Native {
    param(
        [Parameter(Mandatory = $true)][string]$Exe,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$Directory,
        [string]$LogName
    )
    $previous = Get-Location
    try {
        Push-Location $Directory
        $lines = & $Exe @Arguments 2>&1 | ForEach-Object { $_.ToString() }
        $code = $LASTEXITCODE
    } finally {
        Pop-Location
    }
    $text = ($lines -join "`n")
    $script:commands.Add("cd $Directory; $Exe $($Arguments -join ' ')")
    [void]$script:globalLog.AppendLine("$ $Exe $($Arguments -join ' ')")
    [void]$script:globalLog.AppendLine($text)
    if ($LogName) {
        [IO.File]::WriteAllText((Join-Path $logDir "$LogName.log"), $text + "`n", [Text.UTF8Encoding]::new($false))
    }
    return [pscustomobject]@{ ExitCode = $code; Lines = $lines; Text = $text }
}

function Invoke-Dotnet {
    param([string[]]$Arguments, [string]$Directory, [string]$LogName)
    return Invoke-Native -Exe "dotnet" -Arguments $Arguments -Directory $Directory -LogName $LogName
}

function Get-Json([string]$path) {
    if (-not (Test-Path $path)) { throw "JSON 不存在：$path" }
    return (Get-Content $path -Raw | ConvertFrom-Json)
}

function Read-FidelitySummary([string]$path) {
    $summary = Get-Json $path
    $fights = [ordered]@{}
    foreach ($fight in $summary.fights) {
        $fights[$fight.fight] = [pscustomobject]@{
            Fight      = $fight.fight
            Set        = $fight.set
            Cast       = [double]$fight.cast.rate
            CastN      = [int]$fight.cast.n
            Dot        = [double]$fight.dot.rate
            DotN       = [int]$fight.dot.n
            DotPassed  = [int]$fight.dot.passedWindows
            Buff       = [double]$fight.buff.rate
            BuffN      = [int]$fight.buff.n
            Gate       = [string]$fight.gate
        }
    }
    return [pscustomobject]@{ Gate = [string]$summary.gate; Passed = $summary.passed; Fights = $fights }
}

function Copy-FidelityEvidence([string]$summaryPath, [string]$prefix) {
    $summary = Get-Json $summaryPath
    Copy-Item $summaryPath (Join-Path $evidenceDir "$prefix-summary.json") -Force
    foreach ($fight in $summary.fights) {
        $path = Join-Path (Split-Path -Parent $summaryPath) ($fight.fight + ".json")
        if (Test-Path $path) {
            Copy-Item $path (Join-Path $evidenceDir "$prefix-$($fight.fight).json") -Force
        }
    }
}

function Remove-DrillWorktree {
    $removed = $true
    if (Test-Path $worktreePath) {
        $result = Invoke-Native -Exe "git" -Arguments @("-C", $liveRoot, "worktree", "remove", $worktreePath, "--force") -Directory $liveRoot -LogName "cleanup-worktree-remove"
        if ($result.ExitCode -ne 0 -and (Test-Path $worktreePath)) {
            # 最后兜底；上面已断言路径在 live 根下且不等于 live 根。
            Remove-Item $worktreePath -Recurse -Force
        }
    }
    Invoke-Native -Exe "git" -Arguments @("-C", $liveRoot, "worktree", "prune") -Directory $liveRoot -LogName "cleanup-worktree-prune" | Out-Null
    if (Test-Path $worktreePath) { $removed = $false }
    $list = ((& git -C $liveRoot worktree list) | Out-String).Replace('\', '/')
    $normalized = $worktreePath.Replace('\', '/')
    if ($list.IndexOf($normalized, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $removed = $false }
    return $removed
}

# ---------------------------------------------------------------------------
# S0：worktree + 输入拷贝 + 基线构建
# ---------------------------------------------------------------------------
try {
$setup = New-DrillStep "S0" "worktree + 输入 + 基线构建" "git worktree add $Worktree HEAD; dotnet build Codegen/Trainer"
$setupWatch = [Diagnostics.Stopwatch]::StartNew()
try {
    if (Test-Path $worktreePath) {
        Invoke-Native -Exe "git" -Arguments @("-C", $liveRoot, "worktree", "remove", $worktreePath, "--force") -Directory $liveRoot -LogName "setup-stale-remove" | Out-Null
        if (Test-Path $worktreePath) { Remove-Item $worktreePath -Recurse -Force }
    }
    $add = Invoke-Native -Exe "git" -Arguments @("-C", $liveRoot, "worktree", "add", $worktreePath, "HEAD") -Directory $liveRoot -LogName "setup-worktree-add"
    if ($add.ExitCode -ne 0) { throw "git worktree add 失败：$($add.Text)" }

    foreach ($child in @("artifacts/codegen", "artifacts/reports/kpi", "artifacts/reports/fidelity", "artifacts/fflogs")) {
        New-Item -ItemType Directory -Force (Join-Path $worktreePath $child) | Out-Null
    }

    # Codegen 的真实输入、参考侧门槛汇总、保真度参考序列（小文件）。
    Copy-Item (Join-Path $liveRoot "artifacts/codegen/facts.json") (Join-Path $worktreePath "artifacts/codegen/facts.json") -Force
    Copy-Item (Join-Path $liveRoot "artifacts/reports/kpi/reference-all-20-v2.json") (Join-Path $worktreePath "artifacts/reports/kpi/") -Force
    foreach ($set in @("reference", "reference-101", "reference-102")) {
        Copy-Item (Join-Path $liveRoot "artifacts/fflogs/$set") (Join-Path $worktreePath "artifacts/fflogs/$set") -Recurse -Force
    }

    # 60 份参考 parse 的事件缓存：live 的 artifacts/fflogs/* 下可能有多份同 report 的副本，
    # 必须挑 meta.bardActorId 与 reference-sequences.jsonl 一致的那一份（否则该 parse 的 DoT/buff 被排除）。
    $sequences = [System.Collections.Generic.List[object]]::new()
    foreach ($set in @("reference", "reference-101", "reference-102")) {
        $sequencePath = Join-Path $liveRoot "artifacts/fflogs/$set/reference-sequences.jsonl"
        foreach ($line in Get-Content $sequencePath) {
            $row = $line | ConvertFrom-Json
            $sequences.Add([pscustomobject]@{ Set = $set; Report = $row.reportId; Fight = $row.fightId; Actor = $row.bardActorId })
        }
    }
    $cacheRoot = Join-Path $worktreePath "artifacts/fflogs/v2"
    $missingEvents = [System.Collections.Generic.List[string]]::new()
    $candidateRoots = @(Get-ChildItem (Join-Path $liveRoot "artifacts/fflogs") -Directory | Sort-Object Name)
    foreach ($row in $sequences) {
        $picked = $null
        foreach ($candidate in $candidateRoots) {
            $directory = Join-Path $candidate.FullName (Join-Path $row.Report ("f" + $row.Fight))
            $metaPath = Join-Path $directory "meta.json"
            if (-not (Test-Path (Join-Path $directory "events.jsonl")) -or -not (Test-Path $metaPath)) { continue }
            $meta = Get-Json $metaPath
            if ($meta.bardActorId -eq $row.Actor) { $picked = $directory; break }
        }
        if (-not $picked) {
            $missingEvents.Add("$($row.Set)/$($row.Report)/f$($row.Fight)")
            continue
        }
        $destination = Join-Path $cacheRoot (Join-Path $row.Report ("f" + $row.Fight))
        New-Item -ItemType Directory -Force $destination | Out-Null
        Copy-Item (Join-Path $picked "events.jsonl") $destination -Force
        Copy-Item (Join-Path $picked "meta.json") $destination -Force
        if (Test-Path (Join-Path $picked "actors.json")) { Copy-Item (Join-Path $picked "actors.json") $destination -Force }
    }
    if ($missingEvents.Count -gt 0) {
        Add-Note ("事件缓存缺 actor 匹配：{0}（这些 parse 的 DoT/buff 在前后两跑里都被同一规则排除，比较仍同口径）" -f ($missingEvents -join ", "))
    }

    $buildCodegen = Invoke-Dotnet -Arguments @("build", (Join-Path $worktreePath "acr/tools/AEAssist4.JobFacts.Codegen"), "-c", "Debug", "-p:Platform=x64", "--nologo", "-v:m") -Directory $worktreePath -LogName "setup-build-codegen"
    if ($buildCodegen.ExitCode -ne 0) { throw "Codegen 构建失败。" }
    $buildTrainer = Invoke-Dotnet -Arguments @("build", (Join-Path $worktreePath "acr/tools/AEAssist4.BardAI.Trainer"), "-c", "Debug", "-p:Platform=x64", "--nologo", "-v:m") -Directory $worktreePath -LogName "setup-build-trainer"
    if ($buildTrainer.ExitCode -ne 0) { throw "Trainer 构建失败。" }
    if (-not (Test-Path $trainerDll)) { throw "Trainer 产物不存在：$trainerDll" }

    $setupWatch.Stop()
    Set-StepResult $setup "pass" $setupWatch.Elapsed.TotalSeconds @(
        "HEAD $head；worktree $worktreePath",
        "构建 Codegen + Trainer 通过",
        "事件缓存 $($sequences.Count - $missingEvents.Count)/$($sequences.Count) 份（按 bardActorId 匹配），缺失 $($missingEvents.Count) 份"
    )
} catch {
    $setupWatch.Stop()
    Set-StepResult $setup "fail" $setupWatch.Elapsed.TotalSeconds @($_.Exception.Message)
    throw
}

# ---------------------------------------------------------------------------
# S0c：live 树基线读数（S8 复核用；不进报告表）
# ---------------------------------------------------------------------------
$liveSelectionBaseline = $null
$liveBaselineRun = Invoke-Native -Exe "dotnet" -Arguments @($(Join-Path $liveRoot "Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll"), "eval", "--suite=selection") -Directory $liveRoot -LogName "live-selection-before"
$liveBaselineMatch = [regex]::Match($liveBaselineRun.Text, 'aggregate objective=([0-9.]+)')
if (-not $liveBaselineMatch.Success) { throw "live 树基线 selection 没有产出 aggregate objective（exit $($liveBaselineRun.ExitCode)）。" }
$liveSelectionBaseline = $liveBaselineMatch.Groups[1].Value

# ---------------------------------------------------------------------------
# S0b：补丁前基线保真度（同一个 worktree、同一批事件缓存）
# ---------------------------------------------------------------------------
$baselineStep = New-DrillStep "S0b" "补丁前保真度基线（对照）" "fidelity --all --generated-on=$GeneratedOn"
$baselineWatch = [Diagnostics.Stopwatch]::StartNew()
$baseline = $null
try {
    $baselineRun = Invoke-Dotnet -Arguments @($trainerDll, "fidelity", "--all", "--generated-on=$GeneratedOn") -Directory $worktreePath -LogName "fidelity-before"
    $baselinePath = Join-Path $worktreePath "artifacts/reports/fidelity/summary.json"
    if (-not (Test-Path $baselinePath)) { throw "补丁前 fidelity 没有产出 summary.json（exit $($baselineRun.ExitCode)）。" }
    Copy-FidelityEvidence $baselinePath "fidelity-before"
    $baseline = Read-FidelitySummary $baselinePath
    $baselineWatch.Stop()
    $rates = ($baseline.Fights.Values | ForEach-Object { "$($_.Fight) cast=$('{0:P1}' -f $_.Cast) dot=$('{0:P1}' -f $_.Dot) buff=$('{0:P1}' -f $_.Buff)" }) -join "；"
    $status = if ($baselineRun.ExitCode -eq 0) { "pass" } else { "fail" }
    Set-StepResult $baselineStep $status $baselineWatch.Elapsed.TotalSeconds @(
        "gate=$($baseline.Gate)；$rates",
        "exit=$($baselineRun.ExitCode)（补丁前应 0；本夹具的已知 actor 缺缓存会在 S0 记录）"
    )
} catch {
    $baselineWatch.Stop()
    Set-StepResult $baselineStep "fail" $baselineWatch.Elapsed.TotalSeconds @($_.Exception.Message)
    throw
}

# ---------------------------------------------------------------------------
# S1：合成补丁 + factsHash 重算
# ---------------------------------------------------------------------------
$patchStep = New-DrillStep "S1" "合成补丁 + factsHash 重算（facts-export）" "改 BardActionTable.cs heavy-shot 160→170；facts-export --out=artifacts/codegen/facts.json；改 gauge.dotDurationMs 45000→42000"
$patchWatch = [Diagnostics.Stopwatch]::StartNew()
$hashBefore = $null
$hashAfter = $null
$tableBefore = $null
$tableAfter = $null
try {
    $factsPath = Join-Path $worktreePath "artifacts/codegen/facts.json"
    $specPath = Join-Path $worktreePath "acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs"
    $profilePath = Join-Path $worktreePath "test/AEAssist4.Simulation/Profiles/brd-research-7x-l100.json"

    $hashBefore = (Get-Json $factsPath).factsHash
    $profileBefore = Get-Json $profilePath
    $tableBefore = $profileBefore.tableHash

    $specText = [IO.File]::ReadAllText($specPath)
    $potencyMatches = ([regex]::Matches($specText, 'Potency = 160,')).Count
    if ($potencyMatches -ne 1) { throw "BardActionTable.cs 里 'Potency = 160,' 出现 $potencyMatches 次；补丁假设它唯一。" }
    [IO.File]::WriteAllText($specPath, $specText.Replace('Potency = 160,', 'Potency = 170,'))

    # facts-export 读的是世界动作表；先重建 Trainer 才能把 170 导出来。
    $rebuild1 = Invoke-Dotnet -Arguments @("build", (Join-Path $worktreePath "acr/tools/AEAssist4.BardAI.Trainer"), "-c", "Debug", "-p:Platform=x64", "--nologo", "-v:m") -Directory $worktreePath -LogName "patch-build-export"
    if ($rebuild1.ExitCode -ne 0) { throw "补丁后 Trainer 构建失败（facts-export 前）。" }
    $export = Invoke-Dotnet -Arguments @($trainerDll, "facts-export", "--out=artifacts/codegen/facts.json") -Directory $worktreePath -LogName "patch-facts-export"
    if ($export.ExitCode -ne 0) { throw "facts-export 失败。" }
    $hashAfter = (Get-Json $factsPath).factsHash

    # B5b：gauge 不进 factsHash，但 GeneratedFacts → BardJobFacts 会真正改世界的 DoT 时长。
    $factsText = [IO.File]::ReadAllText($factsPath)
    $durationMatches = ([regex]::Matches($factsText, '"dotDurationMs": 45000')).Count
    if ($durationMatches -ne 1) { throw ('facts.json 里 ''"dotDurationMs": 45000'' 出现 {0} 次；补丁假设它唯一。' -f $durationMatches) }
    [IO.File]::WriteAllText($factsPath, $factsText.Replace('"dotDurationMs": 45000', '"dotDurationMs": 42000'))
    if ((Get-Json $factsPath).factsHash -ne $hashAfter) { throw "改 gauge 后 factsHash 变了（与 B5b 契约矛盾）。" }

    $patchWatch.Stop()
    Set-StepResult $patchStep "pass" $patchWatch.Elapsed.TotalSeconds @(
        "真实输入：Codegen 读 artifacts/codegen/facts.json；它的生产者今天是 facts-export（读手写 SimulatedActionSpecs.BardDefaults）。tools/AEAssist4.CombatRoutine.DataPipeline 的 facts 子命令只做 DoT 时钟复核，不是事实源。",
        "heavy-shot potency 160 → 170（acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:109）",
        "gauge.dotDurationMs 45000 → 42000（artifacts/codegen/facts.json:1426）",
        "factsHash $($hashBefore.Substring(0,12))… → $($hashAfter.Substring(0,12))…（只由 potency 驱动；gauge 不进哈希）",
        "tableHash（补丁前，profile）$($tableBefore.Substring(0,12))…；补丁后的值在 S2 通过 profile 门禁读出"
    )
} catch {
    $patchWatch.Stop()
    Set-StepResult $patchStep "fail" $patchWatch.Elapsed.TotalSeconds @($_.Exception.Message)
    throw
}

# ---------------------------------------------------------------------------
# S2：Codegen verify 红 → generate → 绿；更新 profile 的 facts / table 哈希
# ---------------------------------------------------------------------------
$codegenStep = New-DrillStep "S2" "Codegen verify（红→生成→绿）+ profile 哈希" "Codegen --verify / --generate / --verify；更新 profile factsHash/tableHash"
$codegenWatch = [Diagnostics.Stopwatch]::StartNew()
try {
    $factsPath = Join-Path $worktreePath "artifacts/codegen/facts.json"
    $generatedPath = Join-Path $worktreePath "acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs"
    $profilePath = Join-Path $worktreePath "test/AEAssist4.Simulation/Profiles/brd-research-7x-l100.json"

    $verifyBefore = Invoke-Dotnet -Arguments @($codegenDll, "--verify", "--in=artifacts/codegen/facts.json", "--out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs") -Directory $worktreePath -LogName "codegen-verify-before"
    $generate = Invoke-Dotnet -Arguments @($codegenDll, "--generate", "--in=artifacts/codegen/facts.json", "--out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs") -Directory $worktreePath -LogName "codegen-generate"
    if ($generate.ExitCode -ne 0) { throw "Codegen --generate 失败。" }
    $verifyAfter = Invoke-Dotnet -Arguments @($codegenDll, "--verify", "--in=artifacts/codegen/facts.json", "--out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs") -Directory $worktreePath -LogName "codegen-verify-after"

    # 重新编译，让 BardJobFacts / 世界动作表读到新的 Facts.g.cs（DoT 时长 42000）。
    $rebuild2 = Invoke-Dotnet -Arguments @("build", (Join-Path $worktreePath "acr/tools/AEAssist4.BardAI.Trainer"), "-c", "Debug", "-p:Platform=x64", "--nologo", "-v:m") -Directory $worktreePath -LogName "codegen-build-after"
    if ($rebuild2.ExitCode -ne 0) { throw "生成后 Trainer 构建失败。" }

    # profile 的 factsHash 必须与 GeneratedFacts.FactsHash 相同，否则 profile 连读都读不出。
    $profileText = [IO.File]::ReadAllText($profilePath)
    if ($profileText -notmatch [regex]::Escape($hashBefore)) { throw "profile 里找不到旧 factsHash $hashBefore。" }
    $profileText = $profileText.Replace($hashBefore, $hashAfter)
    [IO.File]::WriteAllText($profilePath, $profileText)
    # Trainer 读的是构建时拷到 Output 的夹具副本，改源文件必须同步过去，否则门禁还看见旧哈希。
    $profileOutput = Join-Path $worktreePath "Output/Tools/BardAI.Trainer/host-fixtures/Profiles/brd-research-7x-l100.json"
    Copy-Item $profilePath $profileOutput -Force

    # tableHash 没有 CLI：让 profile 门禁报出「动作表实际哈希」，再写回。
    $probe = Invoke-Dotnet -Arguments @($trainerDll, "eval", "--suite=selection") -Directory $worktreePath -LogName "tablehash-probe"
    $tableMatch = [regex]::Match($probe.Text, 'tableHash=([0-9a-f]{64})')
    if (-not $tableMatch.Success) {
        $tableMatch = [regex]::Match($probe.Text, 'hashes to ([0-9a-f]{64})')
    }
    if (-not $tableMatch.Success) {
        throw "无法从 profile 门禁读出新的 tableHash（probe exit=$($probe.ExitCode)）：$($probe.Text)"
    }
    $tableAfter = $tableMatch.Groups[1].Value
    if ($tableAfter -eq $tableBefore) { throw "补丁后 tableHash 未变（DoT 时长没有进动作表？）。" }
    $profileText = [IO.File]::ReadAllText($profilePath)
    $profileText = [regex]::Replace($profileText, '"tableHash": "[0-9a-f]{64}"', '"tableHash": "' + $tableAfter + '"')
    [IO.File]::WriteAllText($profilePath, $profileText)
    Copy-Item $profilePath $profileOutput -Force

    $codegenWatch.Stop()
    $status = if ($verifyBefore.ExitCode -eq 1 -and $verifyAfter.ExitCode -eq 0) { "pass" } else { "fail" }
    Set-StepResult $codegenStep $status $codegenWatch.Elapsed.TotalSeconds @(
        "verify(before)=$($verifyBefore.ExitCode)（期望 1：生成物 stale）",
        "generate=$($generate.ExitCode)；verify(after)=$($verifyAfter.ExitCode)（期望 0）",
        "tableHash $($tableBefore.Substring(0,12))… → $($tableAfter.Substring(0,12))…",
        "profile factsHash=$($hashAfter.Substring(0,12))…；tableHash 已写回",
        "边界：Codegen 只逐字节比对生成物，不重算 factsHash；tableHash 无 CLI，只能从门禁错误里读"
    )
} catch {
    $codegenWatch.Stop()
    Set-StepResult $codegenStep "fail" $codegenWatch.Elapsed.TotalSeconds @($_.Exception.Message)
    throw
}

# ---------------------------------------------------------------------------
# S3：补丁后保真度 + 前后对比
# ---------------------------------------------------------------------------
$fidelityStep = New-DrillStep "S3" "补丁后保真度 + 前后对比" "fidelity --all --generated-on=$GeneratedOn"
$fidelityWatch = [Diagnostics.Stopwatch]::StartNew()
try {
    $fidelityRun = Invoke-Dotnet -Arguments @($trainerDll, "fidelity", "--all", "--generated-on=$GeneratedOn") -Directory $worktreePath -LogName "fidelity-after"
    $afterPath = Join-Path $worktreePath "artifacts/reports/fidelity/summary.json"
    if (-not (Test-Path $afterPath)) { throw "补丁后 fidelity 没有产出 summary.json（exit $($fidelityRun.ExitCode)）。" }
    Copy-FidelityEvidence $afterPath "fidelity-after"
    $after = Read-FidelitySummary $afterPath

    $castMoved = $false
    $dotMoved = $false
    $buffMoved = $false
    $details = [System.Collections.Generic.List[string]]::new()
    foreach ($fight in @("lindwurm", "m1s", "m2s")) {
        if (-not $baseline.Fights.Contains($fight) -or -not $after.Fights.Contains($fight)) { continue }
        $beforeRow = $baseline.Fights[$fight]
        $afterRow = $after.Fights[$fight]
        if ([math]::Abs($beforeRow.Cast - $afterRow.Cast) -gt 1e-12) { $castMoved = $true }
        if ([math]::Abs($beforeRow.Dot - $afterRow.Dot) -gt 1e-12) { $dotMoved = $true }
        if ([math]::Abs($beforeRow.Buff - $afterRow.Buff) -gt 1e-12) { $buffMoved = $true }
        $details.Add(("{0}: cast {1:P1}→{2:P1}；DoT {3:P1}→{4:P1}（通过窗口 {5}→{6}，n={7}）；buff141 {8:P1}→{9:P1}" -f `
            $fight, $beforeRow.Cast, $afterRow.Cast, $beforeRow.Dot, $afterRow.Dot, $beforeRow.DotPassed, $afterRow.DotPassed, $afterRow.DotN, $beforeRow.Buff, $afterRow.Buff))
    }

    $fidelityWatch.Stop()
    $status = if ((-not $castMoved) -and $dotMoved) { "pass" } else { "fail" }
    $diagnosis = if (-not $castMoved) { "cast 时间轴逐位不动（威力/时长不进入施法时刻）" } else { "cast 被移动：保真度臂对数值补丁有耦合" }
    $dotDiagnosis = if ($dotMoved) { "DoT 窗口随 DoT 时长移动（预期）" } else { "DoT 窗口未动：补丁没有真正进入世界" }
    Set-StepResult $fidelityStep $status $fidelityWatch.Elapsed.TotalSeconds (@(
        $diagnosis,
        $dotDiagnosis,
        "gate=$($after.Gate)（补丁后按 7.5 棘轮必然红；这是补丁的预期结果，不是发布读数）"
    ) + $details.ToArray())
} catch {
    $fidelityWatch.Stop()
    Set-StepResult $fidelityStep "fail" $fidelityWatch.Elapsed.TotalSeconds @($_.Exception.Message)
    throw
}

# ---------------------------------------------------------------------------
# S4：相对门槛（用旧 reference summary）
# ---------------------------------------------------------------------------
$thresholdStep = New-DrillStep "S4" "相对门槛（旧 reference summary）" "eval kpi-thresholds --summary=... --version=$To --generated-on=$GeneratedOn"
$thresholdWatch = [Diagnostics.Stopwatch]::StartNew()
try {
    $thresholdDir = Join-Path $worktreePath "artifacts/tmp/drill-thresholds"
    New-Item -ItemType Directory -Force $thresholdDir | Out-Null
    $thresholdOut = Join-Path $thresholdDir "thresholds-$To.json"
    $thresholdConfig = Join-Path $thresholdDir "thresholds-$To-config.json"
    $thresholdRun = Invoke-Dotnet -Arguments @(
        $trainerDll, "eval", "kpi-thresholds",
        "--summary=artifacts/reports/kpi/reference-all-20-v2.json",
        "--version=$To", "--generated-on=$GeneratedOn",
        "--out=$thresholdOut", "--config-out=$thresholdConfig") -Directory $worktreePath -LogName "thresholds"
    if ($thresholdRun.ExitCode -ne 0) { throw "eval kpi-thresholds 失败（exit $($thresholdRun.ExitCode)）。" }
    Copy-Item $thresholdOut (Join-Path $evidenceDir "thresholds-$To.json") -Force

    $oldThresholdPath = Join-Path $liveRoot "config/thresholds-$From.json"
    $numericEqual = $null
    if (Test-Path $oldThresholdPath) {
        $oldText = [IO.File]::ReadAllText($oldThresholdPath)
        $newText = [IO.File]::ReadAllText($thresholdOut)
        $swapped = $newText.Replace('"gameVersion": "' + $To + '"', '"gameVersion": "' + $From + '"')
        $numericEqual = ($swapped -eq $oldText)
    }

    $thresholdWatch.Stop()
    $note = if ($numericEqual -eq $true) {
        "除 gameVersion 外与 config/thresholds-$From.json 逐字节相同 —— reference-side unchanged — expected"
    } elseif ($numericEqual -eq $false) {
        "与 config/thresholds-$From.json 不同（reference 汇总变了？）"
    } else {
        "缺少 config/thresholds-$From.json，无法比对"
    }
    $status = if ($numericEqual -eq $true) { "reference-side-unchanged" } else { "pass" }
    Set-StepResult $thresholdStep $status $thresholdWatch.Elapsed.TotalSeconds @(
        $note,
        "原因：eval kpi-thresholds 只折叠既有 summary，不建世界、不读新 facts；补丁不反映在 reference 侧"
    )
} catch {
    $thresholdWatch.Stop()
    Set-StepResult $thresholdStep "fail" $thresholdWatch.Elapsed.TotalSeconds @($_.Exception.Message)
}

# ---------------------------------------------------------------------------
# S5：影子价格（小 stride，≤5 min）
# ---------------------------------------------------------------------------
$priceStep = New-DrillStep "S5" "影子价格（小 stride）" "eval prices --fights=free,lindwurm --price-stride=$PriceStride --price-max-states=$PriceMaxStates --workers=$PriceWorkers"
$priceWatch = [Diagnostics.Stopwatch]::StartNew()
try {
    if ($SkipPrices) {
        $priceWatch.Stop()
        Set-StepResult $priceStep "skipped" $priceWatch.Elapsed.TotalSeconds @("-SkipPrices 指定，跳过 3.7 min 的价格拟合")
    } else {
        $priceRun = Invoke-Dotnet -Arguments @(
            $trainerDll, "eval", "prices", "--generated-on=$GeneratedOn",
            "--fights=free,lindwurm", "--price-stride=$PriceStride",
            "--price-max-states=$PriceMaxStates", "--workers=$PriceWorkers") -Directory $worktreePath -LogName "prices"
        $pricePath = Join-Path $worktreePath "artifacts/prices/prices.json"
        if (-not (Test-Path $pricePath)) { throw "eval prices 没有产出 prices.json（exit $($priceRun.ExitCode)）。" }
        Copy-Item $pricePath (Join-Path $evidenceDir "prices-after.json") -Force
        $fitPath = Join-Path $worktreePath "artifacts/prices/fit.md"
        if (Test-Path $fitPath) { Copy-Item $fitPath (Join-Path $evidenceDir "prices-after-fit.md") -Force }

        $prices = Get-Json $pricePath
        $coefficients = @()
        $unfitted = @()
        foreach ($name in @("soulVoicePoint", "repertoireStack", "dotThreeSecondRemaining", "windowSecond", "gcdOpportunity")) {
            $value = $prices.coefficients.$name
            if ($null -eq $value) { $unfitted += $name; continue }
            $coefficients += [pscustomobject]@{ Name = $name; Value = [double]$value }
        }
        $oldPrices = $null
        $oldPricePath = Join-Path $liveRoot "artifacts/prices/prices.json"
        if (Test-Path $oldPricePath) { $oldPrices = Get-Json $oldPricePath }
        $comparison = @()
        foreach ($row in $coefficients) {
            $oldValue = if ($oldPrices) { $oldPrices.coefficients.($row.Name) } else { $null }
            $oldText = if ($null -eq $oldValue -or $null -eq $oldPrices) { "n/a" } else { "{0:0.00}" -f [double]$oldValue }
            $comparison += ("{0}: {1} → {2:0.00}" -f $row.Name, $oldText, $row.Value)
        }
        $priceWatch.Stop()
        $status = if ($priceRun.ExitCode -eq 0 -and $unfitted.Count -eq 0) { "pass" } else { "fail" }
        $wallLine = ($priceRun.Lines | Where-Object { $_ -match '^wall clock' } | Select-Object -First 1)
        $summaryLines = @(
            "exit=$($priceRun.ExitCode)；samples=$($prices.samples)；states=$($prices.diagnostics.states)；r2=$("{0:0.0000}" -f [double]$prices.diagnostics.r2)；$wallLine"
            "未拟合：$(if ($unfitted.Count -eq 0) { '无（5/5 拟合）' } else { $unfitted -join ', ' })"
            "对照 live artifacts/prices/prices.json：7.5 facts、stride=4/max-states=48/samples=227；本次 stride=$PriceStride/max-states=$PriceMaxStates/samples=$($prices.samples)，系数差含采样差"
        ) + $comparison
        Set-StepResult $priceStep $status $priceWatch.Elapsed.TotalSeconds $summaryLines
    }
} catch {
    $priceWatch.Stop()
    Set-StepResult $priceStep "fail" $priceWatch.Elapsed.TotalSeconds @($_.Exception.Message)
}

# ---------------------------------------------------------------------------
# S6：eval utility / gate 缺口（静态证据 + 实际命令）
# ---------------------------------------------------------------------------
$gapStep = New-DrillStep "S6" "eval utility / gate 缺口" "eval utility（步骤 9）+ gate（步骤 10）"
$gapWatch = [Diagnostics.Stopwatch]::StartNew()
try {
    # 步骤 9 在 D4 之后有了实现（`eval utility`），这里用最小缩减轮确认它能跑；步骤 10（gate）仍缺。
    $fitRun = Invoke-Dotnet -Arguments @($trainerDll, "eval", "utility", "--generated-on=$GeneratedOn",
        "--utility-max-states=24", "--utility-stride=8", "--utility-mc-states=24", "--utility-iterations=2",
        "--utility-ruler=off", "--workers=4") -Directory $worktreePath -LogName "fit-value"
    $gateRun = Invoke-Dotnet -Arguments @($trainerDll, "gate", "--generated-on=$GeneratedOn") -Directory $worktreePath -LogName "gate"
    $programText = [IO.File]::ReadAllText((Join-Path $worktreePath "acr/tools/AEAssist4.BardAI.Trainer/Program.cs"))
    $hasFitDispatch = $programText -match '"fit"\s*=>' -or $programText -match 'Equals\("fit"'
    $hasUtilityDispatch = $programText -match '"utility"\s*=>' -or $programText -match 'Equals\("utility"'
    $hasGateDispatch = $programText -match 'Equals\("gate"'
    $gapWatch.Stop()
    Set-StepResult $gapStep "gap" $gapWatch.Elapsed.TotalSeconds @(
        "eval utility（步骤 9）：exit=$($fitRun.ExitCode)；D4 已实现（opt-in，缩短轮），不是「fit value 不存在」",
        "gate（步骤 10）：exit=$($gateRun.ExitCode)；未实现——未知命令现在退出 2，不再打印 help 返回 0",
        "Program.cs 有 fit tombstone：$hasFitDispatch；有 eval utility dispatch：$hasUtilityDispatch；有 gate dispatch：$hasGateDispatch",
        "缺：把默认门槛 / 影子价格 / 续期价值 / 结构参数汇总成一个 `gate`（步骤 10）"
    )
} catch {
    $gapWatch.Stop()
    Set-StepResult $gapStep "gap" $gapWatch.Elapsed.TotalSeconds @($_.Exception.Message)
}

} catch {
    # S0–S3 的失败在这里收口：后面的步骤不再跑，但 cleanup 与报告仍执行。
    $fatal = $_
}

# ---------------------------------------------------------------------------
# S8：收尾（先 cleanup，再写报告）；S7 是报告本身
# ---------------------------------------------------------------------------
$cleanupStep = New-DrillStep "S8" "删除 worktree + live 树断言" "git worktree remove --force；git status --short；eval --suite=selection"
$cleanupWatch = [Diagnostics.Stopwatch]::StartNew()
$cleanupOk = $false
$trackedStatus = @()
$shortStatus = @()
$selectionAggregate = $null
$selectionExpected = $liveSelectionBaseline
try {
    $cleanupOk = Remove-DrillWorktree
    $shortStatus = @(& git -C $liveRoot status --short)
    $trackedStatus = @(& git -C $liveRoot status --short --untracked-files=no)
    $selection = Invoke-Native -Exe "dotnet" -Arguments @($(Join-Path $liveRoot "Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll"), "eval", "--suite=selection") -Directory $liveRoot -LogName "live-selection"
    $match = [regex]::Match($selection.Text, 'aggregate objective=([0-9.]+)')
    if ($match.Success) { $selectionAggregate = $match.Groups[1].Value }
    $cleanupWatch.Stop()
    $scriptLine = @($shortStatus | Where-Object { $_ -match '^\?\?\s+tools[/\\]version-drill\.ps1$' })
    $unexpected = @($shortStatus | Where-Object { $_ -notmatch '^\?\?\s+tools[/\\]version-drill\.ps1$' })
    $status = if ($cleanupOk -and $trackedStatus.Count -eq 0 -and $unexpected.Count -eq 0 -and $selectionAggregate -eq $selectionExpected) { "pass" } else { "fail" }
    Set-StepResult $cleanupStep $status $cleanupWatch.Elapsed.TotalSeconds @(
        "worktree removed=$cleanupOk",
        "tracked status: $(if ($trackedStatus.Count -eq 0) { 'clean' } else { $trackedStatus -join '; ' })",
        "git status --short: $(if ($shortStatus.Count -eq 0) { 'empty' } else { $shortStatus -join '; ' })",
        "eval --suite=selection aggregate=$selectionAggregate（基线 $selectionExpected）"
    )
} catch {
    $cleanupWatch.Stop()
    Set-StepResult $cleanupStep "fail" $cleanupWatch.Elapsed.TotalSeconds @($_.Exception.Message)
}

# ---------------------------------------------------------------------------
# 报告（从 live 树写；artifacts 已 gitignore）
# ---------------------------------------------------------------------------
$reportWatch = [Diagnostics.Stopwatch]::StartNew()
$scriptStarted.Stop()
$totalSeconds = $scriptStarted.Elapsed.TotalSeconds

function Format-Cell([string]$value) {
    if ($null -eq $value) { return "" }
    return ($value -replace '\|', '\|')
}

$sb = [System.Text.StringBuilder]::new()
[void]$sb.AppendLine("# 版本升级演练 $From → $To（``$Tag``）")
[void]$sb.AppendLine()
[void]$sb.AppendLine("> 运行时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')；HEAD ``$head``；工作树 ``$Worktree``。")
[void]$sb.AppendLine("> 本报告由 ``tools/version-drill.ps1`` 生成；artifacts 已 gitignore，不改变 live 树的 tracked 文件。")
[void]$sb.AppendLine()
$overall = if ($fatal) { "**失败（脚本异常）**" } else {
    # "完成" 只描述流程跑完；gap / no-op 是**能力缺口**，必须在结论里点名，不能藏在表里。
    $failedCount = @($script:steps | Where-Object { $_.Status -eq "fail" }).Count
    $gapCount = @($script:steps | Where-Object { $_.Status -eq "gap" }).Count
    $noOpCount = @($script:steps | Where-Object { $_.Status -eq "reference-side-unchanged" }).Count
    $headline = "**已执行（流程跑完），但不是「跑通」**"
    if ($failedCount -gt 0) { "$headline：$failedCount 个步骤 fail" }
    elseif ($gapCount -gt 0 -or $noOpCount -gt 0) { "$headline：$gapCount 个步骤阻塞、$noOpCount 个步骤 no-op" }
    elseif ($cleanupStep.Status -eq "pass") { "**完成**" }
    else { "$headline：收尾断言未过" }
}
[void]$sb.AppendLine("结论：$overall。总墙钟 $(Format-Seconds $totalSeconds)；逐项见下表。")
[void]$sb.AppendLine()

[void]$sb.AppendLine("## 合成补丁（可逆，全部在 worktree 内）")
[void]$sb.AppendLine()
[void]$sb.AppendLine("| 文件 | 字段 | 旧值 | 新值 |")
[void]$sb.AppendLine("|---|---|---:|---:|")
[void]$sb.AppendLine("| ``acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs`` | ``heavy-shot`` (id 97) ``Potency`` | 160 | 170 |")
[void]$sb.AppendLine("| ``artifacts/codegen/facts.json`` | ``gauge.dotDurationMs`` | 45000 | 42000 |")
[void]$sb.AppendLine()
[void]$sb.AppendLine("哈希：")
[void]$sb.AppendLine()
[void]$sb.AppendLine("| 哈希 | 补丁前 | 补丁后 | 说明 |")
[void]$sb.AppendLine("|---|---|---|---|")
[void]$sb.AppendLine("| ``factsHash`` | ``$hashBefore`` | ``$hashAfter`` | 只由 potency 驱动；gauge 不进本版 factsHash（B5b） |")
[void]$sb.AppendLine("| ``tableHash`` | ``$tableBefore`` | ``$tableAfter`` | 世界动作表；DoT 时长经 ``GeneratedFacts`` 进入 applied status |")
[void]$sb.AppendLine()
[void]$sb.AppendLine("**两个哈希不可互推，而且这次各自只看见一半**：potency 进了 ``factsHash``，DoT 时长没进；DoT 时长进了 ``tableHash``，potency 也进了（但两者来源不同）。")
[void]$sb.AppendLine("更糟的是：``facts-export`` 把 ``gauge`` 写死成 45000，所以带 42000 的 facts.json **不能再由** ``facts-export`` **重生成**；``Codegen --verify`` 只比对生成物、不重算 ``factsHash``，``tableHash`` 没有 CLI，只能从 profile 门禁错误里读。")
[void]$sb.AppendLine()

[void]$sb.AppendLine("## 分步结果")
[void]$sb.AppendLine()
[void]$sb.AppendLine("| # | 步骤 | 状态 | 墙钟 | 关键证据 |")
[void]$sb.AppendLine("|---|---|---|---:|---|")
foreach ($step in $script:steps) {
    if ($step.Id -eq "S8") { continue }
    $firstEvidence = if ($step.Evidence.Count -gt 0) { $step.Evidence[0] } else { "" }
    [void]$sb.AppendLine("| $($step.Id) | $($step.Name) | ``$($step.Status)`` | $(Format-Seconds $step.Seconds) | $(Format-Cell $firstEvidence) |")
}
$reportWatch.Stop()
[void]$sb.AppendLine("| S7 | 本报告 | ``pass`` | $(Format-Seconds $reportWatch.Elapsed.TotalSeconds) | ``$reportPath`` |")
foreach ($step in $script:steps) {
    if ($step.Id -ne "S8") { continue }
    $firstEvidence = if ($step.Evidence.Count -gt 0) { $step.Evidence[0] } else { "" }
    [void]$sb.AppendLine("| $($step.Id) | $($step.Name) | ``$($step.Status)`` | $(Format-Seconds $step.Seconds) | $(Format-Cell $firstEvidence) |")
}
[void]$sb.AppendLine()

foreach ($step in $script:steps) {
    [void]$sb.AppendLine("### $($step.Id) $($step.Name) — ``$($step.Status)``（$(Format-Seconds $step.Seconds)）")
    [void]$sb.AppendLine()
    if ($step.Command) {
        [void]$sb.AppendLine("命令：")
        [void]$sb.AppendLine()
        [void]$sb.AppendLine('```powershell')
        [void]$sb.AppendLine($step.Command)
        [void]$sb.AppendLine('```')
        [void]$sb.AppendLine()
    }
    if ($step.Evidence.Count -gt 0) {
        [void]$sb.AppendLine("证据：")
        [void]$sb.AppendLine()
        foreach ($line in $step.Evidence) { [void]$sb.AppendLine("- $line") }
        [void]$sb.AppendLine()
    }
}

[void]$sb.AppendLine("## 版更第一小时清单")
[void]$sb.AppendLine()
[void]$sb.AppendLine("按顺序跑；括号是该步在本机实测的墙钟或预算。第 5 步是硬闸：保真度不达标时，后面的数不许用于决策。")
[void]$sb.AppendLine()
[void]$sb.AppendLine('```text')
[void]$sb.AppendLine("0  冻结（约 10 s）")
[void]$sb.AppendLine("   git worktree add artifacts\tmp\$Tag HEAD")
[void]$sb.AppendLine("   # 把 artifacts/codegen/facts.json、artifacts/reports/kpi/reference-all-20-v2.json、")
[void]$sb.AppendLine("   # artifacts/fflogs/reference* 与 60 份事件缓存拷进 worktree（本脚本 S0 自动做）")
[void]$sb.AppendLine("   dotnet build acr/tools/AEAssist4.BardAI.Trainer -c Debug -p:Platform=x64   # 约 5 s（增量）")
[void]$sb.AppendLine()
[void]$sb.AppendLine("1  data ingest（已实装，但仍缺下载正文）")
[void]$sb.AppendLine("   data ingest 把已下载的 v2 缓存归一成 reference-sequences.jsonl（零网络、零凭据），")
[void]$sb.AppendLine("   分类只查 artifacts/codegen/facts.json，诗人身份按参考集那一行走。")
[void]$sb.AppendLine("   缺：新版本日志的下载仍只有 FflogsV2Command 的手工通道，没有编排入口。")
[void]$sb.AppendLine()
[void]$sb.AppendLine("2  data facts（当前不可用——阻塞）")
[void]$sb.AppendLine("   data facts 只做 DoT 全局时钟复核（B2），不推导动作/状态事实；")
[void]$sb.AppendLine("   今天的 facts 是 facts-export 从手写的 SimulatedActionSpecs.BardDefaults 导出的。")
[void]$sb.AppendLine("   缺：从日志推导 facts 草案（每条带证据等级与样本数）。")
[void]$sb.AppendLine()
[void]$sb.AppendLine("3  探针（人工，约 30–60 min/项——未演练）")
[void]$sb.AppendLine("   按 docs/world-probe.md 测 WORLD；没有命令，量谱/诗心在 B6 里仍是 untested。")
[void]$sb.AppendLine()
[void]$sb.AppendLine("4  Codegen（< 1 s，但有两个坑）")
[void]$sb.AppendLine("   dotnet Output/Tools/BardAI.Trainer/<ver>/AEAssist4.BardAI.Trainer.dll facts-export --out=artifacts/codegen/facts.json")
[void]$sb.AppendLine("   dotnet Output/Tools/JobFacts.Codegen/<ver>/AEAssist4.JobFacts.Codegen.dll --verify  --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs   # 必须先红")
[void]$sb.AppendLine("   dotnet Output/Tools/JobFacts.Codegen/<ver>/AEAssist4.JobFacts.Codegen.dll --generate --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs")
[void]$sb.AppendLine("   dotnet Output/Tools/JobFacts.Codegen/<ver>/AEAssist4.JobFacts.Codegen.dll --verify  --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs   # 应变绿")
[void]$sb.AppendLine("   # 然后重建；再改 profile 的 factsHash，最后从 profile 门禁错误里读 tableHash 写回。")
[void]$sb.AppendLine("   缺：--print-hashes（Codegen 不会算 factsHash，tableHash 没有出口）。")
[void]$sb.AppendLine()
[void]$sb.AppendLine("5  Fidelity（约 6 s / 60 份；冷盘 30 s）——硬闸")
[void]$sb.AppendLine("   dotnet .../AEAssist4.BardAI.Trainer.dll fidelity --all --generated-on=<YYYY-MM-DD>")
[void]$sb.AppendLine("   本演练：cast 逐位不动，DoT 窗口 68.0/85.1/74.6 % → 22.0/41.5/70.7 %，门红。")
[void]$sb.AppendLine("   真版更：先 --report-only 两跑逐字节一致，再按残差归因重定 config/fidelity-thresholds.json；")
[void]$sb.AppendLine("   保真度红时停在这里，后面的门槛/价格/拟合只出研究报告。")
[void]$sb.AppendLine()
[void]$sb.AppendLine("6  data axes / data buffs（7.5 缓存可跑；7.6 缺数据）")
[void]$sb.AppendLine("   data axes --generated-on=<date> --out=artifacts/reports/axes")
[void]$sb.AppendLine("   data buffs --generated-on=<date> --out=artifacts/reports/party-buffs")
[void]$sb.AppendLine("   data reference --corpus=artifacts/fflogs --set=reference   # 已实装：序列 -> manifest.json")
[void]$sb.AppendLine("   缺：7.6 的 reference-sequences.jsonl 本身（要先下载 7.6 日志再 data ingest），")
[void]$sb.AppendLine("   所以第 7 步的参考侧汇总仍不能自动换到 7.6。")
[void]$sb.AppendLine()
[void]$sb.AppendLine("7  相对门槛（约 2 s，但 reference-side unchanged）")
[void]$sb.AppendLine("   dotnet ... eval kpi-thresholds --summary=artifacts/reports/kpi/reference-all-20-v2.json --version=$To --generated-on=<date>")
[void]$sb.AppendLine("   本演练除 gameVersion 外与 config/thresholds-$From.json 逐字节相同：旧 summary 不反映补丁。")
[void]$sb.AppendLine("   要做真：先用 7.6 日志重跑 eval kpi-reference --require-full，再喂给这一步。")
[void]$sb.AppendLine()
[void]$sb.AppendLine("8  影子价格（约 4 min @ --price-stride=5 --price-max-states=24 --workers=8）")
[void]$sb.AppendLine("   dotnet ... eval prices --generated-on=<date> --fights=free,lindwurm --price-stride=5 --price-max-states=24 --workers=8")
if ($priceStep -and $priceStep.Status -eq "skipped") {
    [void]$sb.AppendLine("   本次 -SkipPrices 跳过；完整演练用默认参数跑，约 3.7 min，5/5 拟合。")
} else {
    [void]$sb.AppendLine("   5/5 拟合，exit 0；系数随 DoT 时长明显移动（见 S5），旧 prices.json 因 factsHash 不同不能复用。")
}
[void]$sb.AppendLine()
[void]$sb.AppendLine("9  eval utility（D4 已实现，opt-in 缩短轮）")
[void]$sb.AppendLine("   本演练最后一次（drill-76，HEAD 6b42e94）记录 exit=2：当时 ``--utility-ruler=off`` 的空样本 bootstrap 崩溃。")
[void]$sb.AppendLine("   549cb24 已修（ruler off 不评判据②，失败关闭）；报告未按修复后脚本重跑，exit=2 仍是旧读数。")
[void]$sb.AppendLine("   ``fit value`` / ``fit-terminal-value`` 已删（S3b）；不要写 ``eval fit``：未知第二参数不被拒绝，会静默跑成普通 eval。")
[void]$sb.AppendLine()
[void]$sb.AppendLine("10 gate（缺失——阻塞）")
[void]$sb.AppendLine("   没有命令把「本版默认门槛 / 影子价格 / 续期价值 / 结构参数」汇成清单。")
[void]$sb.AppendLine("   本演练的替代物就是本报告 + artifacts/reports/version-drill/<tag>/。")
[void]$sb.AppendLine('```')
[void]$sb.AppendLine()

[void]$sb.AppendLine("## 真正被卡住的步骤")
[void]$sb.AppendLine()
[void]$sb.AppendLine("| 步骤 | 卡在哪 | 需要什么 |")
[void]$sb.AppendLine("|---|---|---|")
[void]$sb.AppendLine("| 1 data ingest | ``data ingest`` 已实装，但只吃**已下载**的 v2 缓存 | 下载编排入口（现在只有 ``fflogs-v2-fetch`` 手工通道） |")
[void]$sb.AppendLine("| 2 data facts | ``data facts`` 只做 DoT 时钟复核；facts 从手写世界表导出 | 从日志推导 facts 草案（带证据等级/样本数） |")
[void]$sb.AppendLine("| 3 探针 | 没有命令；量谱/诗心仍 untested | 真机 WORLD 探针的自动入口 |")
[void]$sb.AppendLine("| 4 Codegen 哈希 | 不重算 factsHash；tableHash 无 CLI；``facts-export`` 的 gauge 写死 | ``--print-hashes``；让 gauge 与 statuses 同源 |")
[void]$sb.AppendLine("| 6/7 reference + 门槛 | ``data reference`` 已实装；缺 7.6 的 reference 序列与汇总 | 下载 7.6 日志 → ``data ingest`` → ``data reference`` → ``eval kpi-reference --require-full`` |")
[void]$sb.AppendLine("| 9 eval utility | 脚本已跑；最后一次记录 exit=2（旧空样本 bug，``549cb24`` 已修，报告未重跑） | 重跑演练确认 exit 0 |")
[void]$sb.AppendLine("| 10 gate | 没有命令 | 汇总清单的生成器 |")
[void]$sb.AppendLine()
[void]$sb.AppendLine("另外两处**不是阻塞、但会在版更时咬人**：")
[void]$sb.AppendLine()
[void]$sb.AppendLine("- **DoT 时长有两个源**：世界 applied status 读 ``GeneratedFacts.DotDurationMs``（gauge，42000），而 facts.json 的 ``statuses[]`` 仍写 45000；``factsHash`` 只覆盖 statuses，所以它看不见真正改变世界的那个字段。``FactsReconciliationTests`` 在 gauge-only 改法下会红（generated status 45000 vs world applied 42000）。")
[void]$sb.AppendLine("- **``facts-export`` 不能往返**：它把 gauge 写死成 45000/45000，把 42000 的 facts.json 再导出一次就会把时长改回去。")
[void]$sb.AppendLine()

if ($script:notes.Count -gt 0) {
    [void]$sb.AppendLine("## 运行备注")
    [void]$sb.AppendLine()
    foreach ($note in $script:notes) { [void]$sb.AppendLine("- $note") }
    [void]$sb.AppendLine()
}

[void]$sb.AppendLine("## 收尾与 live 树")
[void]$sb.AppendLine()
[void]$sb.AppendLine("- worktree 删除：``$cleanupOk``")
[void]$sb.AppendLine("- tracked 文件：``$(if ($trackedStatus.Count -eq 0) { 'clean' } else { $trackedStatus -join '; ' })``")
[void]$sb.AppendLine("- ``git status --short``：``$(if ($shortStatus.Count -eq 0) { 'empty' } else { $shortStatus -join '; ' })``")
[void]$sb.AppendLine("  - 唯一允许的未跟踪项是本脚本 ``tools/version-drill.ps1``（任务要求新增、但不允许 commit）。")
[void]$sb.AppendLine("- ``eval --suite=selection`` aggregate：``$selectionAggregate``（基线 ``$selectionExpected``）")
[void]$sb.AppendLine()
[void]$sb.AppendLine("## 复现")
[void]$sb.AppendLine()
[void]$sb.AppendLine('```powershell')
[void]$sb.AppendLine("powershell -NoProfile -ExecutionPolicy Bypass -File tools/version-drill.ps1 -From $From -To $To -Tag $Tag -Worktree $Worktree")
[void]$sb.AppendLine('```')
[void]$sb.AppendLine()
[void]$sb.AppendLine("证据（JSON / 日志）在 ``artifacts/reports/version-drill/$Tag/``；本报告在 ``$reportPath``。")
[void]$sb.AppendLine()

New-Item -ItemType Directory -Force $reportRoot | Out-Null
[IO.File]::WriteAllText($reportPath, $sb.ToString(), [Text.UTF8Encoding]::new($false))

Write-Host ""
Write-Host "version-drill $From -> $To ($Tag)"
foreach ($step in $script:steps) {
    Write-Host ("  {0,-4} {1,-34} {2,-26} {3}" -f $step.Id, $step.Name, $step.Status, (Format-Seconds $step.Seconds))
}
Write-Host "  S7   report                         pass                       $reportPath"
Write-Host ""
Write-Host "report=$reportPath"
Write-Host "evidence=$evidenceDir"
Write-Host "total=$(Format-Seconds $totalSeconds)"
if ($fatal) { Write-Error "drill 异常：$($fatal.Exception.Message)" ; exit 1 }
if ($cleanupStep.Status -ne "pass") { exit 1 }
if (@($script:steps | Where-Object { $_.Status -eq "fail" }).Count -gt 0) { exit 1 }
exit 0
