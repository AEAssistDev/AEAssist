# 轨迹契约（trajectory v1）

单次 seeded episode 的机读记录，输出为 JSONL（每行一个 JSON 对象，camelCase，固定键集，不可得字段写 `null`）。只描述执行事实，不参与决策。

实现位置：
- 通用数据结构与统计：`acr/tools/AEAssist4.CombatRoutine.Training/Host/`（`EpisodeSplit`、`EpisodeSplits`、`EpisodeTraceRecord`、`EpisodeTraceWriter`、`PairedStats`）
- 诗人运行入口与场景派发：`acr/tools/AEAssist4.BardAI.Trainer/Episode/`（`EpisodeRunOptions`、`EpisodeSuite`、`TrainingPerturbation`）与 `Commands/EpisodeCommands.cs`

## 输入（`EpisodeRunOptions`）

| 字段 | 说明 |
|---|---|
| `Seed` | 确定性场景变体 ID（非随机数）；由 `EpisodeScenarios.ForSeed(seed, durationMs)` 确定场景与时间轴 |
| `Split` | `Train` / `Validation` / `Sealed` / `Stress`，必须与 `EpisodeSplits.Of(seed)` 一致，否则抛 `ArgumentException` |
| `Episode` | `EpisodeOptions`（推演时长、步长、起手方案、可选 `PerturbSeed` 等） |
| `TracePath` | 可选单场轨迹路径；覆盖写（`append: false`），一文件对应一场 |

## 种子分区（`EpisodeSplits`）

| split | 区间 `[From, ToExclusive)` | 用途 | `IsTuningAllowed` |
|---|---|---|---|
| `train` | `0`–`10000` | 训练/搜索 | `true` |
| `validation` | `10000`–`11000` | 超参/方案选择 | `true` |
| `sealed` | `20000`–`22000` | 留出评测 | `false` |
| `stress` | `30000`–`31000` | 长战斗/极端窗口报告 | `false` |

落在空档区间（`11000–19999`、`22000–29999`、`< 0` 或 `≥ 31000`）的 seed 直接抛 `ArgumentOutOfRangeException`。

## JSONL 字段（`EpisodeTraceRecord`）

每条记录键集固定（`DefaultIgnoreCondition.Never`）：

| 字段 | 类型 | 赋值规则 |
|---|---|---|
| `episodeId` | `string` | 恒有值，格式 `{split}:{seed}`（如 `validation:10002`） |
| `profileHash` | `string` | 恒有值，`MechanicsProfileHash.Compute(BardActionTable.BardDefaults)` |
| `policy` | `string` | 恒为 `"ai"`（`run` 子命令拒绝 `--rotation=handwritten`） |
| `scenario` | `string` | 恒有值，场景短名（如 `seed10002`） |
| `seed` | `int` | 恒有值 |
| `split` | `string` | 恒有值，小写分区名 |
| `atMs` | `long?` | `start` 行为 `null`；`action` 行为提交时刻；`end` 行为 `DurationMs` |
| `event` | `string` | `"start"` / `"action"` / `"end"` |
| `action` | `uint?` | 仅 `action` 行为动作 ID，其余 `null` |
| `window` | `string?` | 仅 `action` 行为 `"gcd"` 或 `"ogcd"`，其余 `null` |
| `resources` | `string?` | 仅 `end` 行为 `"gcd={GcdSubmissions};ogcd={OgcdSubmissions}"`，其余 `null` |
| `damage` | `double?` | 仅 `end` 行为 `ExpectedDamage`，其余 `null` |
| `pending` | `int?` | 保留字段，当前恒 `null` |

文件首行恒为 `start`，末行恒为 `end`，中间为每次成功提交对应的 `action` 行。

## 不变量

1. **确定性**：相同 `(seed, policy, EpisodeOptions)` 两次运行逐位一致（`EpisodeRunnerTests.TheSameSeedRunsBitIdentical`）。
2. **留出隔离**：`EpisodeSuite.RunRange(..., tuning: true)` 拒绝 `sealed` 与 `stress`。
3. **单文件单场**：多 seed 运行（`to - from > 1`）拒绝指定单文件 `TracePath` / `--trace-jsonl`；`EpisodeTraceWriter` 采用覆盖写。
4. **扰动隔离**：`EpisodeOptions.PerturbSeed` 默认 `null`（不执行扰动代码）；非 `null` 时 `TrainingPerturbation.For(seed, scenario)` 以 SplitMix64 + FNV-1a 确定性派生五项偏移（DoT 相位 `±1500ms`、GCD 余量 `±100ms`、提交延迟 `±100ms` 仅报告不应用、支援窗起点 `±2000ms`、目标寿命 `±min(2000ms, 5%)`）。
5. **可复现配对统计**：`PairedStats.Bootstrap(pairedDeltas, resamples: 10_000, confidence: 0.95, effectiveSamples: 0)` 使用固定种子 `0x9E37_79B9` 的 xorshift32，当 `effectiveSamples < Samples` 时按 `√(n / n_eff)` 放宽置信区间半宽。

## CLI

```powershell
# 单 seed 运行并写出 JSONL 轨迹
dotnet run --project acr/tools/AEAssist4.BardAI.Trainer -- run --seed=10000 --split=validation `
  --episode-ms=150000 --trace-jsonl=artifacts/bard-ai/trace/10000.jsonl --allow-research

# 连续 seed 区间运行（不支持 --trace-jsonl）
dotnet run --project acr/tools/AEAssist4.BardAI.Trainer -- run --seeds=10000:10010 `
  --episode-ms=150000 --allow-research
```
