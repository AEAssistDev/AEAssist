<#
.SYNOPSIS
  Agent 用的"改完就验"入口：按改动推断最小构建/测试集合，输出精简摘要，完整日志落盘。

.DESCRIPTION
  默认（-Scope auto）：取 `git diff HEAD` + 未跟踪文件 → 归属到最近的 *.csproj →
    · 选出覆盖这些工程的测试工程（宿主 Tests / AcrTests / Fidelity，按 ProjectReference 传递闭包判断）；
    · 测试工程闭包覆盖不到的工程（工具、Simulator、Benchmarks…）单独构建；
    · 构建（-v:q，只回显错误）→ 运行 xunit v3 进程内 runner（本机 VSTest testhost 会因权限失败，不用 dotnet test）。
  改到 Directory.Build.props / .editorconfig / Analyzers 等全局输入时，自动升级为 all。
  屏幕输出控制在 ~40 行；完整构建/测试日志写到 artifacts/agent-logs/。

.EXAMPLE
  powershell -NoProfile -File .agents/scripts/verify.ps1                       # 按改动自动推断
  powershell -NoProfile -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.AttemptLedgerTests
  powershell -NoProfile -File .agents/scripts/verify.ps1 -Project acr/tools/AEAssist4.Timeline.Validator -NoTest
  powershell -NoProfile -File .agents/scripts/verify.ps1 -Full                 # 收尾门禁 = tools/gate/gate-run.ps1 -Tier quick
#>
[CmdletBinding()]
param(
    [ValidateSet('auto', 'host', 'acr', 'all')]
    [string]$Scope = 'auto',
    [string[]]$Project = @(),
    [string]$Class = '',
    [string]$Method = '',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$NoTest,
    [switch]$Full,
    # 跳 `suite=slow`（23 个策略基准类 + Timeline L4/Studio 重例）：内循环再快 ~25%。
    [switch]$Fast,
    # 关掉「只改某个职业定义/职业策略包就只跑该职业测试」的收窄，跑 ACR 全量。
    [switch]$AllTests,
    [int]$MaxLines = 25
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $root
$logDir = Join-Path $root 'artifacts\agent-logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$swAll = [Diagnostics.Stopwatch]::StartNew()

if ($Full) {
    $tier = if ($Configuration -eq 'Release') { 'std' } else { 'quick' }
    Write-Host "full gate -> tools/gate/gate-run.ps1 -Tier $tier -Subset all (Release, Rebuild)"
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\gate\gate-run.ps1') -Tier $tier -Subset all 2>&1 |
        Select-Object -Last 30
    exit $LASTEXITCODE
}

function Rel([string]$p) { $p.Substring($root.Length + 1).Replace('\', '/') }

# ── 工程图：ProjectReference 传递闭包 ───────────────────────────────────────
$allProj = @(git ls-files '*.csproj' 2>$null) + @(git ls-files --others --exclude-standard -- 'tools/*.csproj' 2>$null) |
    Where-Object { $_ -and (Test-Path $_) } | Sort-Object -Unique | ForEach-Object { (Resolve-Path $_).Path }
$refs = @{}
foreach ($p in $allProj) {
    $dir = Split-Path $p -Parent
    [xml]$x = Get-Content $p -Raw
    $refs[$p] = @($x.SelectNodes('//ProjectReference') | ForEach-Object {
            [IO.Path]::GetFullPath((Join-Path $dir $_.Include))
        })
}
function Closure([string]$p) {
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $stack = New-Object System.Collections.Stack
    $stack.Push($p)
    while ($stack.Count -gt 0) {
        $c = $stack.Pop()
        if ($seen.Add($c) -and $refs.ContainsKey($c)) { foreach ($r in $refs[$c]) { $stack.Push($r) } }
    }
    return $seen
}

$tests = [ordered]@{
    host = Join-Path $root 'test\AEAssist4.CombatRoutine.Tests\AEAssist4.CombatRoutine.Tests.csproj'
    acr  = Join-Path $root 'acr\test\AEAssist4.CombatRoutine.AcrTests\AEAssist4.CombatRoutine.AcrTests.csproj'
}
$closure = @{}
foreach ($k in $tests.Keys) { $closure[$k] = Closure $tests[$k] }

# ── 改动 → 工程 ────────────────────────────────────────────────────────────
function OwningProject([string]$file) {
    $dir = Split-Path (Join-Path $root $file) -Parent
    while ($dir -and $dir.Length -ge $root.Length) {
        $c = Get-ChildItem -Path $dir -Filter *.csproj -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($c) { return $c.FullName }
        if ($dir -eq $root) { break }
        $dir = Split-Path $dir -Parent
    }
    return $null
}

$changedProj = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$changedFiles = New-Object 'System.Collections.Generic.List[string]'
$global = $false
if ($Project.Count -gt 0) {
    foreach ($p in $Project) {
        # 注意：PowerShell 变量名不区分大小写，不能叫 $full（会撞 [switch]$Full）。
        $projPath = (Resolve-Path $p).Path
        if (Test-Path $projPath -PathType Container) { $projPath = (Get-ChildItem $projPath -Filter *.csproj | Select-Object -First 1).FullName }
        [void]$changedProj.Add($projPath)
    }
} elseif ($Scope -eq 'auto') {
    # git 的 CRLF 告警走 stderr；PS 5.1 在 EAP=Stop 下会把原生 stderr 当成终止错误，这里临时放宽。
    $ErrorActionPreference = 'Continue'
    $files = @(git diff --name-only HEAD 2>$null) + @(git ls-files --others --exclude-standard 2>$null)
    $ErrorActionPreference = 'Stop'
    $files = $files | Where-Object { $_ } | Sort-Object -Unique
    foreach ($f in $files) { [void]$changedFiles.Add($f) }
    foreach ($f in $files) {
        if ($f -match '(^|/)(Directory\.Build\.(props|targets)|Directory\.Packages\.props|\.editorconfig|global\.json|NuGet\.config)$' -or
            $f -like 'src/AEAssist4.Analyzers/*') { $global = $true; continue }
        if ($f -notmatch '\.(cs|csproj|props|targets|json|resx|xaml)$') { continue }
        $p = OwningProject $f
        if ($p) { [void]$changedProj.Add($p) }
    }
}

$runTests = New-Object System.Collections.Generic.List[string]
if ($global -or $Scope -eq 'all') { $runTests.AddRange([string[]]@('host', 'acr')) }
elseif ($Scope -eq 'host') { $runTests.Add('host') }
elseif ($Scope -eq 'acr') { $runTests.Add('acr') }
else {
    foreach ($k in $tests.Keys) {
        foreach ($p in $changedProj) {
            if ($closure[$k].Contains($p)) { if (-not $runTests.Contains($k)) { $runTests.Add($k) }; break }
        }
    }
}

# 只改一个职业定义或一个职业策略包时把 ACR 套件收窄到 `*X*Tests`：内循环从 1277 例降到该职业的几十例。
# 收窄条件：改动工程只有职业事实工程 `src/AEAssist4.Jobs` 与/或同一个职业的 ACR 入口包，且职业事实侧改动文件全部落在同一个
# `src/AEAssist4.Jobs/<Job>/` 目录（职业事实是单体工程，按文件而非工程判断职业）。
$jobHint = $null
if (-not $AllTests -and -not $Class -and -not $global -and $changedProj.Count -gt 0) {
    $jobs = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $scoped = $true
    $jobsProj = $false
    foreach ($p in $changedProj) {
        $rel = Rel $p
        if ($rel -match '^acr/src/AEAssist\.ACR\.([A-Za-z]+)AI[/.]') { [void]$jobs.Add($Matches[1]) }
        elseif ($rel -match '^src/AEAssist4\.Jobs/AEAssist4\.Jobs\.csproj$') { $jobsProj = $true }
        else { $scoped = $false; break }
    }
    if ($scoped -and $jobsProj) {
        if ($changedFiles.Count -eq 0) { $scoped = $false }
        foreach ($f in $changedFiles) {
            if ($f -match '^src/AEAssist4\.Jobs/([A-Za-z]+)/') { [void]$jobs.Add($Matches[1]) }
            else { $scoped = $false; break }
        }
        if ($jobs.Count -eq 0) { $scoped = $false }
    }
    if ($scoped -and $jobs.Count -eq 1) { $jobHint = @($jobs)[0] }
}

$buildList = New-Object System.Collections.Generic.List[string]
if ($NoTest -and $changedProj.Count -gt 0 -and -not $global -and $Scope -eq 'auto') {
    # 只构建：直接构建改动工程本身，不必拉上覆盖它的测试工程。
    foreach ($p in $changedProj) { $buildList.Add($p) }
    $runTests.Clear()
}
foreach ($k in $runTests) { $buildList.Add($tests[$k]) }
foreach ($p in $changedProj) {
    $covered = $false
    foreach ($k in $runTests) { if ($closure[$k].Contains($p)) { $covered = $true; break } }
    if (-not $covered -and -not $buildList.Contains($p)) { $buildList.Add($p) }
}

if ($buildList.Count -eq 0) {
    Write-Host 'verify: no C# project affected by current changes (docs/config only). Nothing to build.'
    Write-Host 'hint : -Scope host|acr|all or -Project <dir> to force.'
    exit 0
}

Write-Host ("verify: config={0} build=[{1}] test=[{2}]" -f $Configuration,
    (($buildList | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) }) -join ', '),
    $(if ($NoTest) { 'skipped' } else { $runTests -join ', ' }))

# ── 构建 ───────────────────────────────────────────────────────────────────
$failed = $false
foreach ($p in $buildList) {
    $name = [IO.Path]::GetFileNameWithoutExtension($p)
    $log = Join-Path $logDir "$stamp-build-$name.log"
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $out = & dotnet build $p -c $Configuration -p:Platform=x64 -nologo -v:q -clp:NoSummary "-flp:logfile=$log;verbosity=normal" 2>&1
    $code = $LASTEXITCODE
    $errs = @($out | Where-Object { $_ -match ': error ' } | ForEach-Object { ($_ -replace '\s+\[[^\]]+\.csproj[^\]]*\]$', '').Trim() } | Sort-Object -Unique)
    Write-Host ("build {0,-48} {1} {2,4}s{3}" -f $name, $(if ($code -eq 0) { 'ok  ' } else { 'FAIL' }), [int]$sw.Elapsed.TotalSeconds,
        $(if ($errs.Count) { "  errors=$($errs.Count)" } else { '' }))
    if ($code -ne 0) {
        $failed = $true
        $errs | Select-Object -First $MaxLines | ForEach-Object { Write-Host "  $(($_ -replace [regex]::Escape($root + '\'), ''))" }
        if ($errs.Count -gt $MaxLines) { Write-Host "  ... $($errs.Count - $MaxLines) more" }
        if (-not $errs.Count) { $out | Select-Object -Last 10 | ForEach-Object { Write-Host "  $_" } }
        Write-Host "  log: $(Rel $log)"
        break
    }
}
if ($failed -or $NoTest -or $runTests.Count -eq 0) {
    Write-Host ("verify: {0} in {1}s" -f $(if ($failed) { 'BUILD FAILED' } else { 'build ok' }), [int]$swAll.Elapsed.TotalSeconds)
    exit $(if ($failed) { 1 } else { 0 })
}

# ── 测试（分片 xunit v3 进程内 runner，见 run-tests.ps1） ─────────────────
try {
    $probe = Join-Path $env:TEMP ("ae4probe-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $probe -ErrorAction Stop | Out-Null
    Remove-Item $probe -Force
} catch {
    $env:TEMP = Join-Path $root '.tmp\ae4test'; $env:TMP = $env:TEMP
    New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
    Write-Host "note : %TEMP% not writable, using .tmp/ae4test"
}

foreach ($k in $runTests) {
    $proj = $tests[$k]
    $name = [IO.Path]::GetFileNameWithoutExtension($proj)
    # 用 `dotnet <dll>` 而不是 apphost exe：agent 沙箱里直接启 exe 会报 0xC0000142（DLL 初始化失败）。
    $dll = Join-Path (Split-Path $proj -Parent) "bin\x64\$Configuration\$name.dll"
    $log = Join-Path $logDir "$stamp-test-$name.log"
    $runner = Join-Path $PSScriptRoot 'run-tests.ps1'
    $runnerArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner, '-Dll', $dll)
    if ($Class) { $runnerArgs += @('-Class', $Class) }
    if ($Method) { $runnerArgs += @('-Method', $Method) }
    if ($k -eq 'acr' -and $jobHint -and -not $Class) {
        $runnerArgs += @('-Class', "*$jobHint*Tests")
        Write-Host ("note : narrowed ACR suite to *{0}*Tests (only that job pack changed; -AllTests to override)" -f $jobHint)
    }
    if ($Fast) { $runnerArgs += @('-TraitNot', 'suite=slow') }
    $ErrorActionPreference = 'Continue'
    $out = @(& powershell @runnerArgs 2>&1 | ForEach-Object { [string]$_ })
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    $out | Set-Content -LiteralPath $log
    $out | Where-Object { $_ -match '^(test |  )' } | ForEach-Object { Write-Host $_ }
    if ($code -ne 0) {
        $failed = $true
        Write-Host "  log: $(Rel $log)"
    }
}

Write-Host ("verify: {0} in {1}s" -f $(if ($failed) { 'FAILED' } else { 'all green' }), [int]$swAll.Elapsed.TotalSeconds)
exit $(if ($failed) { 1 } else { 0 })
