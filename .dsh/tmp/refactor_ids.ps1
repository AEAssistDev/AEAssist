# 把 Fidelity 测试里的职业 id const 替换成 JobIds.… 引用；只动代码位置，跳过字符串与注释。
param([switch]$Apply)

$ErrorActionPreference = 'Stop'
$root = 'G:\Work\AEAssist4\test\AEAssist4.BardAI.Fidelity'

# file -> ordered list of @(oldName, newExpression)
$map = [ordered]@{
  'AxesConsensusTests.cs' = @(
    @('Bard', 'JobIds.Actors.AxesAndBuffs.Bard'),
    @('Boss', 'JobIds.Actors.AxesAndBuffs.Boss')
  )
  'PartyBuffsTests.cs' = @(
    @('Bard', 'JobIds.Actors.AxesAndBuffs.Bard'),
    @('Boss', 'JobIds.Actors.AxesAndBuffs.Boss')
  )
  'FflogsOfflineReadTests.cs' = @(
    @('Bard', 'JobIds.Actors.OfflineCache.Bard')
  )
  'AoeHandlingTests.cs' = @(
    @('LadonsbiteId', 'JobIds.Actions.Ladonsbite')
  )
  'FactsDotClockTests.cs' = @(
    @('CausticAbility', 'JobIds.DotDamageAbility(JobIds.Statuses.CausticBite)'),
    @('StormAbility', 'JobIds.DotDamageAbility(JobIds.Statuses.Stormbite)'),
    @('Caustic', 'JobIds.Statuses.CausticBite'),
    @('Storm', 'JobIds.Statuses.Stormbite'),
    @('Bard', 'JobIds.Actors.DotClock.Bard'),
    @('Target', 'JobIds.Actors.DotClock.Target')
  )
  'LearnedFactAlignmentTests.cs' = @(
    @('Caustic', 'JobIds.DotDamageAbility(JobIds.Statuses.CausticBite)'),
    @('Storm', 'JobIds.DotDamageAbility(JobIds.Statuses.Stormbite)'),
    @('Bard', 'JobIds.Actors.FactAlignment.Bard'),
    @('TargetA', 'JobIds.Actors.FactAlignment.TargetA'),
    @('TargetB', 'JobIds.Actors.FactAlignment.TargetB'),
    @('IronJaws', 'JobIds.Actions.IronJaws'),
    @('Gcd', 'JobIds.Actions.CausticBite')
  )
  'FidelityCastLedgerTests.cs' = @(
    @('Boulder', 'JobIds.Actions.RefulgentArrow'),
    @('Burst', 'JobIds.Actions.BurstShot'),
    @('Foe', 'JobIds.Actions.FoeRequiem'),
    @('Boss', 'JobIds.Actors.CastLedger.Boss'),
    @('Self', 'JobIds.Actors.CastLedger.Self'),
    @('Add', 'JobIds.Actors.CastLedger.Add')
  )
  'FidelityStrictMatcherTests.cs' = @(
    @('Boulder', 'JobIds.Actions.RefulgentArrow'),
    @('Burst', 'JobIds.Actions.BurstShot'),
    @('Boss', 'JobIds.Actors.StrictMatcher.Boss'),
    @('Self', 'JobIds.Actors.StrictMatcher.Self'),
    @('Add', 'JobIds.Actors.StrictMatcher.Add')
  )
  'FidelityGateTests.cs' = @(
    @('BattleVoice', 'JobIds.Statuses.BattleVoice'),
    @('HawksEye', 'JobIds.Statuses.HawksEye'),
    @('StraightShotReady', 'JobIds.Statuses.Barrage'),
    @('CausticBite', 'JobIds.Statuses.CausticBite'),
    @('Stormbite', 'JobIds.Statuses.Stormbite'),
    @('BossActor', 'JobIds.Actors.FidelityGate.Boss')
  )
  'FidelityCertificationBuilderTests.cs' = @(
    @('BattleVoice', 'JobIds.Statuses.BattleVoice')
  )
  'LearnedCrnTests.cs' = @(
    @('BurstShotId', 'JobIds.Actions.BurstShot'),
    @('HawksEyeStatusId', 'JobIds.Statuses.HawksEye'),
    @('CausticBiteId', 'JobIds.Actions.CausticBite'),
    @('StormbiteId', 'JobIds.Actions.Stormbite'),
    @('PlayerObjectId', 'JobIds.Objects.Player'),
    @('TargetObjectId', 'JobIds.Objects.Target')
  )
  'LearnedSnapshotReaderTests.cs' = @(
    @('TargetObjectId', 'JobIds.Objects.Target'),
    @('CausticBiteId', 'JobIds.Actions.CausticBite'),
    @('BloodletterId', 'JobIds.Actions.Bloodletter'),
    @('CausticStatusId', 'JobIds.Statuses.CausticBite'),
    @('DamageBuffStatusId', 'JobIds.FixtureStatuses.LearnerDamageBuff')
  )
  'ReferencePipelineTests.cs' = @(
    @('OtherBard', 'JobIds.Actors.ReferenceSequence.OtherBard'),
    @('SecondBoss', 'JobIds.Actors.ReferenceSequence.SecondBoss'),
    @('Bard', 'JobIds.Actors.ReferenceSequence.Bard'),
    @('Boss', 'JobIds.Actors.ReferenceSequence.Boss'),
    @('CausticBite', 'JobIds.Actions.CausticBite'),
    @('HeavyShot', 'JobIds.Actions.BurstShot'),
    @('RagingStrikes', 'JobIds.Actions.RagingStrikes'),
    @('AutoAttack', 'JobIds.Actions.AutoAttack'),
    @('Potion', 'JobIds.Items.Potion')
  )
  'TargetClassificationTests.cs' = @(
    @('ModeBoss', 'JobIds.Actors.TargetClassification.ModeBoss'),
    @('SecondBoss', 'JobIds.Actors.TargetClassification.SecondBoss'),
    @('Add', 'JobIds.Actors.TargetClassification.Add'),
    @('Bard', 'JobIds.Actors.TargetClassification.Bard')
  )
  'Top20AuditTests.cs' = @(
    @('BardActor', 'JobIds.Actors.Top20.Bard'),
    @('BossActor', 'JobIds.Actors.Top20.Boss')
  )
  'Top20EnvironmentTests.cs' = @(
    @('BardActor', 'JobIds.Actors.Top20.Bard'),
    @('BossActor', 'JobIds.Actors.Top20.Boss'),
    @('Teammate', 'JobIds.Actors.Top20.Teammate')
  )
}

function Get-CodeMask([string]$line) {
  # true = 该位置是代码（不在字符串/字符/注释里）
  $mask = New-Object bool[] ($line.Length + 1)
  $i = 0
  $state = 'code'
  while ($i -lt $line.Length) {
    $c = $line[$i]
    $next = if ($i + 1 -lt $line.Length) { $line[$i + 1] } else { [char]0 }
    switch ($state) {
      'code' {
        if ($c -eq '/' -and $next -eq '/') { $state = 'linecomment'; $i += 2; continue }
        if ($c -eq '/' -and $next -eq '*') { $state = 'blockcomment'; $i += 2; continue }
        if ($c -eq '@' -and $next -eq '"') { $mask[$i] = $true; $i += 2; $state = 'vstring'; continue }
        if ($c -eq '"') { $state = 'string'; $i++; continue }
        if ($c -eq "'") { $state = 'char'; $i++; continue }
        $mask[$i] = $true; $i++
      }
      'string' {
        if ($c -eq '\') { $i += 2; continue }
        if ($c -eq '"') { $state = 'code'; $i++; continue }
        $i++
      }
      'vstring' {
        if ($c -eq '"' -and $next -eq '"') { $i += 2; continue }
        if ($c -eq '"') { $state = 'code'; $i++; continue }
        # 插值洞不处理：这些文件里的插值洞 ${Add} 单独手工核对
        $i++
      }
      'char' {
        if ($c -eq '\') { $i += 2; continue }
        if ($c -eq "'") { $state = 'code'; $i++; continue }
        $i++
      }
      'linecomment' { $i++ }
      'blockcomment' {
        if ($c -eq '*' -and $next -eq '/') { $state = 'code'; $i += 2; continue }
        $i++
      }
    }
  }
  return $mask
}

$report = New-Object System.Collections.Generic.List[string]
$manual = New-Object System.Collections.Generic.List[string]

foreach ($file in $map.Keys) {
  $path = Join-Path $root $file
  $bytes = [System.IO.File]::ReadAllBytes($path)
  $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
  $text = [System.IO.File]::ReadAllText($path)
  $nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
  $lines = $text -split [regex]::Escape($nl)

  $out = New-Object System.Collections.Generic.List[string]
  foreach ($line in $lines) {
    $isConstDecl = $false
    foreach ($pair in $map[$file]) {
      $name = $pair[0]
      if ($line -match "^\s*private const (uint|long|int|ulong)\s+$([regex]::Escape($name))\s*=") { $isConstDecl = $true }
    }
    if ($isConstDecl) {
      if ($line -match '//') { $manual.Add("${file}: 声明带行尾注释，需手工删/留：$($line.Trim())") }
      $report.Add("${file}: - $($line.Trim())")
      continue
    }

    $mask = Get-CodeMask $line
    $new = $line
    foreach ($pair in $map[$file]) {
      $name = $pair[0]
      $expr = $pair[1]
      $re = [regex]"(?<![A-Za-z0-9_])$([regex]::Escape($name))(?![A-Za-z0-9_])"
      $sb = New-Object System.Text.StringBuilder
      $pos = 0
      $changed = $false
      foreach ($m in $re.Matches($line)) {
        if ($m.Index -lt $mask.Length -and $mask[$m.Index]) {
          [void]$sb.Append($line.Substring($pos, $m.Index - $pos))
          [void]$sb.Append($expr)
          $pos = $m.Index + $m.Length
          $changed = $true
        }
      }
      if ($changed) {
        [void]$sb.Append($line.Substring($pos))
        $new = $sb.ToString()
        # 第二轮替换可能在 $new 上，但每个名字只出现一次替换，安全
      }
    }
    if ($new -ne $line) { $report.Add("${file}:   $($line.Trim())`n${file}: → $($new.Trim())") }
    $out.Add($new)
  }

  if ($Apply) {
    $enc = New-Object System.Text.UTF8Encoding($hasBom)
    [System.IO.File]::WriteAllText($path, ($out -join $nl), $enc)
  }
}

$report | ForEach-Object { $_ }
"---"
$manual | ForEach-Object { $_ }
"TOTAL changed lines: $(($report | Where-Object { $_ -match '→' }).Count)"
