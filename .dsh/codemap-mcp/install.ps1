# 把 codemap 注册成 DSH 的 MCP 服务（stdio）。
#
#   pwsh -File .dsh/codemap-mcp/install.ps1                 # 默认 desktop profile
#   pwsh -File .dsh/codemap-mcp/install.ps1 -Profile <dir>  # 指定 profile
#
# 幂等：只维护 `# >>> codemap-mcp >>>` 标记块，重复运行不会叠加条目。
# 旧的 dsh-codemap 插件条目不会被自动删除，检测到会给出警告（两者同名会冲突）。
[CmdletBinding()]
param(
  [string]$Profile,
  [string]$Root
)

$ErrorActionPreference = 'Stop'

# 默认值放在函数体里：Windows PowerShell 5.1 在 param() 默认值阶段还拿不到 $PSScriptRoot。
if (-not $Profile) { $Profile = Join-Path $env:USERPROFILE '.dsh\profiles\desktop' }
if (-not $Root) {
  $scriptDir = $PSScriptRoot
  if (-not $scriptDir) { $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path }
  $Root = (Resolve-Path (Join-Path $scriptDir '..\..')).Path
}
$Root = (Resolve-Path -LiteralPath $Root).Path

$patch = Join-Path $Profile 'cordis.patch.yml'
if (-not (Test-Path -LiteralPath $patch)) {
  throw "profile patch not found: $patch"
}
$server = Join-Path $Root '.dsh\codemap-mcp\server.mjs'
if (-not (Test-Path -LiteralPath $server)) {
  throw "codemap server not found: $server"
}

$begin = '# >>> codemap-mcp >>>'
$end = '# <<< codemap-mcp <<<'
$text = Get-Content -LiteralPath $patch -Raw
if ($null -eq $text) { $text = '' }

# 先移除旧标记块（(?s) 让 . 匹配换行）。
$pattern = [regex]::Escape($begin) + '(?s).*?' + [regex]::Escape($end) + '\r?\n?'
$text = [regex]::Replace($text, $pattern, '')

# 手写（没有标记块）的同名条目无法安全地按 YAML 结构删除，直接拒绝，避免插入第二条。
if ($text -match '(?m)^\s*-\s*id:\s*codemap-mcp\s*$') {
  throw 'cordis.patch.yml 里已有未标记的 codemap-mcp 条目；请先删掉它，再运行本脚本（脚本只维护标记块）。'
}

$rootYaml = $Root.Replace('\', '/')
$serverYaml = $server.Replace('\', '/')
$block = @"
$begin
# codemap MCP 服务（stdio）：harness 启动时由 dsh-mcp-client 自动拉起，
# 进程内 fs.watch 仓库，文件变动后增量刷新索引。此块由 install.ps1 生成。
- insert:
    - id: codemap-mcp
      name: '@deepseek-ai/dsh-mcp-client'
      config:
        serverName: codemap
        transport: stdio
        command: node
        args:
          - $serverYaml
        cwd: $rootYaml
        toolCallTimeoutMs: 120000
        failOnStartupError: false
$end
"@

$text = $text.TrimEnd() + "`r`n`r`n" + $block
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($patch, $text, $utf8NoBom)
Write-Host "patched $patch"

$oldLink = Join-Path $Profile 'node_modules\dsh-codemap'
if ((Test-Path -LiteralPath $oldLink) -or ($text -match '(?m)^\s*-?\s*id:\s*codemap\s*$')) {
  Write-Warning '检测到旧的 dsh-codemap 插件（条目或 junction）。它会和 MCP 服务同时 watch/写同一份索引与地图，先停用/删除旧插件再重启 harness。'
}
