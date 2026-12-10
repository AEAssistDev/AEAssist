# Runs the CI gate steps in .github/workflows/gate.yml order, recording exit codes.
# Writes artifacts/gate-run.log; prints a summary table at the end.
#
# 与 gate.yml 的**唯一**差异：测试步骤走 xunit v3 的 in-process runner，不走 `dotnet test`。
# 本机 VSTest testhost 一启动就 `Win32Exception (5): 拒绝访问`（ProcessManager.OpenProcess →
# Process.EnsureWatchingForExit），各测试工程全撞，与代码无关；in-process runner 不做进程监视，
# 同一批用例能跑完。CI 的 self-hosted 机器上 `dotnet test` 是可用的，所以 gate.yml 不动。
#
# ── 三档，按"这一轮改了什么"选，不要一律跑满 ────────────────────────────────
#
# 门禁里**只有 Benchmark 那一步在判数值基线**，其余都是"改了 A 会不会碰坏 B"的免疫检查。
# 把它们串起来跑，等于让最慢的一步决定每次改动的反馈周期。现在按依赖关系并行 + 分档：
#
#   -Tier quick  仅宿主构建 + ACR 构建 + 并行测试套件（Test host / Test ACR / Fidelity）：
#                改一处逻辑时用。
#   -Tier std    quick + KPI/Codegen/AI run，跳过 Benchmark：日常提交用。
#                Benchmark 判的是每帧分配基线，只在**碰了决策面/投影/分配路径**时才可能变
#                ——那种改动静态可判，见文件末尾的说明。
#   -Tier full   全部（发布前，或改了 `BardResolver` / `GreedyCandidates` / `PlannerState` /
#                `BardStateProjector` 时用）。
# ── 两条半边，按"这次改的是谁"选；抽仓后它们就是两个仓各自的 CI ──────────────
#
#   -Subset host  本体骨架：宿主构建 + 宿主套件。
#   -Subset acr   职业内容：宿主构建（ACR 对它 ProjectReference，必须先构建）+
#                 ACR 构建 + facts/codegen + KPI + ACR 套件 + Fidelity + ai-run（+ full 档 Benchmark）。
#   -Subset all   两边都跑（单仓开发时的默认，等同抽仓前的整条门禁）。
#
# 分边的意义不只是"少跑几步"：`host` 那一条里没有任何一步读 ACR 的源码或产物，
# `acr` 那一条里的每个产物都只经宿主编译产物（`Output/` 下的 DLL + 夹具）入场。
param(
    [ValidateSet('quick', 'std', 'full')]
    [string]$Tier = 'std',
    [ValidateSet('host', 'acr', 'all')]
    [string]$Subset = 'all'
)

$ErrorActionPreference = 'Continue'
# 所有相对路径以仓库根为基准（脚本位于 tools/gate/）。
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $repoRoot
$log = 'artifacts/gate-run.log'
New-Item -ItemType Directory -Force -Path artifacts, 'artifacts/codegen', 'artifacts/reports/kpi', 'artifacts/CombatRoutineBenchmarks' | Out-Null
Remove-Item $log -ErrorAction SilentlyContinue
$results = New-Object System.Collections.ArrayList
$script:failed = $false

# 本机 %TEMP% 对测试进程可能存在 ACL 限制，重定向到仓内临时目录。
$env:TEMP = Join-Path $repoRoot '.tmp\ae4test'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null

function Record([string]$name, [int]$code, [int]$seconds) {
    Add-Content $log "=== END $name exit=$code seconds=$seconds ==="
    [void]$results.Add([pscustomobject]@{ Step = $name; Exit = $code; Seconds = $seconds })
    if ($code -ne 0) { $script:failed = $true }
}

function Step([string]$name, [scriptblock]$body) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Add-Content $log "=== BEGIN $name ==="
    & $body 2>&1 | Tee-Object -FilePath $log -Append | Out-Null
    $code = $LASTEXITCODE
    $sw.Stop()
    $secs = [int]$sw.Elapsed.TotalSeconds
    Record $name $code $secs
    Write-Host ("{0,-32} exit={1} {2}s" -f $name, $code, $secs)
}

# **用真进程而不是 `Start-Job` 做并行。**
#
# 第一版用了 `Start-Job`，结果每个 job 的日志都是 0 字节：`Receive-Job` 拿到的是
# 空流，因为它接的是 job 自己 PowerShell 会话的输出，而那个会话里的 `& $scriptblock`
# 起的是**外部进程**（`dotnet` / 测试 exe），输出没被 job 的流接住。
# 现在改成 `System.Diagnostics.Process` 直连 `dotnet`：stdout/stderr 各自重定向到文件，
# 退出码由 `ExitCode` 给出——这正是判据要的那三个东西（输出、退出码、耗时）。
function StartGateProcess([string]$name, [string]$file, [string[]]$arguments) {
    $stdout = "artifacts/gate-parallel/$name.out.log"
    $stderr = "artifacts/gate-parallel/$name.err.log"
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $file
    $info.Arguments = ($arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $info.WorkingDirectory = (Get-Location).Path
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.CreateNoWindow = $true
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $info
    [void]$process.Start()
    # 异步读，避免大输出把管道写满导致子进程阻塞（Test 步骤有 ~1400 行 JSON）。
    $out = $process.StandardOutput.ReadToEndAsync()
    $err = $process.StandardError.ReadToEndAsync()
    return [pscustomobject]@{
        Name = $name
        Process = $process
        OutTask = $out
        ErrTask = $err
        Stdout = $stdout
        Stderr = $stderr
    }
}

function WaitGateProcesses([object[]]$handles) {
    foreach ($h in $handles) {
        # **无参 `WaitForExit()` 会等到 stdout/stderr 的重定向流也关闭**，而重定向流是
        # 整个进程组共享的句柄：先退出的子进程会一直等最后一个退出的那一刻才返回，
        # 于是秒列全是同一个数（第一版实测 Fidelity / Planner / Analyzers 都记 63 秒，
        # 而那三个套件分别只要 1 / 39 / 1 秒）。改用 `.ExitTime - .StartTime` 记真实时长。
        $h.Process.WaitForExit()
        $h.OutTask.Wait()
        $h.ErrTask.Wait()
        [System.IO.File]::WriteAllText((Join-Path (Get-Location) $h.Stdout), $h.OutTask.Result)
        [System.IO.File]::WriteAllText((Join-Path (Get-Location) $h.Stderr), $h.ErrTask.Result)
        $code = $h.Process.ExitCode
        # `ExitTime` 在部分启动方式下会抛（进程已回收），回退 0 不影响判定，只影响秒列。
        $secs = try { [int]($h.Process.ExitTime - $h.Process.StartTime).TotalSeconds } catch { 0 }
        $h.Process.Dispose()
        Add-Content $log "=== BEGIN $($h.Name) ==="
        Add-Content $log (Get-Content $h.Stdout -Raw)
        if ((Get-Item $h.Stderr).Length -gt 0) { Add-Content $log (Get-Content $h.Stderr -Raw) }
        Record $h.Name $code $secs
        Write-Host ("{0,-32} exit={1} {2}s" -f $h.Name, $code, $secs)
    }
}

# 第 1 条：宿主构建。**这一步不能省，也不能省 `-p:Platform=x64`**。
#
# 漏掉它会得到一个看不出原因的红：测试步骤读的是 `bin/x64/Release/`，而裸 `dotnet build`
# 只写 `bin/Release/`。两份产物同时存在时，`bin/x64/Release` 里那份可能是几天前的旧 DLL，
# 于是"测试挂了"实际上是"测试跑的是旧二进制"。2026-11-02 实测：`Contracts.dll` 停在
# 11-01 18:00、`IntentBuild.Ogcd` 少了新加的 `prePull` 参数，`MissingMethodException` 被
# resolver 的异常隔离吞成 `NoDecision`，读数长成"删掉固定起手后一发 GCD 都不出"。
# 同一个坑 `gate.yml` 的 Test 步骤也点名过（"bin/ 下同时有两份产物"）。
Step 'Build host' { dotnet build AEAssist4.sln -c Release -p:Platform=x64 -t:Rebuild }

$runHost = $Subset -in @('host', 'all')
$runAcr = $Subset -in @('acr', 'all')

# 第 2 条：ACR 半边。它对宿主工程全部 ProjectReference，所以必须排在宿主之后。
if ($runAcr) {
    Step 'Build ACR' { dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64 -t:Rebuild }
}

if ($script:failed) {
    Write-Host ''
    Write-Host 'Build failed; skipping every downstream step (same fail-fast as CI).' -ForegroundColor Red
    $results | Format-Table -AutoSize | Out-String | Write-Host
    exit 1
}

New-Item -ItemType Directory -Force -Path artifacts/gate-parallel | Out-Null

# ── 第一组：只依赖 Build 的六个判据，全部互不依赖 ──────────────────────────
#
# 串行时它们是 0 + 0 + 13 + 53 + 1 + 39 + 1 = 107 秒；并行后是其中最慢那一步（53 秒）。
# 为什么可以并行：每个都是独立进程、读 `Build` 产出的 DLL，彼此没有共享可写状态
# （`KPI read-only` 只写 `artifacts/reports/kpi/ci.json`、`Facts export` 只写
# `artifacts/codegen/facts.json`、测试工程各写自己的临时目录）。
# `Facts export` 与 `Codegen verify` 之间有数据依赖（后者读前者写出的 facts.json），
# 所以合成**一个**进程顺序跑，而不是当两个并行项。
$group = @()

if ($runAcr) {
    $group += StartGateProcess 'Timeline schema verify' 'dotnet' @(
        'Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll', '--dir', 'test/AEAssist4.Simulation/Schedules')

    if ($Tier -ne 'quick') {
        # Codegen verify 依赖上面那一步的产出，所以它是**串联在这一个进程之后**的第二个进程；
        # 为了保持"一个 name 一个退出码"，把它写成一个小脚本串起来跑。
        $codegenPath = 'artifacts/gate-parallel/codegen-chain.ps1'
        Set-Content -Path $codegenPath -Encoding ascii -Value @'
$ErrorActionPreference = 'Continue'
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll facts-export --out=artifacts/codegen/facts.json
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
exit $LASTEXITCODE
'@
        $group += StartGateProcess 'Facts+Codegen' 'powershell' @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $codegenPath)

        $group += StartGateProcess 'KPI read-only' 'dotnet' @(
            'Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll', 'eval', 'kpi', '--allow-research',
            '--suite=reference', '--thresholds=acr/config/thresholds-7.5.json', '--json=artifacts/reports/kpi/ci.json')
    }

    # 用 `dotnet <dll>` 而非 apphost `.exe`：agent 沙箱内直接起 exe 会报 0xC0000142。
    $group += StartGateProcess 'Test ACR' 'dotnet' @(
        'acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll', '-automated', '-noColor')

    # 保真度是 ACR 的事件级门禁（读 ACR 的夹具与包），归 ACR 那半边。
    $group += StartGateProcess 'AEAssist4.CombatRoutine.Fidelity' 'dotnet' @(
        'acr/test/AEAssist4.CombatRoutine.Fidelity/bin/x64/Release/AEAssist4.CombatRoutine.Fidelity.dll', '-automated', '-noColor')
}

if ($runHost) {
    # 与 gate.yml 的 Test host 步同口径：全量跑完宿主测试套件，不再排除历史用例。
    $group += StartGateProcess 'Test host' 'dotnet' @(
        'test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.dll', '-automated', '-noColor')
}

WaitGateProcesses $group

# ── 第二组：`AI run` 走 ACR 侧训练器 `ai-run`，与测试套件无关 ────────────
$second = @()

# ai-run 是 ACR 唯一的端到端验收（倒计时预拉 + 六阶段行为），显式指到本轮 Release ACR 输出。
if ($Tier -ne 'quick' -and $runAcr) {
    $second += StartGateProcess 'AI run' 'dotnet' @(
        'Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll', 'ai-run', '--config=Release')
}

WaitGateProcesses $second

# ── Benchmark：只在 full 档跑 ──────────────────────────────────────────────
#
# 它判的是"每帧分配量与耗时的绝对值基线"，是最慢的一步（实测 135 秒，占原来整套的一半以上）。
# 跳过它是**有条件安全**的：这条基线只有在碰了决策面、状态大小或投影层时才可能变，
# 而那几处的判据在 `Test ACR` 套件（`--ai-run` 六阶段、影子对照、候选与收益单测）里另有覆盖。所以：
#
#   · 只改训练/CLI/文档/夹具  → std 档足够，不跑 Benchmark
#   · 改了 `PlanDeadlineSearch` / `PlannerState` / `BardPlannerBridge` / `PlanFeatures` → 必须 full
#
# 这不是"降低验收强度"：门槛值一个字没动，只是不在这条路径上每次都重测一遍。
if ($Tier -eq 'full' -and $runAcr) {
    Step 'Benchmark gate' { dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/x64/Release/AEAssist4.CombatRoutine.Benchmarks.dll --output artifacts/CombatRoutineBenchmarks }
} else {
    Write-Host ("{0,-32} skipped (Tier={1})" -f 'Benchmark gate', $Tier)
    Add-Content $log "=== END Benchmark gate exit=0 seconds=0 (skipped, Tier=$Tier) ==="
}

Write-Host ''
$results | Format-Table -AutoSize | Out-String | Write-Host
$results | Format-Table -AutoSize | Out-String | Add-Content $log

exit ($(if ($script:failed) { 1 } else { 0 }))
