> 回答什么问题 / 读者 / 不回答什么：回答哪些参数能训、现值是多少、怎么跑训练与评估、什么算过、哪些参数不进训练；读者是调参与验收的人；不回答估值公式（见 [valuation.md](valuation.md)）与逐格恢复读数（见 [recovery.md](recovery.md)）。

> 代码行号锚定 2026-10-25 的 A8/B 收口（本轮重钉）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 目标态：唯一可训参数集是 `BardTuning`（10 维，不含安全参数）。**2026-10-25 已接线**：字段表里的"现值"就是 `BardTuning.Prior`，每一维在决策侧都有消费者；传先验时读数与改造前逐位相同（`-Diff -Against b5` 18/18 + `eval --suite=selection` 29 614.02）。

> **本文只写现行基因组。** 目标态下可拟合的不止这十维——影子价格 `Π` 与续期价值 `V` 都是拟合出来的，收益类五维迁走之后 `BardTuning` 只剩运维开关。形式与「哪一项用什么方法拟合」见 [utility-model.md](utility-model.md)。

# `BardTuning` 字段表

目标：一个 `BardTuning` 收掉全部收益类参数；安全参数与本表分开（见下节）。范围取自方案 §4.4。

| `BardTuning` 字段 | 先验 | 消费者（代码） | 范围 |
|---|---:|---|---:|
| `PartyBuffWeight` θ | 2.0 | `BardDamageModel.ObjectiveDamage` / `PartyBuffFactor`、`BardWindowPlanner.WindowScore`、`BardSequenceSearch.PartyCredit` | 0.5–4.0 |
| `DotRefreshWindowMs` | 8 000 | 诊断标签 `CurrentIntent`（`ClassifyIntent`）+ `Experimental/` 的 plan 谓词；**不是决策输入**（`IronJawsDue` 的 8 秒窗口已随 P2 删除） | 3 000–15 000 |
| `DotRefreshRatio` R | 1.216 | `BardSequenceSearch.IronJawsDue`（`BardDotValuation.ShouldRefresh` 的门槛） | 1.05–1.40 |
| `ApexHoldForWindowMs` | 5 000 | `BardSequenceSearch.ApexArrowDue` | 0–10 000 |
| `PitchPerfectSlackMs` | 200 | `BardSequenceSearch.PitchPerfectDue` | 0–1 000 |
| `WindowGateLeadMs` | 250 | `BardWindowPlanner.Allows`（开窗门）、`ApexArrowDue` 的"窗已经开"判据 | 0–1 000 |
| `WindowDeadZone` D | 0.04 | `BardWindowPlanner.ChooseWindowStart` | 0–0.15 |
| `SoulVoiceOverflowPrice` | 35 | `BardRollout.SoulVoiceOverflowPrice`（量谱溢出负分） | 0–100 |
| `RepertoireOverflowPrice` | 140 | `BardRollout.RepertoireOverflowPrice`（同上） | 0–300 |
| `OgcdSetBranches` | 4 | `BardSequenceSearch.CollectOgcdOptions`（生成后截断） | 1–4 |

`OgcdPerSlot = 2` 是**算力 / 结构上限**，不是收益参数（`BardSequenceSearch.OgcdPerSlot`）：它决定每槽最多计划几发，不进训练空间。`OgcdSetBranches` 的上界是 `MaxOgcdOptions`（4）；集合枚举目前最多产出 3 个，所以 4 与 3 等价。

**接线结论（替代 2026-10-25 早先的"0 影响"读数）**：先验的 `Selection` 与改造前逐位相同，极端基因组与单维探针会改变分数——参数确实进了决策。逐维读数只抄在 [readings.md](readings.md) 的「`BardTuning` 单维探针」一节（本目录只在那里抄分数）。10 维里 5 维在 Selection 的 5 场里直接改变分数；4 维（压窗 / 余量 / 提前量 / 溢出价）是边界条件，这 5 场没触发，由单测钉着（`ApexArrowWaitsForTheBlastThresholdAndHoldsOnlyForAnImminentWindow`、`PitchPerfectWaitsForAFullStackUnlessNoMoreStacksCanLand`、`IronJawsIsACandidateOnlyForASnapshotUpgradeOrASafetyRefresh`、`OverflowingTheGaugeChargesForTheLostStack`、`OgcdOptionsWithoutStructuralActionsAreEmptySingleAndDouble`）；`DotRefreshWindowMs` 按设计只有诊断消费者。

**W10 已跑过一轮（2026-10-26，S7）**：10 维坐标搜索在训练族上 +0.22 %，但尺子 −0.1 %、留出轴 `mix7` −0.9 %，按下面的换人判据**不采纳**，默认基因组保持先验（读数与基因组见 [negative-results.md](negative-results.md) §12）。要再训，先换搜索目标或换尺子；再跑仍要过下面的噪声线与换人判据。**全 0 基因组不是合法探针**：`default(BardTuning)` 会被 `BardPolicy` 的构造守卫折成先验。

# 安全参数不进训练

| 参数 | 现值 | 范围 | 为什么不在训练空间 |
|---|---:|---:|---|
| `iron_jaws_safety`（`IronJawsSafetyMs`） | 2 000 ms | 用户 0–5 秒，步长 0.5 | 用少量确定性收益换尾部保护：DoT 快断档 / 爆发窗最后一刻快照将掉时，机器 / 网络 / 诗心加速的意外会让「按模型还来得及」变成真机断档；按 Selection 调它会把默认值推向 0 |

| 歌轴保底固定表、恢复守卫、DoT 保护窗口 | 见 [valuation.md](valuation.md) / [recovery.md](recovery.md) | — | 产品行为或风险控制，不是收益开关 |

- 定义：`BardSafetyPolicy.DefaultIronJawsSafetyMs`（`BardSequenceSearch.DefaultIronJawsSafetyMs` 保留为别名）、`BardAiSettings` 的 `iron_jaws_safety` 控件（0–5 秒、步长 0.5）；秒数 → 毫秒的夹取在 `BardSafetyPolicy.ClampSafetyMs`。
- 验收：不看 aggregate；看 `death-recovery` 全格、`dotUptime` 下限与断档计数（方案 §4.7 的四个尾部计数：`DotDropEvents` / `LateRefreshCount` / `SnapshotDowngradeCount` / 恢复预算）。
- 口径：调大 = 更保守，代价是少量期望伤害。

# 训练与评估命令

```powershell
# 训练：默认 200 代、population 24（代码默认值见 CliOptions.Generations）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll train `
  --generations=200 --population=24 `
  --opener=3g100 --runway=pull --out=artifacts/bard-ai/weights-plan.json

# 回归尺：5 场固定选择集
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection `
  --allow-research

# 配对比较（同一批场次、同一顺序；两边的基因组 JSON 各给一份）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection `
  --against=old.json --allow-research

# 配对 seed 的换人判据（run 不读 --ruler；用 --against + --bootstrap 取 95% 下界）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll run --seeds=0:20 `
  --against=<incumbent-genome.json> --bootstrap --allow-research

# 死亡恢复矩阵（失败格退出码 1）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery `
  --allow-research --out=artifacts/reports/death-recovery
```

# 门禁
| 门 | 判据 | 出处 |
|---|---|---|
| 噪声线 | 同一份 `Selection` 上 < 0.3 % 不作结论 | 训练器打印的 ruler 提示（`Program` 的 `Train`） |
| 换人判据 | `--ruler` 配对 seed 的 95 % 下界 > 0 | `Program` 的 `Train` 换人分支 |
| 回归 | `Selection` ≥ 基线 −0.3 %，且至少一轴 ≥ +0.3 % | 方案 §6.2 |
| 留出轴 | `mix5..8` / `m2s` 任一轴劣化 > 0.5 % 即否决 | 方案 §4.4「训练纪律」 |
| 结构 | `dotUptime ≥ 95 %`、`songOnBurst ≥ 解析 − 5 pp`、`ControlViolations = 0` | 方案 §6.2 |
| P1（oGCD 分支） | `rsOgcd` 三轴各 ≥ +3 pp；`ogcd-loss` 的 `Recovered / Planned ≥ 0.8`；`Selection` 墙钟 ≤ 20 s | 方案 §4.3-P1 |
| R10（歌轴计算式） | `songCycleMs ∈ [117, 123]` 秒；无歌空档 = 0（保底路径除外） | 方案 §4.2-R10 |
| 安全层 | `death-recovery` 全格通过；DoT 断档事件 = 0；不看 aggregate | [recovery.md](recovery.md) |

P1 的实测（2026-10-25，B1b + B1c）：`Selection` 墙钟 ~10 s 达标；`rsOgcd` 19.7 / 18.6 / 18.3 % 与
`Recovered / Planned` 0.47 未达标；周期承诺已随 S4 删除（B1d 实测冗余，见 [negative-results.md](negative-results.md) §4）。

`eval` 默认仍不是门：分数与违规只打印，进程恒返回 0（`EvalCommand.Eval`）。给了 `--fail-below=<score>`
才在**报完分数之后**判门——分数严格小于门限（相等通过）时退出码 1，并在退出前打一行原因；
`eval` 判的是 average objective，`eval --suite=...` 判的是 aggregate objective。它仍是 **opt-in**：
不写这个开关的脚本行为一个字不变。真正的硬门还有 `--ai-run`（失败抛异常）与 `death-recovery`（失败格退出码 1）。

# 机器成本

机器成本（单次 `Selection` 墙钟、一代 / 一整轮训练的时长）见 [verification.md](verification.md)「机器成本」。10 维坐标搜索（10 × 7 档 × 3 轮）比 200 代 × 24 的 ES 便宜一个数量级；搜索预算按「30 % 搜参、70 % 验证」分配（方案 §4.5）。
