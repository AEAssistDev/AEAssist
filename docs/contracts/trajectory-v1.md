# 轨迹契约（trajectory v1）

一次 seeded episode 的**机读记录**。产物是 JSONL：一行一个对象，键集固定，读不到的事实写 `null`。
它只描述"这一场发生了什么"，不参与决策，也不替代 `EpisodeResult` 的汇总读数。

代码：`tools/AEAssist4.BardAI.Trainer/Episode/`（`EpisodeRunOptions`、`EpisodeSuite`、`EpisodeTraceRecord`、
`EpisodeTraceWriter`、`EpisodeSplits`、`PairedStats`）。

## 一次运行的输入

| 输入 | 说明 |
|---|---|
| `Seed` | **确定性场景变体 id，不是随机数**。场景的控制局面/时间轴由 `EpisodeScenarios.ForSeed` 按 seed 的算术算出；世界没有随机源 |
| `Split` | `train` / `validation` / `sealed` / `stress`；必须与 `EpisodeSplits.Of(seed)` 一致，否则抛 |
| `EpisodeOptions` | 推演时长、步长、每步求值次数、起手 plan、跑道 |
| `TracePath` | 可选；一场一份文件（追加写） |

## 种子分区（唯一映射）

| split | 区间 `[from, to)` | 用途 |
|---|---|---|
| `train` | 0–9999 | 训练 |
| `validation` | 10000–10999 | 选超参/早期停止 |
| `sealed` | 20000–21999 | **只看一次**；`tuning: true` 的入口直接拒绝 |
| `stress` | 30000–30999 | 长战斗/极端窗口；只报告 |

落在空档（11000–19999、22000–29999、≥31000）的 seed 当场抛，不猜。
`EpisodeSplits.IsTuningAllowed` 只有 `train` / `validation` 为真。

## JSONL 字段

| 字段 | 类型 | 何时有值 |
|---|---|---|
| `episodeId` | string | 永远；`split:seed`，例如 `validation:10002` |
| `profileHash` | string | 永远；机制 profile 的动作表哈希（`docs/contracts/mechanics.md`） |
| `policy` | string | 永远；恒 `ai`（`run` 拒绝 `--rotation=handwritten`，手写臂走 `eval`/`trace`） |
| `scenario` | string | 永远；场景短名（`seed10002`） |
| `seed` | int | 永远 |
| `split` | string | 永远 |
| `atMs` | long? | `start` 行是 `null`；`action`/`end` 是模拟毫秒 |
| `event` | string | `start` / `action` / `end` |
| `action` | uint? | 只有 `action` 行 |
| `window` | string? | 只有 `action` 行：`gcd` / `ogcd` |
| `resources` | string? | 只有 `end` 行：`gcd=N;ogcd=M` |
| `damage` | double? | 只有 `end` 行：`ExpectedDamage` |
| `pending` | int? | 保留；当前恒 `null`（在途 attempt 由帧侧记录，不在轨迹里重算） |

`start` 是每个文件的第一行，`end` 是最后一行。中间每个成功提交一行 `action`。
**一个文件恰好一场**：同路径重跑是覆盖（不是追加），要保留多场就一场一个路径。

## 不变式

1. **同一 `(seed, weights, EpisodeOptions)` 两次运行逐位相同**：世界无随机、无墙钟、无并行。
   `EpisodeRunnerTests.TheSameSeedRunsBitIdentical` 钉着这条。
2. **sealed/stress 不进调参**：`EpisodeSuite.RunRange(..., tuning: true)` 与训练器的 `train` 都拒绝。
3. **一场一份轨迹**：多 seed 时 `RunRange` 拒绝单文件路径，避免不同 seed 混在一个文件里。
4. **键集固定**：读不到写 `null`，不省略字段；消费者可以按列解析。
5. **bootstrap 可复现**：`PairedStats.Bootstrap` 用固定种子的 xorshift，同一批差值重跑区间一样。

## 确定性边界：训练扰动 vs 评估

`trajectory-v1` 的确定性口径只描述**没有扰动**的那条路径。C5 的训练侧扰动是另开的入口：

- 训练可以读扰动：`train --perturb=<seed>` 让 `TrainingPerturbation` 按 `(seed, 场景名)` 派生
  DoT 相位、GCD 余量、队友支援窗起点与目标寿命（提交延迟偏移照算但当前没有接缝，不应用）；
  同一 seed 两次逐位相同，换 seed 换偏移。
- 评估只用未扰动路径：`eval` / `eval kpi` / `run` / `trace` / `baseline` 拒绝 `--perturb`（退出码 2）。
  `EpisodeOptions.PerturbSeed` 默认 `null`，为 null 时 `BardEpisodeRunner.Run` 不执行任何扰动代码。
- **C3 的队友 buff 相位已收口**：原 `train --party-buffs=<fight>.json` 只改训练侧世界的
  `SimulatedPartySpec.SupportStartMs`，会让训练与评估出现两套相位；2026-10-26 起该开关与其装载器
  不再是当前形状（[negative-results.md](../ai-acr/negative-results.md) §18），世界对每一场都用同一份
  `SimulatedPartySpec.Default`（`[5 s, 25 s)` ×1.15）。`EpisodeOptions` 不再有 `PartyBuffs`
  字段，因此没有"训练一套、评测另一套"的分叉。
- 因此不变式 1 仍成立：带扰动的训练轨迹是**另一个** `EpisodeOptions`（多了一个非 null 的
  `PerturbSeed` 与不同的世界配置），不是同一份输入；不启用扰动时读数逐位不变。
- 评测侧要多样性就用**固定 seed 集**，不随机抽样；扰动种子本身也是命令行里写死的整数。

## 配对比较

`PairedStats.Bootstrap(deltas, resamples: 10000, confidence: 0.95)`：

- `deltas[i] = 新策略在 seed[i] 的 Score − 基线在 seed[i] 的 Score`（同一 seed、同一场景、同一权重顺序）；
- 返回均值与百分位区间；**区间跨 0 就是"这点差异还分不出来"**；
- 单场方差约 ±1%，小于 1% 的差值不进结论。

命令行：

```powershell
# 一个 seed，落一份轨迹
dotnet run --project tools/AEAssist4.BardAI.Trainer -- run --seed=10000 --split=validation `
  --episode-ms=150000 --trace-jsonl=artifacts/bard-ai/trace/10000.jsonl --allow-research

# 一段 validation seed，对另一份权重做配对 bootstrap
dotnet run --project tools/AEAssist4.BardAI.Trainer -- run --seeds=10000:10100 `
  --against=artifacts/bard-ai/genome.json --bootstrap --allow-research
```

## 不做什么

- 不在轨迹里存帧（帧是 `BardEpisodeRunner` 的决策快照，容量与用途不同）。
- 不在世界内写文件：落盘只在 episode 结束后由 `EpisodeSuite` 做一次。
