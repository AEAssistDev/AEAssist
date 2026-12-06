# 事件级保真度契约（brd-fidelity-v2）

定义日志重放保真度的测量口径、双门判定（回归棘轮 `gate` 与严格认证 `certification`）、机读 schema（`brd-fidelity-v2`、`brd-fidelity-summary-v1`、`brd-fidelity-cast-ledger-v1`）与 CLI。

实现：`acr/tools/AEAssist4.BardAI.Trainer/Facts/`（`FidelityCommand.cs`、`FidelityFightRunner.cs`、`FidelityCertificationBuilder.cs`、`FidelityThresholds.cs`、`FidelityLogData.cs`、`FidelityLogEvents.cs`、`DirectWorldReplay.cs`）；`acr/tools/AEAssist4.CombatRoutine.Training/`（`FidelityProfile.cs`、`FidelityMeasurement.cs`、`FidelityStrictMatcher.cs`、`FidelityCertification.cs`、`FidelityCastLedger.cs`）；测试 `acr/test/AEAssist4.CombatRoutine.Fidelity/`。

## CLI 与产物

```powershell
# 全量三副本（lindwurm / m1s / m2s）+ summary.json
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --all --generated-on=YYYY-MM-DD

# 单副本 + JSONL 行级 cast 对账表
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity `
  --set=reference-101 --fight=m1s --generated-on=YYYY-MM-DD `
  --cast-ledger=artifacts/reports/fidelity/m1s-cast-ledger.jsonl
```

| 选项 / 环境变量 | 说明 |
|---|---|
| `--all` | 跑 `reference`→`lindwurm`、`reference-101`→`m1s`、`reference-102`→`m2s`，写各副本报告与 `summary.json`；禁与 `--set`/`--fight`/`--out`/`--cast-ledger` 联用 |
| `--set=<dir>` / `--fight=<id>` | 单集运行（默认 `--set=reference`） |
| `--generated-on=YYYY-MM-DD` | 必填，写入 `generatedOn`（不读系统时钟） |
| `--thresholds=<path>` | 阈值文件（默认 `acr/config/fidelity-thresholds.json`） |
| `--out=<path>` | 单副本报告路径（默认 `artifacts/reports/fidelity/<fight>.json`） |
| `--cast-ledger=<path>` | 单副本输出 `brd-fidelity-cast-ledger-v1` JSONL 对账表 |
| `--report-only` | 仅报读数（`gate = "off"`，所有 `passed = null`） |
| `SECOND_TARGET=0` / `ADD_TARGET=0` | 环境变量；关闭第二 Boss 或小怪落点（默认开启） |

退出码：`0` 通过（或 `--report-only`）；`1` 棘轮未过；`2` 参数/数据/阈值/守恒校验失败。同输入重复运行逐字节一致。

## 重放臂与职业配置（`FidelityProfile`）

- **规范臂（canonical）**：`ProcScriptDeriver` 派生 proc 脚本（有因果 grant 走 `DeriveFromGrants` + `DeriveHawksEyePerAction`，否则 `Derive` + `AlignProcScript` 最多 3 轮对齐），`DirectWorldReplay.Run` 以 `StepMs = 20` 推进并 `TryUseAction`，世界队列接受上限 `RequeueLimitMs = 500`。**直放臂（direct）**不注 proc 脚本，仅归因。
- **实体落点（`TrainingWorld`）**：友方 `1`（`PartyMemberObjectId`）、主目标 `7`（`MainTargetObjectId`）、第二 Boss `8`（`SecondaryTargetObjectId`）、小怪 `[9, 10, 11]`（`AddTargetObjectIds`，按单场 DoT 窗口数取前 3 小怪 actor）。
- **诗人 `FidelityProfile`（`FidelityProfileBootstrap`）**：
  - `DotStatuses = [1200, 1201]`；`AutoAttackActionIds = [8]`；`CastLedgerSchema = "brd-fidelity-cast-ledger-v1"`。
  - `CertifiedBuffStatuses`：自 `BardActionTable.BardDefaults` 推导所有 `Side == Self` 状态（`125, 128, 141, 2216, 2217, 2218, 2692, 2964, 3861, 3862, 3863`）。
  - `ExcludedBuffStatuses = [49]`（道具状态，重放不投递，显式写入认证 `detail`）。
  - `DiagnosticOnlyBuffStatuses = [2216, 2217, 2218]`（三首歌；多余世界区间同步计 `semantic`，不进 `buff` 门）。
  - `DeliberatelyExcludedActionIds`：`BardActions.DeliberatelyExcludedActionIds`（`112, 7551, 7553, 7554, 7557`；重放记 `skipped`，留在 cast 分母）。

## 测量口径与分类规则

### Cast（棘轮 vs 严格认证）

世界已接受尝试均以 cast 请求边 `SubmittedAtMs - QueuedMs` 对齐（剔除队列等待）。

| 维度 | 棘轮（`FidelityMeasurement.MatchCasts`） | 严格认证（`FidelityStrictMatcher.Match`） |
|---|---|---|
| 匹配键 / 容差 | `(actionId, lane)`，±`100 ms` 一对一贪心 | `(actionId, lane, targetId)`，±`100 ms` 一对一贪心；`MatchWithOffset` 仅允单一全局偏移 |
| 分母与排除 | 全部已映射 GCD+oGCD（含 `skipped`） | 已映射 `gcd`/`ogcd`；非 `gcd`/`ogcd` 或未映射进 `excluded`；`target: none` 按世界规则补目标留在双侧分母 |
| 比率与守恒 | `rate = matched / total`（拆 `gcd`/`ogcd`） | `recall = matched/logTotal`、`precision = matched/worldTotal`、`missRate = (logMiss+worldMiss)/(logTotal+worldTotal)`；`matched + unmatchedLog == logTotal` 且 `matched + unmatchedWorld == worldTotal` |

### DoT 窗口与多余跳

- **窗口（`FidelityLogEvents`）**：诗人 `applydebuff`/`refreshdebuff`（`1200`/`1201`）在 `(statusId, targetId)` 开窗，在同状态同目标下一次施加/刷新、`removedebuff`、战斗结束三者最早处收口。
- **判定（`MeasureDotWindows`）**：`logTicks == 0` 排除出分母并记 `emptyWindows`。有效窗按 `DotTickWindowMs = 100` 一对一贪心配对，令 `delta = worldTicks - logTicks`：通过条件 `|delta| <= 1 && matchedTicks >= max(0, logTicks - 1)`；失败互斥归因 `delta < -1` → `coverageShortfall`、`delta > 1` → `coverageExcess`、余 → `timing`。
- **双范围**：`dot`（门与 `dot-windows-main-target`）仅计主目标，其余计 `dot.offTarget`（拆 `otherBoss*`/`adds*`）与 `dot.coverage`；`dot.allTargets`（认证 `dot-all-targets`）计主目标 + 第二 Boss + 最多 3 小怪落点。二级诊断 `dot.globalRecall` 为主目标跳按 `(statusId, ±100 ms)` 全局一对一贪心。
- **多余跳（`dotExtraTicks`，`AttributeExtraTicks`）**：世界跳先与日志跳 `(statusId, ±100 ms)` 配对；未配对且落在任一日志窗内的计 `insideWindow`（不进 `total`）；窗外跳构成 `total`，按互斥优先级 **`targetDead > inUntargetable > afterLogRemoval > unclassified`** 分桶，四桶之和等于 `total`。

### Buff、直伤映射、Proc 因果与 Damage

- **Buff（`MatchAnchoredBuffIntervals`）**：`applybuff`/`refreshbuff` 开段，`removebuff` 或战末关段（刷新不切段）。起边锚点仅认包级证据（`packetID → cast.AtMs`），缺省记 `unanchored`。匹配（`BuffWindowMs = 300`）：`|worldStart - anchor| <= 300` 且 `min(|worldDur - logDur|, |worldEnd - logEnd|) <= 300`。未配对起边在窗内记 `durationMismatch`，否则 `missing`；未用世界区间记 `extra`（`DiagnosticOnlyBuffStatuses` 同步计 `semantic`）。棘轮 `buff` 门仅判 `141`；三首歌列 `buff.diagnostics`；原始起止偏差列 `buff.rawDiagnostic`。
- **直伤（`MatchDamage`）**：DoT 伤害（`guid >= 1_000_000`）分流；自动攻击（`guid = 8`）与表外动作进 `Unmapped`。同非零 `packetID` 的 AoE 命中折为 1 次发动（取最早时刻，`packetID == 0` 不折；折前行数为 `TargetHits`）。向前 `DamageAnchorMs = 2000` 找同 `actionId` 最近 `cast` 作锚，与世界直伤按 `(actionId, ±100 ms)`（`DamageWindowMs = 100`）一对一配对。
- **Proc 因果（`FidelityProcAttribution`）**：双路对账（`packetID → cast` 与 `extraAbility.guid`）分 `PacketExact`、`SingleEvidence`、`Ambiguous`、`Unmatched`；仅前两档生成 grant，全量记 `casts.procGrants`。
- **Damage 离散度**：每份 parse `DamageDealt / (aDPS * duration)` 跨 parse 离散度 `(max - min) / mean`；`ADps == 0` 记 `unmeasured`。`threshold = 0.5`，`gated = false`，`passed = null`。

### 控制组（`controls`）

`identity`（规范臂接受序列回放：`cast >= 0.99 && dot >= 0.99`）、`shift300`（日志施法 `+300 ms`：`cast < thresholds.cast`）、`dotShift400`（世界跳 `+400 ms`：`dot < thresholds.dot`）、`dotShift50`（世界跳 `+50 ms`：`dot >= 0.99`）。`--report-only` 时 `passed = null`。

## 双门体系

### 回归棘轮（`gate`）

阈值文件 `acr/config/fidelity-thresholds.json`（schema `brd-fidelity-thresholds-v1`）只读严校：顶层仅允 `schema`/`version`/`generatedOn`/`fights`，副本仅允 `lindwurm`/`m1s`/`m2s`，每副本必含 `cast`/`dot`/`buff` 且值在 `(0, 1]`，否则退出 `2`。

| 副本 | `cast` | `dot` | `buff`（141） |
|---|---:|---:|---:|
| `lindwurm` | `0.829` | `0.66` | `0.782` |
| `m1s` | `0.848` | `0.83` | `0.87` |
| `m2s` | `0.785` | `0.684` | `0.735` |

三项均 `n > 0 && rate >= threshold` → `gate = "pass"`，否则 `"fail"`。重定规则：`threshold = floor(measured - 2.0 pp, 0.1 %)` 夹 `[0.60, 0.99]`，`compliant = value <= measured - 0.02 + 1e-9`（`initial`：`cast=0.99`、`dot=0.95`、`buff=0.95`）；`recalibration.status`：`!compliant` → `"invalid"`，`value < initial` → `"recalibrated"`，否则 `"frozen-above-rule"`。

### 严格认证（`certification`）

独立于 `gate`。固定目标：`CastTarget = 0.99`、`DotTarget = 0.95`、`BuffTarget = 0.95`、`CriticalTarget = 1.00`。四态：`PASS`（`denominator > 0 && measured + 1e-9 >= target`）、`FAIL`、`UNTESTED`（`denominator <= 0`，`measured = null`）、`NOT-APPLICABLE`（结构不存在且写原因，`measured = null`）。`verdict` 优先级 `untested > fail > pass`；`certifies = (items.Count > 0 && 无 UNTESTED/FAIL)`。

| 序 | `key` | `target` | 分子 / 分母来源 |
|---:|---|---:|---|
| 1 | `cast-recall` | `0.99` | `strict.matched / strict.logTotal` |
| 2 | `cast-precision` | `0.99` | `strict.matched / strict.worldTotal` |
| 3 | `dot-windows-main-target` | `0.95` | `dot.passed / dot.windows` |
| 4 | `dot-all-targets` | `0.95` | `dotAll.passed / dotAll.windows`（分母 0 且 `offTarget == 0` → `NOT-APPLICABLE`，否则 `UNTESTED`） |
| 5 | `buff-battle-voice` | `0.95` | 状态 `141` `matched / anchored` |
| 6 | `key-buffs-beyond-141` | `0.95` | `CertifiedBuffStatuses \ {141}` 合计 `matched / anchored`（`detail` 逐状态列读数并点名 `ExcludedBuffStatuses`） |
| 7 | `critical-mapping` | `1.00` | `damage.matched / damage.logTotal`（按发动数；`detail` 列未映射与自动攻击） |
| 8 | `time-offset-policy` | `0.99` | 无 calibration 偏移，仅 `t = 0` 对齐，恒 `NOT-APPLICABLE` |

## 机读产物 Schema

### 单副本报告（`brd-fidelity-v2`）

| 顶层字段 | 关键子字段 |
|---|---|
| 元数据 | `schema`（`"brd-fidelity-v2"`）、`fight`、`set`、`generatedOn`、`mode`、`reportOnly`、`gate`（`"off"\|"pass"\|"fail"`） |
| `definitions` | `cast`/`strictCast`/`directArm`/`dotWindow`/`dotScope`/`dotOffTarget`/`dotGlobalRecall`/`dotShift400`/`dotShift50`/`buff`/`damage`/`identity`/`shift300`/`gcd` |
| `thresholds` | `schema`/`version`/`generatedOn`/`source`/`hash`；`cast`/`dot`/`buff`（`value`/`initial`/`measured`/`n`/`passed`/`recalibration{status,compliant,rule,metric,initial,measured,threshold,margin}`）；`damageSpread`（`gated:false`/`passed:null`） |
| `casts` | `n`/`skipped`/`note`、`canonical`/`direct`（`matched`/`n`/`rate`/`gcd`/`ogcd`）、`strict`（`matched`/`logTotal`/`worldTotal`/`recall`/`precision`/`missRate`/`unmatchedLog`/`unmatchedWorld`/`excluded`）、`procGrants`（`total`/`causal`/`packetExact`/`singleEvidence`/`ambiguous`/`unmatched`/`unattributedShare`/`note`） |
| `dot` | `n`/`emptyWindows`/`passedWindows`/`passed`/`rate`/`scope`/`coverage`/`failures{coverageShortfall,coverageExcess,timing}`/`tickCountDelta[]`/`logTicks`/`worldTicks`/`worldTickRatio`/`globalRecall`/`globalMatched`/`applies`/`excess`/`offTarget`/`allTargets`/`perStatus[]` |
| `buff` | `statusId:141`/`n`/`matched`/`rate`/`unanchored`/`startDeltaP50Ms`/`P90Ms`/`endDeltaP50Ms`/`P90Ms`/`missing`/`durationMismatch`/`extra`/`semantic`/`perStatus[]`/`rawDiagnostic`/`diagnostics{statuses[],coverage}`/`unmodelled[]` |
| `dotExtraTicks` | `total`/`insideWindow`/`inUntargetable`/`targetDead`/`afterLogRemoval`/`unclassified`/`byTarget[]`/`byStatus[]`/`note` |
| `damage` / `controls` | `damage{threshold,canonical,direct,note}`；`controls{identity,shift300,dotShift400,dotShift50}` |
| `parses[]` / 其他 | 逐份 `report`/`fight`/`n`/`cast`/`direct`/`strict`/`dot`/`buffAnchored`/`buffRaw`/`damage`/`events`；`reasons[]`、`blockedByHarness[]`、`untested[]`、`certification{verdict,certifies,note,items[]}` |

### 汇总（`brd-fidelity-summary-v1`）与行级对账表（`brd-fidelity-cast-ledger-v1`）

- **`summary.json`**：`schema`、`generatedOn`、`mode`、`reportOnly`、`gate`、`passed`、`thresholds{schema,version,generatedOn,source,hash}`、`fights[]`（`fight`/`set`/`parses`/`cast`/`strict`/`dot`/`buff`/`songs`/`damage`/`controls`/`passed`/`gate`/`certification`/`report`）。
- **JSONL 对账表（`--cast-ledger`）**：
  - 首行 `kind = "header"`：`schema`、`fight`、`set`、`parses`、`counts{matched,unmatchedLog,unmatchedWorld,excluded,logTotal,worldTotal}`、`conservation{logBalances,worldBalances,excludedBalances}`（写出前校验守恒，违背退出 `2`）。
  - 数据行 `kind = "row"`（`FidelityCastLedgerRow`）：`report`/`fightId`/`bardActorId`/`outcome`（`matched`/`unmatchedLog`/`unmatchedWorld`/`excluded`）/`lane`/`actionId`/`logAtMs`/`logIndex`/`worldAcceptedAtMs`/`worldIndex`/`worldRequestedAtMs`/`worldQueuedMs`/`worldTargetObjectId`/`logTargetActorId`/`logPacketId`/`logLine`/`deltaMs`/`reason`；按时刻排序（`unmatchedWorld` 取 `worldAcceptedAtMs`，余取 `logAtMs`）。
  - `unmatchedLog` 原因互斥优先级：① 重放 `skipped`（区分 `DeliberatelyExcludedActionIds` 与动作表缺失）→ ② 排队至战末未放出（`StrandedQueueReason`）→ ③ 同目标世界拒绝 → ④ 窗内执行被他行占用 → ⑤ 窗外已接受执行 → ⑥ 投递至他目标 → ⑦ 重放未调度。
