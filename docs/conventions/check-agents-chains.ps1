# 计算每个目录的 AGENTS.md 注入链体积（根 → 各级祖先 → 本目录）。
# DSH 的 agent-instructions 插件按这条链渲染成一条 user/message 注入上下文，
# 链超过注入上限会丢掉较宽泛的文件并反复重新渲染；仓库预算是单条链 35 KB。
# 用法：pwsh -File docs/conventions/check-agents-chains.ps1 [-Limit 30]
param([int]$Limit = 30)

$root = (Get-Location).Path
$docs = Get-ChildItem -Path $root -Recurse -Filter AGENTS.md -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj|node_modules|\.git|\.superpowers)\\' } |
    ForEach-Object {
        [pscustomobject]@{
            dir = $_.DirectoryName
            rel = $_.FullName.Substring($root.Length + 1)
            kb  = [math]::Round($_.Length / 1KB, 2)
        }
    }

$rows = foreach ($d in $docs) {
    $chain = $docs | Where-Object { $d.dir -eq $_.dir -or $d.dir.StartsWith($_.dir + '\') }
    [pscustomobject]@{
        leaf    = $d.rel
        chainKB = [math]::Round((($chain | Measure-Object kb -Sum).Sum), 1)
        parts   = $chain.Count
    }
}

"files=$($docs.Count)  totalKB=$([math]::Round((($docs | Measure-Object kb -Sum).Sum), 1))  rootKB=$([math]::Round((Get-Item (Join-Path $root 'AGENTS.md')).Length / 1KB, 2))"
"--- top $Limit chains (budget 35 KB) ---"
$rows | Sort-Object chainKB -Descending | Select-Object -First $Limit | Format-Table -AutoSize
"--- over budget ---"
($rows | Where-Object { $_.chainKB -gt 35 } | Measure-Object).Count
