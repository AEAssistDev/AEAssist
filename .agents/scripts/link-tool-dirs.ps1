# 为只认自家目录的 agent 工具建立指向 .agents/ 的目录联接（Windows junction，无需管理员）。
# .agents/skills 是唯一来源；Antigravity / Codex / Gemini CLI 等直接读 .agents/skills，
# Claude Code 只读 .claude/skills，所以给它建一个联接。新克隆后运行一次即可，重复运行幂等。
#   powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/link-tool-dirs.ps1
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$target = Join-Path $root '.agents\skills'

$links = @(
    (Join-Path $root '.claude\skills')
)

foreach ($link in $links) {
    $parent = Split-Path $link -Parent
    New-Item -ItemType Directory -Force -Path $parent | Out-Null
    if (Test-Path $link) {
        $item = Get-Item $link -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            Write-Host "ok   $link (already linked)"
            continue
        }
        throw "$link exists and is a real directory; move its content into .agents/skills first."
    }
    cmd /c mklink /J "$link" "$target" | Out-Null
    Write-Host "link $link -> $target"
}
