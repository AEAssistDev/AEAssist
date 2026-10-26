> 回答什么问题 / 读者 / 不回答什么：回答 D0「一步改进下界」的**机读形状**——`brd-ceiling-v1` 的字段、`D0` 与 `D0SumOfAdvantages` 的区别、120 秒折算与门；读者是复现 D0、接 D4/D8 判据的人。不回答世界怎么跑（见 `test/AEAssist4.Simulation/`）、不回答决策点数据集（见 [brd-decisions-v1.md](brd-decisions-v1.md)）、不回答读数叙述（见 [ai-acr/readings.md](../ai-acr/readings.md)）。

# D0 一步改进（`brd-ceiling-v1`）

> 状态：**已实装**（2026-10-26）。`eval ceiling` 只读、不改策略与世界。

## 命令

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval ceiling `
  --generated-on=YYYY-MM-DD --fights=free,lindwurm [--decisions=N] [--subsample=0.25] [--workers=N] [--weights=path]
```

- `--generated-on` 必填（不读墙钟）；`--out` 是目录，写 `ceiling.json` + `ceiling.md`。
- 退出码：0 = 跑完（**门只报告，不决定退出码**）；2 = 参数错误。D4/D8 若要以它判门，需要另加 `--fail-below` 之类的开关。

## 两个口径，别混读

| 字段 | 含义 |
|---|---|
| `D0`（= 顺序贪心） | 沿当前轨迹的每个决策点，用生产策略续跑评估每个候选的 `Q(s,a)`，应用 argmax，**推进到下一帧再评估**；增益 = 整条贪心 episode 对基线。**这是门的判据。** |
| `D0SumOfAdvantages` | 每个决策点独立对**同一条**基线求差再相加。**不可加**（改第 1 帧会改第 2 帧的状态），只作上界；不进 gate。见 [negative-results.md](../ai-acr/negative-results.md) §14。 |
| `D0b` | 同一顺序贪心，每 `stride` 帧的**续跑**换成 16 槽束；与 `D0` 比整条 episode。`d0bMinusD0OnSubsample` 是两条整条 episode 的差，**不是**同一子样上的配对比较（计划原文的理想口径），报告中已注明。 |

## 门与折算

- 组合口径：`EpisodeSuite.Aggregate` 的 120 秒折算 + Selection 权重（free 2.0 / lindwurm 1.5）；
  `combined.d0Gain ≥ +0.3 %`、顺序 episode 的 `dotUptime ≥ 95 %`、`ControlViolations = 0`。
- 空值自检：把每个决策点强制成**基线自己的选择**，`max |Q(s,a_baseline) − baseline| = 0`、状态/轨迹/决策零不一致；
  局部增量望远镜求和与 objective−baseline 相等。报告在 `nullTest` 下逐项写出。
- 候选面 = 策略自己的 ready GCD（上限 20，顺序确定）；oGCD 留在续跑里由生产策略决定。
  这是比计划「GCD × oGCD ~20」更窄的动作空间，报告中 `candidatesPerDecision` 可见。

## 字段（摘要）

`{ schema, command, generatedOn, model, fights[{fight, baselineDamage, d0Gain, d0bGain, d0bMinusD0OnSubsample, dotUptime, controlViolations, decisions, candidatesPerDecision, wallClockMs, durationMs, weight, ...}], combined{d0Gain, d0bGain, ...}, wallClockMs }`

完整键集以 `CeilingReport` 与报告为准；`ceiling.md` 是人读版，含 top changed frames 与 `D0b` 差异表。
