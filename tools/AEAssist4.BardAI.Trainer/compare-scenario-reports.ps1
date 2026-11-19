param(
    [Parameter(Mandatory = $true)][string]$Before,
    [Parameter(Mandatory = $true)][string]$After
)

# 逐副本对照：读两侧的报告 JSON，逐字段比。要证明的是"改造前后逐位相同"，
# 所以只比**策略侧**的读数与逐动作施放（参考侧由同一份 parse 重放，不随改动变化）。
$fields = @(
    'Ratio',
    'PolicyPotency',
    'ReferencePotency',
    'GcdSubmissions',
    'OgcdSubmissions',
    'ControlViolations',
    'NoneChoices',
    'TargetFallbacks',
    'SelfShapedHostileCasts',
    'DotUptime',
    'CdIdleCasts',
    'FreeIdleCasts',
    'AlignedIdleCasts',
    'BurstWindowGcds',
    'BurstWindowOgcds',
    'BurstWindowShortfall',
    'PolicyAddDotActions',
    'PolicyAddDotDamage'
)

$b = Get-Content -Raw -LiteralPath $Before | ConvertFrom-Json
$a = Get-Content -Raw -LiteralPath $After | ConvertFrom-Json

$diffs = 0
foreach ($setIndex in 0..($b.Sets.Count - 1)) {
    $bs = $b.Sets[$setIndex]
    $as = $a.Sets[$setIndex]
    if ($bs.Set -ne $as.Set) {
        Write-Output "SET MISMATCH $($bs.Set) vs $($as.Set)"
        $diffs++
    }
    for ($r = 0; $r -lt $bs.Replicas.Count; $r++) {
        $br = $bs.Replicas[$r]
        $ar = $as.Replicas[$r]
        foreach ($f in $fields) {
            $bv = $br.$f
            $av = $ar.$f
            if ([string]::Equals([string]$bv, [string]$av)) { continue }
            Write-Output "DIFF set=$($bs.Set) rank=$($br.Rank) field=$f before=$bv after=$av"
            $diffs++
        }

        # 逐动作施放序列：动作名 + 次数 + 威力，按名字排序后拼成一条字符串再比。
        $fmt = {
            param($actions)
            ($actions | Sort-Object Action | ForEach-Object { "$($_.Action):$($_.Casts):$([math]::Round($_.Potency, 4))" }) -join '|'
        }
        $bp = & $fmt $br.PolicyActions
        $ap = & $fmt $ar.PolicyActions
        if ($bp -ne $ap) {
            Write-Output "DIFF set=$($bs.Set) rank=$($br.Rank) field=PolicyActions"
            Write-Output "  before: $bp"
            Write-Output "  after : $ap"
            $diffs++
        }
    }
}

Write-Output "replicas=$($b.Sets[0].Replicas.Count) diffs=$diffs"
if ($diffs -eq 0) { Write-Output 'IDENTICAL' } else { Write-Output 'NOT-IDENTICAL' }
