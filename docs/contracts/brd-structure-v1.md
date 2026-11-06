> 回答什么问题 / 读者 / 不回答什么：回答 D6「结构参数坐标搜索」的**机读形状**——`brd-structure-v1` 报告的字段、四个整数分别是什么、门怎么算；读者是复现 D6、接 D8 验收的人。不回答世界怎么跑（见 `test/AEAssist4.Simulation/`）、不回答策略估值（见 [objective-v2.md](objective-v2.md)）、不回答读数叙述（见 [ai-acr/readings.md](../ai-acr/readings.md)）。

# D6 结构参数（`brd-structure-v1`）

> 状态：**已随 T4 下线**（2026-11-06）。`eval structure` 命令与 `Structure/` 整目录在 T4 的 W6 删除——两层没有束深 / 束宽 / 分支数这三个概念，也就没有可坐标搜索的四个整数。本契约保留为**历史记录**：它记的是当时那个报告长什么样、门怎么算，供回溯旧读数用；现在跑 `eval structure` 会打印墓碑并以退出码 2 结束。

> 历史状态（T4 之前）：已实装（2026-10-26）。`eval structure` 只读、不改策略与世界；报告在 `artifacts/reports/structure/`（gitignored）。

## 命令

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval structure `
  --generated-on=YYYY-MM-DD [--seeds=0:1] [--workers=N] [--weights=path] `
  [--out=artifacts/reports/structure] [--beam-depth=N] [--beam-width=N] [--ogcd-per-slot=N] [--gcd-branches=N]
```

- `--out` 是目录，写 `structure.json`（本契约）+ `structure.md`（人读版）。
- `--generated-on` 必填，不读墙钟。`wallClockMs` 是唯一不逐位可复现的字段（顶层与每个候选各一份）。
- 退出码：0 = 跑完（**门只报告，不决定退出码**，与 `eval ceiling` 同）；2 = 参数错误。
- 起始配置 = 命令行给的四个整数（默认 8 / 8 / 2 / 6 = 出厂常量），所以在现行值上做坐标下降。

## 四个整数

| 报告字段 | 命令行 | 出厂默认 | 含义 |
|---|---|---:|---|
| `depth` | `--beam-depth` | 8 | 束深（GCD 槽数）。 |
| `beamWidth` | `--beam-width` | 8 | 束宽。 |
| `ogcdPerSlot` | `--ogcd-per-slot` | 2 | 每槽 oGCD 预算。执行层与 `OgcdOption` 只有两个位置，所以 3 在读数上等价于 2。T4 之后由 `BardTwoLayerResolver.MaxWeavesPerCycle` 承担同一个结构上限，仍不进训练空间。 |
| `gcdBranches` | `--gcd-branches` | 6 | GCD 分支上限；三个结构动作（伶牙俐齿 / 烈毒咬箭 / 狂风蚀箭）不占这个额度。 |

四个值当时经 `EpisodeOptions` → `BardPolicyOptions` → `BardDecisionConfig` 一路传进搜索的
`Decide`（诊断面：`LastOgcdPerSlot` / `LastGcdBranches`）。这条链路在 T4 的 W7 整段删除，
`--beam-depth` 等七个开关现在传入即抛 `NotSupportedException`。

## 搜索

1. 样本科目 = `EpisodeScenarios.Training(generation: seed, seed: seed)` 的 11 场 × `--seeds`
   （默认 `0:1` = 一代 11 场；20 秒/配置预算只容得下一代。`--seeds=0:3` 会把样本翻三倍，
   实测 depth=12 的 33 场求值约 34 秒，重配置会撞墙钟门）。同代场景带同一份 `ProcScript`。
2. 网格（写死）：depth `[4,6,8,10,12]`、beamWidth `[4,8,12,16]`、ogcdPerSlot `[1,2,3]`、
   gcdBranches `[4,6,8]`。**两轮 × 四坐标**，一次只动一个坐标，其余保持现任。
3. 每个候选与现任在**同一批样本**上求值（每个样本一个新 policy），配对差值做 10000 次 bootstrap
   （`PairedStats.Bootstrap`，`n_eff` = 场景签名去重数）。
4. **每个候选**都补查 Selection（`Selection()` 5 场）与 HeldOut（`mix5..8` 4 场），并记录两轴的
   aggregate 与原始逐场值（报告 (b) 要逐候选的读数）。
5. 门：配对 95 % 下界 > 0、相对增益**严格大于** 0.3 %、单配置墙钟 ≤ 20 000 ms；两轴相对劣化都必须
   ≥ −0.5 %。过完整门的候选按相对增益降序、网格顺序作平手，第一个成为该坐标胜者。
6. 两个坐标都没换人且**所有候选都落在噪声线内** ⇒ `stopReason = "frozen-noise"`，报告写 `note = "不再搜"`；
   有候选越过噪声线但被留出轴 / 墙钟拦下 ⇒ `"frozen-gate"`；换过人 ⇒ `"accepted"`。
7. 墙钟：一个配置 = 训练族全部配对样本的并行求值（`--workers`，未给时按满核，最多 20）。
   它是**测量预算**，不是单帧决策成本；20 秒是 20 核机上的预算（`--seeds=0:1` 时多数配置
   5–17 秒，`--seeds=0:3` 的 heavy 配置可到 34–42 秒）。核数更少时先把 `--seeds` 或 `--workers`
   调小，否则墙钟门会把配置全部判掉。

## 字段（摘要）

`{ schema: "brd-structure-v1", version: 1, generatedOn, weights, grid{depth,beamWidth,ogcdPerSlot,gcdBranches},
seeds{from,to}, training{generations,scenesPerGeneration,sceneNames,episodes,aggregation},
limits{noiseLine,holdoutDegradationLine,wallClockLimitMs}, initial, final, frozen, stopReason, note,
relativeGain, evaluations[{config,aggregate,wallClockMs}], rounds[{round,starting,ending,accepted,
coordinates[{coordinate,incumbent,winner,verdict,noiseOnly,candidates[...]}]}], wallClockMs }`

每个 `candidates[]`：
`{ config{depth,beamWidth,ogcdPerSlot,gcdBranches}, aggregate, meanDelta, relativeGain, wallClockMs,
paired{mean,lower,upper,resamples,samples,effectiveSamples}, trainingGate{...}, selection{aggregate,scenes},
selectionGain, heldOut{aggregate,scenes}, heldOutGain, gate{...} }`。

`trainingGate` / `gate` 的布尔项与原因串是门的算术：
`pass, relativeGain, pairedSignificant, clearsNoiseLine, withinWallClock, holdoutChecked,
selectionWithinTolerance, heldOutWithinTolerance, reasons[]`；
`reasons` ∈ `paired-lower-not-positive` / `below-noise-line` / `wall-clock-over-limit` /
`selection-degradation` / `holdout-degradation`。`gate = null` = 没资格补查两轴（只判过训练门）。

`aggregate` 一律是 `EpisodeSuite.Aggregate`（120 秒折算 + 场景权重）；`relativeGain` 是
`(candidate − incumbent) / incumbent`。`selection.scenes` / `heldOut.scenes` 是按场景名的原始目标值。
