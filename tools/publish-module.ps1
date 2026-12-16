<#
.SYNOPSIS
  AEAssist4 独立发布可选内容包（timelines / timeline-skills）：按需打包 → 上传 COS modules/<id>/ → 原子更新 versions.json。

.DESCRIPTION
  本脚本不触碰 version.json，不做提交信息/更新日志检查，也不执行 git commit/push。
  适合仅更新官方时间轴数据（acr/config/timelines/_baseline）或时间轴创作工具（TimelineSkills）时单独发布。

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-module.ps1 timelines
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-module.ps1 timeline-skills
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-module.ps1 all -DryRun -NoPrompt
#>
[CmdletBinding()]
param(
    # 要发布的模块：timelines、timeline-skills、all，或逗号分隔组合。
    [Parameter(Position = 0)]
    [string]$Module = 'all',
    # 发布配置；默认 config\local\release.json（也可用 AEASSIST4_RELEASE_CONFIG）。
    [string]$ConfigFile = '',
    # 显式指定模块版本号（仅单模块时可用）。
    [string]$ModuleVersion = '',
    # 仅对比云端差异，不上传。
    [switch]$DryRun,
    # 即使远端 releaseId 与本地一致也强制发布。
    [switch]$Force,
    # 跳过 dotnet 构建（复用已有 Output/Release 与 Output/Tools 产物）。
    [switch]$SkipBuild,
    # 跳过 TimelineSkills 打包冒烟。
    [switch]$SkipSmoke,
    # 强制重编 acr/AEAssist.ACR.sln 以刷新 capabilities/。
    [switch]$RebuildAcr,
    # 不弹结束提示框（CI / agent 调用）；也可用环境变量 AEASSIST4_RELEASE_NOPROMPT=1。
    [switch]$NoPrompt
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $repo

$logDir = Join-Path $repo 'artifacts\agent-logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$buildLog = Join-Path $logDir 'publish-module.build.log'
$packageLog = Join-Path $logDir 'publish-module.package.log'
$toolLog = Join-Path $logDir 'publish-module.tool.log'
$publishLog = Join-Path $logDir 'publish-module.publish.log'
foreach ($log in @($buildLog, $packageLog, $toolLog, $publishLog)) {
    Remove-Item -LiteralPath $log -Force -ErrorAction SilentlyContinue
}

$configPath = $ConfigFile
if ([string]::IsNullOrWhiteSpace($configPath)) { $configPath = $env:AEASSIST4_RELEASE_CONFIG }
if ([string]::IsNullOrWhiteSpace($configPath)) { $configPath = 'config\local\release.json' }
if (-not [System.IO.Path]::IsPathRooted($configPath)) { $configPath = Join-Path $repo $configPath }

function Resolve-ModuleList {
    param([string]$Raw)
    if ([string]::IsNullOrWhiteSpace($Raw)) {
        throw "模块参数不能为空；请使用 timelines、timeline-skills 或 all。"
    }

    $tokens = @($Raw.Split(',') | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ -ne '' })
    if ($tokens.Count -eq 0) {
        throw "模块参数不能为空；请使用 timelines、timeline-skills 或 all。"
    }
    if ($tokens -contains 'all') {
        return @('timelines', 'timeline-skills')
    }

    $result = New-Object System.Collections.Generic.List[string]
    foreach ($token in $tokens) {
        if ($token -notin @('timelines', 'timeline-skills')) {
            throw "未知模块 '$token'；允许值：timelines、timeline-skills、all。"
        }
        if (-not $result.Contains($token)) {
            $result.Add($token)
        }
    }
    return $result.ToArray()
}

function Invoke-Logged {
    param(
        [Parameter(Mandatory)][string]$Title,
        [Parameter(Mandatory)][string]$LogPath,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    Write-Host ''
    Write-Host "=== $Title ===" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $Action 2>&1 | ForEach-Object {
            if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.ToString() } else { $_ }
        } | Tee-Object -FilePath $LogPath | Out-Host
        return $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previousPreference
    }
}

function Get-LogTail {
    param([string]$Path, [int]$Lines = 25)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path)) {
        return '（该阶段没有捕获到输出，详见控制台）'
    }
    $logLines = @(Get-Content -LiteralPath $Path -ErrorAction SilentlyContinue | Where-Object { $_.Trim().Length -gt 0 })
    if ($logLines.Count -eq 0) {
        return '（该阶段没有捕获到输出，详见控制台）'
    }
    return (($logLines | Select-Object -Last $Lines | ForEach-Object {
                if ($_.Length -gt 180) { $_.Substring(0, 180) + '…' } else { $_ }
            }) -join [Environment]::NewLine)
}

function Show-ResultDialog {
    param(
        [Parameter(Mandatory)][ValidateSet('success', 'failure')][string]$Outcome,
        [Parameter(Mandatory)][string]$Message
    )
    $title = if ($Outcome -eq 'success') { 'AEAssist4 模块发布完成' } else { 'AEAssist4 模块发布失败' }

    Write-Host ''
    Write-Host ('=' * 64)
    Write-Host $title -ForegroundColor $(if ($Outcome -eq 'failure') { 'Red' } else { 'Green' })
    Write-Host $Message
    Write-Host ('=' * 64)

    if ($NoPrompt -or $env:AEASSIST4_RELEASE_NOPROMPT -eq '1') { return }

    Add-Type -AssemblyName System.Windows.Forms
    $icon = if ($Outcome -eq 'success') { [System.Windows.Forms.MessageBoxIcon]::Information } else { [System.Windows.Forms.MessageBoxIcon]::Error }
    if ($Message.Length -gt 3500) { $Message = '…' + $Message.Substring($Message.Length - 3400) }
    [void][System.Windows.Forms.MessageBox]::Show($Message, $title, [System.Windows.Forms.MessageBoxButtons]::OK, $icon)
}

$utf8NoBom = [Text.UTF8Encoding]::new($false)
$previousConsoleEncoding = [Console]::OutputEncoding
$previousOutputEncoding = $OutputEncoding
[Console]::OutputEncoding = $utf8NoBom
$OutputEncoding = $utf8NoBom

try {
    $stage = '预检'
    $activeLog = $null
    $modules = @()
    $moduleSpec = ''

    try {
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
            throw '找不到 dotnet，请安装 .NET 10 SDK 并加入 PATH。'
        }
        if (-not (Test-Path -LiteralPath $configPath)) {
            throw "发布配置不存在：$configPath`n请从 tools\AEAssist4.ReleaseTool\release.config.example.json 复制到 config\local\release.json 并填写 bucket / region / secretId / secretKey。"
        }

        $modules = Resolve-ModuleList $Module
        $moduleSpec = $modules -join ','
        if (-not [string]::IsNullOrWhiteSpace($ModuleVersion) -and $modules.Count -ne 1) {
            throw '-ModuleVersion 只能在发布单个模块时使用。'
        }

        Write-Host ''
        Write-Host '============================================================' -ForegroundColor Cyan
        Write-Host ' AEAssist4 module publish'
        Write-Host "   repo    : $repo"
        Write-Host "   config  : $configPath"
        Write-Host "   modules : $moduleSpec"
        if ($DryRun) { Write-Host '   mode    : DryRun' }
        Write-Host '============================================================' -ForegroundColor Cyan

        if ($modules -contains 'timelines') {
            $baselineManifest = Join-Path $repo 'acr\config\timelines\_baseline\timeline-repo.json'
            if (-not (Test-Path -LiteralPath $baselineManifest)) {
                throw "找不到官方时间轴基线仓库：$baselineManifest"
            }
        }

        if ($modules -contains 'timeline-skills') {
            if (-not $SkipBuild) {
                $stage = '构建 Timeline.Validator'
                $activeLog = $buildLog
                $code = Invoke-Logged -Title $stage -LogPath $buildLog -Action {
                    dotnet build 'acr\tools\AEAssist4.Timeline.Validator' -c Release -p:Platform=x64 -nologo -v:m
                    if ($LASTEXITCODE -ne 0) { return }

                    $acrOut = 'Output\Release\ACR'
                    $hasAcr = (Test-Path -LiteralPath $acrOut) -and @(
                        Get-ChildItem -Path $acrOut -Directory -ErrorAction SilentlyContinue |
                            Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName ($_.Name + '.dll')) }
                    ).Count -gt 0

                    if ($RebuildAcr -or -not $hasAcr) {
                        Write-Host '--- 构建 acr\AEAssist.ACR.sln 以生成 ACR 能力清单 ---'
                        dotnet build 'acr\AEAssist.ACR.sln' -c Release -p:Platform=x64 -nologo -v:m
                    }
                }
                if ($code -ne 0) { throw "TimelineSkills 依赖构建失败（退出码 $code）。" }
            }

            $stage = '打包 TimelineSkills'
            $activeLog = $packageLog
            $code = Invoke-Logged -Title $stage -LogPath $packageLog -Action {
                $pkgArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', 'tools\package-timeline-skills.ps1', '-Configuration', 'Release')
                if ($SkipSmoke) { $pkgArgs += '-SkipSmoke' }
                & powershell @pkgArgs
            }
            if ($code -ne 0) { throw "TimelineSkills 打包失败（退出码 $code）。" }
        }

        $toolDll = 'Output\Tools\ReleaseTool\AEAssist4.ReleaseTool.dll'
        if (-not $SkipBuild -or -not (Test-Path -LiteralPath $toolDll)) {
            $stage = '构建发布工具'
            $activeLog = $toolLog
            $code = Invoke-Logged -Title '构建发布工具 (tools\AEAssist4.ReleaseTool)' -LogPath $toolLog -Action {
                dotnet build 'tools\AEAssist4.ReleaseTool' -c Release -p:Platform=x64 -nologo -v:m
            }
            if ($code -ne 0) { throw "发布工具构建失败（退出码 $code）。" }
        }
        if (-not (Test-Path -LiteralPath $toolDll)) {
            throw "发布工具产物不存在：$toolDll"
        }

        $stage = if ($DryRun) { '对比模块云端差异' } else { '发布模块到 COS' }
        $activeLog = $publishLog
        $code = Invoke-Logged -Title $stage -LogPath $publishLog -Action {
            $cliArgs = @($toolDll, $(if ($DryRun) { '--dry-run' } else { '--publish' }), '--module', $moduleSpec, '--config', $configPath)
            if (-not [string]::IsNullOrWhiteSpace($ModuleVersion)) {
                $cliArgs += @('--module-version', $ModuleVersion)
            }
            if ($Force) {
                $cliArgs += '--force'
            }
            & dotnet @cliArgs
        }
        if ($code -ne 0) { throw "$stage 失败（退出码 $code）。" }
    } catch {
        $failureText = $_.Exception.Message
        if ($activeLog -and -not (Test-Path -LiteralPath $activeLog)) { $activeLog = $null }
        $message = "阶段：$stage`n原因：$failureText`n`n—— 该阶段日志最后几行 ——`n$(Get-LogTail -Path $activeLog)`n`n完整日志：$(if ($activeLog) { $activeLog } else { $logDir })"
        Show-ResultDialog -Outcome 'failure' -Message $message
        exit 1
    }

    $doneMsg = if ($DryRun) {
        "模块 [$moduleSpec] 云端对比完成（未上传）。"
    } else {
        "模块 [$moduleSpec] 已处理并同步至 COS（version.json 未改动）。"
    }
    Show-ResultDialog -Outcome 'success' -Message $doneMsg
    exit 0
} finally {
    [Console]::OutputEncoding = $previousConsoleEncoding
    $OutputEncoding = $previousOutputEncoding
}
