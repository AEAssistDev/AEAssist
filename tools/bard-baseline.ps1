# BardAI 行为基线：把"默认路径的决策轨迹 + 关键读数"冻结成可 diff 的文件。
#
# 用法：
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/bard-baseline.ps1 -Tag a0
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/bard-baseline.ps1 -Diff -Against a0
#
# 采集内容（默认）：
#   18 份 trace：6 个轴（free / burst-locked / dot-locked / banned / lindwurm / mix1）× 3 个起手
#   1 份 eval --suite=selection
#   1 份 --ai-run（若 Simulator 已构建）
#   可选：death-recovery / ogcd-loss（-WithDeathRecovery / -WithOgcdLoss）
#
# 轴的定义：
#   burst-locked = free + --lock-burst；dot-locked = free + --lock-dot；
#   banned = free + --ban=empyreal-arrow,barrage
#
# 归一化：绝对路径、weights 路径、行尾空白会被替换，避免环境差异造成假 diff。
# case 清单落在 <基线目录>/manifest.json（缩进 JSON），diff 按 manifest 重放，不靠文件名猜参数。

[CmdletBinding()]
param(
    [string]$Tag = "a0",
    [switch]$Diff,
    [string]$Against = "a0",
    [switch]$WithDeathRecovery,
    [switch]$WithOgcdLoss,
    [switch]$WithAiRun,
    [switch]$KeepGoing
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path (Join-Path $root "AEAssist4.sln"))) {
    throw "找不到仓库根（$root）。脚本应位于 tools/ 下。"
}

$trainer = Join-Path $root "Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll"
$simulator = Join-Path $root "Output/Debug/Simulator/AEAssist4.Simulator.dll"
$weights = Join-Path $root "src/AEAssist.ACR.BardAI/Ai/weights.json"
$baselineRoot = Join-Path $root "artifacts/baselines"
$dir = Join-Path $baselineRoot $Tag

if (-not (Test-Path $trainer)) {
    throw "训练器未构建：$trainer。先 dotnet build tools/AEAssist4.BardAI.Trainer。"
}

function Normalize-Output([string]$text) {
    $value = $text -replace "`r`n", "`n"
    $value = $value.Replace($root, "<ROOT>")
    $value = $value.Replace($root.Replace('\', '/'), "<ROOT>")
    $value = $value.Replace($weights, "<WEIGHTS>")
    $value = $value.Replace("src\AEAssist.ACR.BardAI\Ai\weights.json", "<WEIGHTS>")
    $value = $value.Replace("src/AEAssist.ACR.BardAI/Ai/weights.json", "<WEIGHTS>")
    $lines = $value -split "`n" | ForEach-Object { $_.TrimEnd() }
    $value = $lines -join "`n"
    # 意图标签是诊断：A8 删除意图层后它的取值会变；X2 更进一步，把这一列整个删掉了。
    # 基线只比动作面，所以把三种形状都归一成"没有意图列"：
    #   旧格式（带 Filler/Maintain/Burst/Defend 标签）/ 本脚本早先归一出的 `-` 占位 / 新格式（无这一列）。
    $value = $value -replace '(?m)^(\s*\d+ms) (?:Filler|Maintain|Burst|Defend) (?=gcd\()', '$1 '
    $value = $value -replace '(?m)^(\s*\d+ms) - (?=gcd\()', '$1 '
    $value = $value -replace ' intents=\[[^\]]*\]', ''
    # switches/phase 是从意图/plan 派生的诊断计数：X2 起连字段一起删除，旧基线里的这两个字段
    # （旧归一化写成 `switches=- phase=-ms`）也一并归一掉。
    $value = $value -replace ' switches=(?:\d+|-)', ''
    $value = $value -replace ' phase=(?:\d+ms|-ms)', ''
    # eval 的头行会写 weights=<path> 或 weights=(prior)：没有权重文件时两者等价，统一掉。
    $value = $value -replace 'weights=\(prior\)', 'weights=<WEIGHTS>'
    $value = $value -replace 'weights=<ROOT>[\\/]<WEIGHTS>', 'weights=<WEIGHTS>'
    return $value.TrimEnd() + "`n"
}

function Resolve-Args([string[]]$template) {
    $resolved = @()
    foreach ($item in $template) {
        if ($item -eq "--weights=<WEIGHTS>") {
            # 权重文件已删除：这个参数默认不传；有文件才传。
            if (Test-Path $weights) { $resolved += "--weights=$weights" }
            continue
        }
        $resolved += $item.Replace("<ROOT>", $root)
    }
    return $resolved
}

function Invoke-Case($case, [string]$targetDir) {
    $name = $case.name
    Write-Host ("  {0,-34}" -f $name) -NoNewline

    if ($case.kind -eq "external") {
        $exe = $case.exe.Replace("<ROOT>", $root)
        $argv = Resolve-Args $case.args
        Push-Location $root
        try {
            if ($exe -like "*.dll") {
                $raw = & dotnet $exe @argv 2>&1 | Out-String
            }
            else {
                $raw = & $exe @argv 2>&1 | Out-String
            }
            $code = $LASTEXITCODE
        }
        finally { Pop-Location }
    }
    else {
        $argv = @($trainer) + (Resolve-Args $case.args)
        $raw = & dotnet @argv 2>&1 | Out-String
        $code = $LASTEXITCODE
    }

    $text = Normalize-Output $raw
    [System.IO.File]::WriteAllText((Join-Path $targetDir "$name.txt"), $text, [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText((Join-Path $targetDir "$name.exit"), "$code`n", [System.Text.UTF8Encoding]::new($false))
    Write-Host ("exit={0} lines={1}" -f $code, ($text -split "`n").Count)

    if ($code -ne 0 -and -not $KeepGoing) {
        throw "采集失败：$name（exit=$code）。加 -KeepGoing 可继续采集其余项。"
    }
    return $code
}

function New-Cases {
    $axes = @(
        @{ Name = "free"; Schedule = "free"; Flags = @() },
        @{ Name = "burst-locked"; Schedule = "free"; Flags = @("--lock-burst") },
        @{ Name = "dot-locked"; Schedule = "free"; Flags = @("--lock-dot") },
        @{ Name = "banned"; Schedule = "free"; Flags = @("--ban=empyreal-arrow,barrage") },
        @{ Name = "lindwurm"; Schedule = "lindwurm"; Flags = @() },
        @{ Name = "mix1"; Schedule = "mix1"; Flags = @() }
    )
    $openers = @("none", "prepull", "3g100")
    $cases = @()
    foreach ($axis in $axes) {
        foreach ($opener in $openers) {
            $cases += @{
                name = "trace-$($axis.Name)-$opener"
                kind = "trainer"
                args = @("trace", "--schedule=$($axis.Schedule)", "--opener=$opener", "--weights=<WEIGHTS>", "--allow-research") + $axis.Flags
            }
        }
    }
    $cases += @{ name = "eval-selection"; kind = "trainer"; args = @("eval", "--suite=selection", "--weights=<WEIGHTS>", "--allow-research") }
    if ($WithAiRun) {
        # 注意：本机（无窗口 / 无 OpenGL 上下文）跑 --ai-run 会卡在 `WORLD tick t=0`。
        # 它默认不采集；桌面环境或有显示的环境再单独加 -WithAiRun。
        $cases += @{ name = "ai-run"; kind = "external"; exe = "<ROOT>/Output/Debug/Simulator/AEAssist4.Simulator.dll"; args = @("--ai-run") }
    }
    if ($WithDeathRecovery) {
        $cases += @{
            name = "death-recovery"; kind = "trainer"
            args = @("death-recovery", "--weights=<WEIGHTS>", "--allow-research", "--out=<ROOT>/artifacts/reports/death-recovery-$Tag")
        }
    }
    if ($WithOgcdLoss) {
        $cases += @{
            name = "ogcd-loss"; kind = "trainer"
            args = @("ogcd-loss", "--weights=<WEIGHTS>", "--allow-research", "--out=<ROOT>/artifacts/reports/ogcd-loss-$Tag")
        }
    }
    return $cases
}

# ai-run 的启动方式与其它项不同：exe 是 dll，需要 `dotnet <dll>`；Invoke-Case 里已分支。

if (-not $Diff) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Write-Host "采集基线 '$Tag' → $dir"

    $cases = New-Cases
    $dirty = @(& git -C $root status --porcelain).Count -gt 0
    $manifest = @{
        tag = $Tag
        createdAt = (Get-Date).ToString("o")
        commit = (& git -C $root rev-parse --short HEAD)
        dirty = $dirty
        cases = $cases
    }
    $manifestJson = $manifest | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText((Join-Path $dir "manifest.json"), $manifestJson + "`n", [System.Text.UTF8Encoding]::new($false))

    $failures = @()
    foreach ($case in $cases) {
        try { Invoke-Case $case $dir | Out-Null }
        catch { $failures += $_.Exception.Message }
    }

    if ($failures.Count -gt 0) {
        $failures | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        exit 1
    }
    Write-Host "完成。基线在 $dir"
    exit 0
}

# ── diff 模式 ────────────────────────────────────────────────────────────────
$baseDir = Join-Path $baselineRoot $Against
if (-not (Test-Path $baseDir)) {
    throw "基线不存在：$baseDir"
}
$manifestPath = Join-Path $baseDir "manifest.json"
if (-not (Test-Path $manifestPath)) {
    throw "基线缺少 manifest.json：$manifestPath"
}
$outDir = Join-Path $baselineRoot ("diff-" + $Tag + "-vs-" + $Against)
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
$failed = 0
foreach ($case in $manifest.cases) {
    $name = $case.name
    $expectedFile = Join-Path $baseDir "$name.txt"
    if (-not (Test-Path $expectedFile)) {
        Write-Host ("SKIP  {0}（基线缺文件）" -f $name) -ForegroundColor Yellow
        continue
    }

    $argv = @($trainer) + (Resolve-Args @($case.args))
    if ($case.kind -eq "external") {
        $exe = $case.exe.Replace("<ROOT>", $root)
        $argv = Resolve-Args @($case.args)
        Push-Location $root
        try {
            if ($exe -like "*.dll") { $raw = & dotnet $exe @argv 2>&1 | Out-String }
            else { $raw = & $exe @argv 2>&1 | Out-String }
        }
        finally { Pop-Location }
    }
    else {
        $raw = & dotnet @argv 2>&1 | Out-String
    }
    $current = Normalize-Output $raw
    # 存盘基线也过同一份归一化：X2 删掉意图诊断列之后，旧基线里的占位/字段要归到新形状再比，
    # 否则 18 组 trace 会只因诊断列的有无而不一致（动作面与读数必须逐位相同）。
    $expected = Normalize-Output ([System.IO.File]::ReadAllText($expectedFile))

    if ($current -ceq $expected) {
        Write-Host ("PASS  {0}" -f $name)
        continue
    }

    $failed++
    Write-Host ("FAIL  {0}" -f $name) -ForegroundColor Red
    # 手写逐行 diff：PS 5.1 的 Compare-Object 在这个脚本里会抛 SwitchParameter 绑定错误。
    $baseLines = @($expected -split "`n")
    $currentLines = @($current -split "`n")
    $diffLines = @()
    $common = [Math]::Min($baseLines.Count, $currentLines.Count)
    for ($line = 0; $line -lt $common; $line++) {
        if ($baseLines[$line] -cne $currentLines[$line]) {
            $diffLines += ("line {0}: BASE=[{1}]" -f ($line + 1), $baseLines[$line])
            $diffLines += ("line {0}: CURR=[{1}]" -f ($line + 1), $currentLines[$line])
            if ($diffLines.Count -ge 30) { break }
        }
    }
    if ($baseLines.Count -ne $currentLines.Count) {
        $diffLines += ("line count: BASE={0} CURR={1}" -f $baseLines.Count, $currentLines.Count)
    }
    $diffLines | Select-Object -First 30 | ForEach-Object { Write-Host ("  " + $_) }
    ($diffLines -join "`n") | Set-Content -Path (Join-Path $outDir "$name.diff.txt") -Encoding utf8
}

if ($failed -gt 0) {
    Write-Host ("`n{0} 项不一致。diff 写到 {1}" -f $failed, $outDir) -ForegroundColor Red
    exit 1
}
Write-Host "`n全部一致。" -ForegroundColor Green
exit 0

