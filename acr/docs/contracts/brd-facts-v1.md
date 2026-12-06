# 职业事实契约（brd-facts-v1）

定义诗人动作、状态与量谱事实的机读 JSON 契约（`schema = "brd-facts-v1"`，`version = 1`），以及 `facts-export` 与 `AEAssist4.JobFacts.Codegen` 的导出、生成与校验口径。

## 职业包现状与产物路径

ACR 半边包含 4 个职业包：`AEAssist4.JobPack.Bard`、`AEAssist4.JobPack.Machinist`、`AEAssist4.JobPack.WhiteMage`、`AEAssist4.JobPack.Warrior`。当前 `brd-facts-v1` 导出与代码生成覆盖诗人职业包：

| 角色 | 路径 / 实现 |
|---|---|
| 导出源 | `BardActionTable.BardDefaults`、`BardGaugeFacts`（`acr/src/AEAssist4.JobPack.Bard/`） |
| 导出命令 | `acr/tools/AEAssist4.BardAI.Trainer/Facts/FactsExportCommand.cs`（`facts-export`） |
| 导出产物 | `artifacts/codegen/facts.json`（默认） |
| 代码生成器 | `acr/tools/AEAssist4.JobFacts.Codegen/`（仅依赖 BCL，不引用业务程序集） |
| 生成物 | `acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`（`GeneratedFacts`） |
| 门禁常量出口 | `acr/src/AEAssist4.JobPack.Bard/BardJobFacts.cs`（11 个 `const` 均指向 `GeneratedFacts`） |

以下 6 张缩放/修正表保留在 `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs`，不进入 `facts.json`：
`BardPotencyScalings`、`BardLinearPotencyScalings`、`BardHitScalings`、`BardDamageModifiers`、`BardRateModifiers`、`BardGaugeRules`。

## JSON 结构

顶层字段（`FactsDocument`，camelCase）：

| 字段 | 类型 | 说明 |
|---|---|---|
| `schema` | `string` | 恒为 `"brd-facts-v1"` |
| `version` | `int` | 恒为 `1` |
| `gameVersion` | `string` | 当前为 `"7.5"` |
| `factsHash` | `string` | 64 位小写 SHA-256 十六进制 |
| `actions[]` | `FactsAction[]` | 全动作表 |
| `statuses[]` | `FactsStatus[]` | 按 `statusId` 升序去重的状态全局表 |
| `gauge` | `FactsGauge` | 诗人量谱常量 |
| `evidence[]` | `FactsEvidence[]` | `{ area, kind, reference, samples }` 溯源记录 |

### `actions[]`

| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | `uint` | 动作 ID |
| `canonicalId` | `uint` | 规范动作 ID（0 = 自身） |
| `key` | `string` | 动作键（如 `heavy-shot`；未登记为 `action-{id}`） |
| `kind` | `string` | `"gcd"` / `"ogcd"` / `"item"` / `"potion"` |
| `potency` | `float` | 基础单发威力 |
| `recastMs` | `float` | 单层基础复唱（毫秒） |
| `charges` | `int` | 满充能层数（无充能为 1） |
| `rangeYalms` | `float` | 射程（雅尔姆） |
| `resourceCost` | `uint` | 资源消耗 |
| `replacementInto` | `uint` | 单步替换目标 ID（0 = 不替换） |
| `replacementMinLevel` | `int` | 替换生效最低等级（0 = 无条件） |
| `castMs` | `long` | 咏唱时长（瞬发为 0） |
| `animationLockMs` | `float` | 动画锁（毫秒） |
| `recastGroup` | `int` | 复唱组下标（可空值导出为 `-1`） |
| `level` | `int` | 习得等级 |
| `preconditions[]` | `FactsCondition[]` | `{ kind, statusId, field, value }` |
| `appliedStatuses[]` | `FactsAppliedStatus[]` | `{ statusId, durationMs, stacks, canDispel, potencyPerTick, tickIntervalMs, procPermille, side, stacksFromGauge, refreshOnly, proc, condition? }` |
| `gaugeEffects[]` | `FactsGaugeEffect[]` | `{ kind, field, value, delta, durationMs, condition? }` |
| `consumedStatuses[]` | `uint[]` | 成功时移除的自身状态 ID |
| `consumeOnlyFirstAvailableStatus` | `bool` | 是否仅消耗首个命中的自身状态 |

### `statuses[]`

字段：`id`、`key`、`durationMs`、`potencyPerTick`、`tickIntervalMs`。由 `actions[].appliedStatuses[]` 按 `statusId` 升序收集去重。

### `gauge`

| 字段 | 类型 | 说明 |
|---|---|---|
| `songDurationMs` / `songCycleMs` | `long` | 战歌自然时长（45000）/ 复唱周期（120000） |
| `dotTickMs` / `dotDurationMs` | `long` | DoT 跳伤间隔（3000）/ 时长（45000） |
| `soulVoiceMax` | `int` | 灵魂之声上限（100） |
| `repertoireMax` | `object` | `{ magesBallad: 0, armysPaeon: 4, wanderersMinuet: 3 }` |
| `songProcPerTick` | `double` | `BardGaugeFacts.ProcPermille / 1000.0`（0.8） |
| `songProcIntervalMs` | `long` | 战歌诗心判定周期（毫秒，缺省哨兵 `-1`） |
| `procCycleLength` / `procSuccessesPerCycle` | `int` | 节拍元数据（缺省哨兵 `-1`） |
| `soulVoicePerRepertoire` | `int` | 每次诗心增加的灵魂之声 |
| `museDurationMs` / `museMaxStacks` / `museSpeedPercentByStack` | `long` / `int` / `int[]` | 军神的加护时长、最大层数、各层整数加速百分数 |
| `ethosDurationMs` | `long` | 军神的遗志持续时长 |
| `balladRecastGroup` / `balladRecastReductionMs` | `int` / `long` | 贤者歌诗心提前的复唱组与缩减毫秒数（7500） |

### 字符串词汇表（大小写敏感）

| 字段 | 合法值 |
|---|---|
| `actions[].kind` | `gcd` / `ogcd` / `item` / `potion` |
| `appliedStatuses[].side` | `target` / `self` |
| `appliedStatuses[].proc` | `none` / `hawks-eye` |
| `condition.kind` | `owns-status` / `owns-any-status` / `owns-status-with-stacks` / `gauge-at-least` / `gauge-equals` / `gauge-not-equals` |
| `field` / `stacksFromGauge` | `none` / `active-song` / `soul-voice` / `repertoire` / `song-remaining-ms` / `coda-count` |
| `gaugeEffects[].kind` | `set` / `add` / `clear-codas` |

## `factsHash` 与 `tableHash`

- **`factsHash`**：对 `FactsPayload(actions, statuses, gauge)` 按紧凑 camelCase JSON（`WriteIndented = false`，`DefaultIgnoreCondition = WhenWritingNull`）做 UTF-8 SHA-256 小写十六进制。不包含 `schema`、`version`、`gameVersion`、`factsHash`、`evidence`；包含 `gauge`。
- **`tableHash`**：`MechanicsProfileHash.Compute(BardActionTable.BardDefaults)`，仅覆盖动作表（不含 `statuses[]` 与 `gauge`）。两者职责独立，不可互推。

## CLI 与退出码

```powershell
# 导出或校验 facts.json
dotnet run --project acr/tools/AEAssist4.BardAI.Trainer -- facts-export --out=artifacts/codegen/facts.json
dotnet run --project acr/tools/AEAssist4.BardAI.Trainer -- facts-export --verify --out=artifacts/codegen/facts.json

# 生成或逐字节校验 Facts.g.cs（默认路径即下列参数）
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --generate `
  --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --verify `
  --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
```

- `JobFacts.Codegen` 仅输出无 BOM UTF-8、**纯 LF (`\n`)** 换行；`--verify` 读取目标文件时归一化 `\r\n` 为 `\n` 后逐行比对。
- `JobFacts.Codegen` 退出码：`0` = 成功/一致；`1` = 生成物缺失或过期（打印首个差异行号）；`2` = 参数非法、输入文件缺失或 JSON 解析失败。
- `Facts.g.cs` 生成 `AEAssist4.JobPack.Bard.GeneratedFacts`（11 个 `const`、`FactsHash`、`Actions[]`、`Statuses[]`、`Gauge` 及中性 record）。

## 附录：DoT 全局时钟复核报告（`brd-facts-dot-clock-v1`）

命令：`dotnet run --project acr/tools/AEAssist4.CombatRoutine.DataPipeline -- data facts [--corpus=artifacts/fflogs] [--report=artifacts/reports/data/facts-dot-clock.json] [--fight=<id>]`

实现：`acr/tools/AEAssist4.CombatRoutine.DataPipeline/Facts/`（`FactsDotClockCommand`、`FactsDotClockAnalyzer`、`FactsDotClockReport`）。只读 FFLogs v2 缓存事件（`applydebuff` / `refreshdebuff` / `removedebuff` / `damage`，排除 `calculateddamage`），检验 Caustic Bite (`1200`) 与 Stormbite (`1201`) 的跳伤时刻对齐。

- 报告字段：`schema` (`"brd-facts-dot-clock-v1"`), `version` (`1`), `corpus`, `parses`, `applications`, `skippedParses[]`, `statuses[]`, `segments[]`, `tickCountHistogram`, `firstTickDelayHistogram`, `uniqueTickTimestamps`, `sharedTickTimestamps`, `sharedTickRatio`, `firstTickDelayDistinct`, `counterexamples[]`, `conclusion`, `conclusionBasis`。
- 判定规则：`conclusion = "global-clock"` 当且仅当 `sharedTickRatio >= 0.90` 且 `firstTickDelayDistinct >= 2` 且 `min(firstTickDelayMs) <= 2800`；否则 `"inconclusive"`。反例类型：`first-tick-later-than-3000ms`、`more-than-15-ticks`。
- 确定性：按 parse 并行读取、主线程按 `(report, fight, target, status, startMs)` 排序汇总，输出不含墙钟与绝对路径。
