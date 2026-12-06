# 诗人五原则 KPI 契约（brd-kpi-v2）

定义五原则 KPI 采样面、24 条指标口径、参考侧重建、JSON schema（`schemaVersion = 4`、`formulaVersion = "brd-kpi-v2"`）、门禁与偏差审计及 CLI。KPI 不进训练目标（见 [objective-v4.md](objective-v4.md)）；相对门槛文件见 [brd-thresholds-v1.md](brd-thresholds-v1.md)。

实现：`acr/tools/AEAssist4.BardAI.Trainer/Kpi/`、`Kpi/Gate/`、`Kpi/Reference/`、`Commands/{KpiCommand,ReferenceKpiCommand,KpiGateThresholdsFile}.cs`。

## CLI 与退出码

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi `
  --allow-research --suite=reference --thresholds=acr/config/thresholds-7.5.json `
  --json=artifacts/reports/kpi/policy.json --tag=baseline --fail-on-regression
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi-reference `
  --require-full --json=artifacts/reports/kpi/reference-summary.json
```

- `eval kpi`：选项 `--suite` / `--fight` / `--json` / `--tag` / `--thresholds` / `--fail-on-regression` / `--audit-warn` / `--allow-research`。退出码：未登记偏差（无 `--audit-warn`）`2`（优先）；`--fail-on-regression` 且回归或硬项失败 `1`；参数/门槛错 `2`；余 `0`。
- `eval kpi-reference`：选项 `--sets`（默认 `reference,reference-101,reference-102`）/ `--limit` / `--require-full` / `--out`（默认 `artifacts/fflogs`）/ `--json`（默认 `artifacts/reports/kpi/reference-summary.json`）。退出码：任一集 `measured == 0` 退 `2`；`--require-full` 且 `missing > 0` 退 `1`；余 `0`。两命令均拒 `--rotation=handwritten` 与 `--fail-below`（退 `2`）。

## 采样面与公共算术

- **`BardKpiSampler`**：`CollectKpi == true` 启用，调度器执行后每发布帧采只读快照；按 `AtMs` 去重、倒退抛错；容量 `8192`（满置 `truncated`）；间隔 `> 250 ms` 计 `gapCount`/`maxGapMs`；trace 上限 `2048`；`< 2` 帧全指标 `untested`。
- **样本结构**：`BardKpiFrame` 含 `atMs`、`song`/`songRemainingMs`、量谱（`repertoire`/`soulVoice`/`codaCount`）、双 DoT 剩余与快照倍率、三爆发剩余及层数、proc（`hasHawksEye`/`hasBarrage`/`hasBlastReady`/`hasResonantReady`/`hasEncoreReady`/`encoreStacks`）、`hostileCount`/`partyBuffActive`/`nextPartyBuffMs`、`gcdRemainingMs`/`remainingWeaveCapacity`/`inCombat`/`isDead`、决策候选/分数、`forcedIdleMs`/`invulnerableMs`；`BardKpiActionSample` 每帧按 `BardAction` 序采 `28` 行（`ready`/`cooldownRemainingMs`/`charges`/`maxCharges`/`recastMs`）。
- **算术**：`dt(i) = frames[i+1].AtMs - frames[i].AtMs`（末帧 `0`）；`activeDt(i) = max(0, dt(i) - max(0, frames[i+1].ForcedIdleMs - frames[i].ForcedIdleMs))`；`FrameIndexAt(t)` 二分取末 `AtMs <= t`（早于首帧 `0`）；`resolutionMs = 100`。

## 24 条指标定义

按 `BardKpiCalculator.MetricSurface` 固定顺序。公式面哈希 `sha256("brd-kpi-v2" + Σ("\n" + id + "|" + Direction + "|" + unit))`（`Direction` 取枚举名 `Higher`/`Lower`/`Report`，小写十六进制），当前值 `283c8a1d9ffb3139186c63a95543c19409d29a06839730e44d2d8858c4ae454f`。

| 原则 | `id` | 方向 | 单位 | 公式 / 分母 |
|---|---|---|---|---|
| 1 | `burst-overlap-gcds` | higher | count | 三 buff 交叠窗内 GCD 均值（`expected = 7`；无窗 `not-applicable`） |
| 1 | `burst-window-actions` | lower | count | 各交叠窗内 9 项期望动作短缺合计（无窗 `not-applicable`） |
| 1 | `party-align-share` | higher | ratio | `Σ 威力(≥600 GCD ∧ partyBuffActive) / Σ 威力(≥600 GCD)` |
| 1 | `own-buff-align-share` | higher | ratio | 同上，条件 `ragingRemainingMs > 0` |
| 1 | `muse-gcds` | higher | count | Army's Muse（10 s，1932）内 GCD 数（`untested`） |
| 1 | `buff-covered-gcds` | higher | count | 基础威力 ≥ 200 的 GCD 处于自身任一爆发 buff 内次数 |
| 1 | `buff-covered-ogcds` | higher | count | 同上，仅 oGCD |
| 2 | `abc-uptime` | higher | ratio | `gcdSubmissions / Σ_{hostileCount>0}(activeDt / burstShot.recastMs)`（不钳位） |
| 2 | `idle-free` | lower | casts/min | 4 自由技能满层空转：`(Σ_{hostileCount>0} activeDt / recastMs) / (activeMs / 60000)` |
| 2 | `idle-aligned` | lower | casts/min | 7 对齐技能满层空转（自施，不限目标数），公式同上 |
| 2 | `cd-skill-coverage` | higher | ratio | 11 独立 CD 技能：`Σ 施放 / (Σ 施放 + Σ 未归一满层空转)` |
| 2 | `empyreal-drift` | lower | count | 相邻九天连箭 `max(0, gap - 15000 - forcedBetween - noTargetMs) > 2000` 次数（`<2` 次 `not-applicable`） |
| 2 | `first-use-offset` | lower | count | 6 项首发超限技能数（未施放不出逐动作行、不计违规） |
| 3 | `dot-uptime` | higher | ratio | 世界 DoT ledger 实际/理论满跳威力（参考侧：任意 boss 并集，扣不可选中并集） |
| 3 | `dot-clip-per-min` | lower | seconds/min | 刷新裁掉旧剩余秒数和 ÷ `(activeMs / 60000)` |
| 3 | `dot-snapshot-net` | higher | potency/min | `Σ tickPotency × [15·M_new - n·M_old - (15 - n)] / M_new` ÷ `(activeMs / 60000)`，`n = TicksLeft(oldRem)` |
| 3 | `dot-casts` | report | count | 烈毒咬箭 / 狂风蚀箭 / 伶牙俐齿施放数（`detail` 附自身爆发内次数） |
| 4 | `refulgent-proc-waste` | lower | count | `overwrote + dropped`（见细则） |
| 4 | `aoe-choice` | lower | count | `hostileCount >= 2` 且百首龙牙箭就绪时打爆发射击/辉煌箭次数 |
| 4 | `resource-waste` | report | count | 绝峰箭 `<80` 魂 + 完美音调 `<2` 诗心（附 0/1/2/3 分桶）+ 纷乱箭未接续 |
| 4 | `wasted-burst-ms` | lower | ms | 爆发 buff 落免疫窗毫秒（episode ledger） |
| 5 | `control-violations` | lower | count | 违反外部控制提交次数（episode ledger） |
| 5 | `control-blocked-gcds` | lower | count | 被禁用类别本应出手次数（`untested`） |
| 审计 | `action-potency` | report | potency | trace 成功提交按 `BardActions.Of(action).BasePotency` 累加（表外计 `unknown`） |

### 口径细则

- **交叠窗**：`raging > 0 ∧ battleVoice > 0 ∧ radiantFinale > 0` 极大连续帧段 `[start, end)`。9 项期望：`blast-arrow`/`iron-jaws`/`apex-arrow`/`resonant-arrow`/`radiant-encore`/`empyreal-arrow`/`sidewinder`/`barrage` 各 1，`heartbreak-shot+rain-of-death` 3；开场（`startMs <= 60_000`）减 `apex-arrow`/`blast-arrow` 各 1；收尾（`durationMs - startMs <= 20_000`）减 `barrage`/`iron-jaws`/`empyreal-arrow`/`sidewinder`/`resonant-arrow`/`radiant-encore` 各 1（下限 0）。
- **空转与首发**：自由 4（九天/侧风/碎心/死亡箭雨）、对齐 7（猛者/战斗之声/光明神/纷乱/三首歌）；`blockedActions` 位图跳过。空转按 `charges == maxCharges && recastMs > 0` 积分；`activeMs <= 0` 按分指标为 `not-applicable`。首发上限（ms）：猛者 `2500`、九天 `4000`、战斗之声/光明神 `7500`、纷乱/侧风 `12000`。
- **DoT / Proc / 纷乱箭**：DoT 刷新判 `current > previous > 0 && current >= 44_000`；`refulgent-proc-waste` 的 `overwrote` 仅计授予鹰眼（`ProcPermille > 0`）的非辉煌箭 GCD 在前帧已有 `HasHawksEye` 次数，`dropped` 计 `HasHawksEye` 转假且 `[fromMs, toMs]` 无辉煌箭次数；纷乱箭 `10_000 ms` 内下一 GCD 须为辉煌箭/影噬箭/爆破箭（距战末 `< 10_000 ms` 无后续不判浪费）。

## 参考侧输入与汇总（`eval kpi-reference`）

- **定位与重建**：递归扫 `<reportCode>/f<fightId>`，遍历 `meta.bardActorId` 与 `actors.json` 中 `subType == "Bard"`，校验 `(floor((ts - startTime)/100), ability.guid)` 命中率 `>= 0.99`（缺缓存/零 cast/不匹配/非击杀/死亡/无映射 GCD/间隔 `< 10` 记 `skipped[]`）。100 ms 网格（末帧 `DurationMs`）；被迫空转 = 无 boss 可选中且零 GCD；爆发三 buff 按 `median(apply - cast)`（`|lag| <= 1500`，样本 `< 3` 取 0）平移；DoT 剩余仅跟主目标且段尾不夹断，快照倍率取跳伤 `multiplier` 中位数（缺省 `1.0`）；GCD 复唱取跨帧间隔（`[1500, 3500]`，回落中位数夹 `[1800, 2800]`）；充能静态重放，0 层到达重臂并记 `castReplayDropped`。
- **8 项掩码与汇总**：`BardReferenceKpiMasks` 将 `abc-uptime`/`aoe-choice`/`burst-overlap-gcds`/`control-violations`/`party-align-share`/`refulgent-proc-waste`/`resource-waste`/`wasted-burst-ms` 原地置 `untested`（不改 `formulaHash`，移出 `perAction`），参考侧共 **14 项 `measured`**。逐份落 `<dataRoot>/<set>/kpi-<code>-f<fight>.json`（`tag = "a5-<set>"`）；汇总（`brd-kpi-reference-summary`，`version = 2`）含 `schema`/`version`/`formulaVersion`/`formulaHash`/`resolutionMs`/`sets[]`（每集 `name`/`parses`/`considered`/`measured`/`missing`/`skipped[]`/`metrics[]`/`perAction[]`），统计量 6 位取整，`p10`/`p90` 为 nearest-rank，`values[]` 为升序逐份 `measured` 值。

## 未测与近似

`BardKpiReport.Validate()` 强校验 `value != null ⇔ status == "measured"`，未测严禁补 `0`。

- **双侧 `untested`**：`muse-gcds` 与 `burst-overlap-gcds.muse-adjustment`（未暴露 Army's Muse 1932）；`control-blocked-gcds`（缺反事实通道）；`idle-aligned.threshold`（无参考兜底未实现）。
- **参考侧 `untested` / `approximate`**：上节 8 项掩码；4 条近似写入 `sampling.approximate`（局部 GCD 复唱、静态充能、debuff 区间剩余、无 boss 可选中被迫空转）。
- **多目标 DoT 刷新（`approximate`）**：帧行仅带当前目标剩余，切目标抬升会计为刷新。

## JSON 形状

`BardKpiJson.Build` 输出确定性 camelCase JSON（无墙钟/路径/随机，全精度浮点）：

| 层级 | 字段 |
|---|---|
| 顶层 | `schemaVersion: 4`、`formulaVersion: "brd-kpi-v2"`、`formulaHash`、`tag`、`policy{scheduleHash, profileHash, songCutWeaveLeadMs: 800, burstStepSkipGraceMs: 5000}`、`episodes[]` |
| `episodes[]` | `scenario`、`schedule`、`durationMs`、`activeMs`、`forcedIdleMs`、`invulnerableMs`、`sampling{resolutionMs: 100, frames, truncated, gapCount, maxGapMs, approximate[]}`、`metrics[]`、`perAction[]`、`windows[]`、`untested[]` |
| `metrics[]` / `perAction[]` | `{id, status("measured"\|"untested"\|"not-applicable"), value, unit, detail}`；`{metric, action, value, unit}`（父指标：`idle-*`/`cd-skill-coverage`/`first-use-offset`/`dot-*`/`resource-waste`/`action-potency`） |
| `windows[]` / `untested[]` | `{kind: "burst-overlap", startMs, endMs, opening, rushed, gcds, expectedGcds: 7, actions{}}`（键 ordinal 升序）；`{id, reason}`（含无独立行条目） |

## 读数怎么用

- **门禁（`BardKpiGate`）**：加载 `--thresholds=<path>` 或自动发现 `acr/config/thresholds-*.json`（须恰好 1 份，否则退 `2`）。同名副本按相对门槛判定（`higher` 界 `ci95Low`，`lower` 界 `ci95High`）：`pass`（不劣于 `R`）、`below-mean`（劣于 `R` 但在 95% CI 内，`within-ci`）、`regression`（超出 95% CI，或无 CI 劣于 `R` 记 `ci-null`，或硬项未过；`--fail-on-regression` 退 `1`）、`skip`（`judge = none`/`per-action` 父行/非 `measured`/`direction = report`/`dot-blocked`）、`missing`（有效门槛行报告缺行）、`no-reference`（合成场景）。
- **硬项（`judge = "hard"`，全场景生效）**：`control-violations <= 0`、`dot-uptime >= 0.95`（`DotBlocked` 记 `skip`）。`BardThresholdsJudge` 将 24 条代理 KPI 及逐动作行的 `judge` 均设为 `"none"`，仅硬项触发回归判红。
- **偏差审计（`BardKpiDeviationAudit`）**：对 `judge != "none"` 且 `r != 0` 的双侧读数计算 `(ours - r) / r × 100%`；无论高低，`|dev| > 5%` 须在 `acr/config/kpi-deviation-ledger.json` 登记 `(fight, metric, verdict, note)`，否则 `eval kpi` 退 `2`（`--audit-warn` 降级仅提示）。
- **跨侧边界**：`heartbreak-shot`/`rain-of-death` 共用复唱组 9 且受诗心减 `7500 ms`，参考侧静态独立重放不可直比；单体副本 `idle-free` 受不施放的 `rain-of-death` 主导须看 `perAction`；`*-align-share` 为集中度非覆盖率，须连同 `casts` 与绝对值判读。
