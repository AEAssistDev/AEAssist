> 回答什么问题 / 读者 / 不回答什么：回答哪些参数能训、现值是多少、怎么跑训练与评估、什么算过、哪些参数不进训练；读者是调参与验收的人；不回答估值公式（见 [valuation.md](valuation.md)）与逐格恢复读数（见 [recovery.md](recovery.md)）。

> 代码行号锚定当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> **可训的东西只有一件：L2 的位策略。** `BardTuning` 是 10 维且能往返（`BardPolicy.Create(float[])` 只收 10 维，训练器与设置按这个形状读取），但两层不消费它的搜索项——束深、束宽、`OgcdPerSlot`、`GcdBranches`、开窗参数没有消费者，那几维只影响 `BardObservation.ExpectedPotency` 这条**不参与 L1 打分**的读法。

# L2 的模型（真正在训的东西）

| 项 | 值 |
|---|---|
| 形态 | 12 头线性策略（每头 55 维输入 + 1 个偏置），得分 > 0 点亮该位 |
| 特征 | `DirectiveFeatures.Length = 34`：23 维状态 + 11 维 Gain（10 组各取最佳 + 填充） |
| 位 | 10 个：Party / Finale / Song / BarragePotion（Fire 组）+ Apex / PitchPerfect / Bloodletter / Resonant / Empyreal / DotRefresh（Release 组） |
| 产物 | `src/AEAssist.ACR.BardAI/Resources/directive-policy.txt`（嵌入包，SHA256 `856D4BFF…`，与 `artifacts/two-layer/directive-policy-imitation2.txt` 逐字节相同） |
| 格式 | 纯文本：`directive-net-v1` / `55 12` / 每行 `bias w0..w54`；`DirectiveNet.Serialize` 与 `TryParse` 逐位往返 |

`two-layer-train` 默认训练集是 `LearnedPolicyConstants.TrainSets`（reference、reference-101），留出集 reference-102 必须显式传入，传入时报告 `HeldOutInTraining=true` 并在 stderr 告警。报告写 `Sets`（集合与 parse 排名）、`FeatureLength`/`FeatureHash`、`ModelHash`/`DatasetHash`（SHA256，与 `Get-FileHash` 同口径）。入包模型是 imitation2 产物，其训练集由数据集分段时长核对为 reference + reference-101 各 5 拷贝；按当前代码重训哈希已不同（见 [window-hold-plan.md](window-hold-plan.md) §1 第 6 条）。

训练命令（两种教师）：

```powershell
# G1 蒸馏：用参考序列当教师，逐决策决定"这一位该不该开"
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll two-layer-train `
  --sets=reference,reference-101 --copies=5 --teacher=g1 --epochs=120 `
  --model=src/AEAssist.ACR.BardAI/Resources/directive-policy.txt --allow-research

# 反事实 DAgger：逐位翻转 H=4 个决策做 CRN 复跑，ΔR 当标签强度
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll two-layer-train `
  --sets=reference,reference-101 --copies=1 --probes=4 --rounds=8 --teacher=cf --lr=0.01 `
  --model=artifacts/two-layer/directive-policy-cf.txt --allow-research
```

评估：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval two-layer --allow-research
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval two-layer --directive=g1 --allow-research   # 参考教师上限
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval two-layer --directive=g2 --allow-research   # 坐标搜索上界
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval two-layer-shadow --allow-research           # 与影子实现对照
```

**反事实 DAgger 目前是负结果**：热启动（种子 = G1 蒸馏的 0.9681）后逐轮退化到 0.80–0.88，降 lr、加 epoch、拉长 H 都只是让退化变慢。原因是 30 条样本里没有"何时该开"的正例——探针看到的 ΔR 全是"这几位别开"。已加 keep-best 守卫（每轮存轮首模型，轮末实测更好才替换，最终落盘最好那一版），但口径本身没修好。读数与口径见 [negative-results.md](negative-results.md)。

# `BardTuning` 字段表（保留但不消费）

| 字段 | 先验 | 两层的消费者 |
|---|---:|---|
| `PartyBuffWeight` θ | 2.0 | `BardDamageModel.ObjectiveDamage` / `PartyBuffFactor`（读数用，不进 L1） |
| `DotRefreshWindowMs` | 8 000 | **无**（死维，只经 `BardValuation.FromTuning` 夹取） |
| `DotRefreshRatio` R | 1.216 | **无**（门 `BardDotRefreshGate` 用固定的 8 000 ms，不读这条参数；L1 自带反事实基线） |
| `ApexHoldForWindowMs` | 5 000 | **无**（绝峰箭的时机归 L2 的 Apex 位 + `ResourceDelta` 的存量定价） |
| `PitchPerfectSlackMs` | 200 | **无**（归 L2 的 PitchPerfect 位） |
| `WindowGateLeadMs` | 250 | **无**（没有消费者） |
| `WindowDeadZone` D | 0.04 | **无**（同上） |
| `SoulVoiceOverflowPrice` | 35 | **无**（`BardExpectedGain.ResourceDelta` 按边际价值算，不用常数） |
| `RepertoireOverflowPrice` | 140 | **无**（同上） |
| `OgcdSetBranches` | 4 | **无**（没有消费者） |

结构上限 `OgcdPerSlot = 2` 由 `BardTwoLayerResolver.MaxWeavesPerCycle` 承担，仍不进训练空间。

**为什么留着这十维**：`BardPolicy.Create(float[])`、训练器的 `--weights=`、既有 `weights.json` 与 `BardTuningTests` 都按 10 维走；它不参与决策，保留没有风险。清掉它是一次独立的"基因组降维"改造。

# 安全参数不进训练

| 参数 | 现值 | 范围 | 为什么不在训练空间 |
|---|---:|---:|---|
| `iron_jaws_safety`（`IronJawsSafetyMs`） | 2 000 ms | 用户 0–5 秒，步长 0.5 | 用少量确定性收益换尾部保护：DoT 快断档 / 爆发窗最后一刻快照将掉时，机器 / 网络 / 诗心加速的意外会让「按模型还来得及」变成真机断档；按 Selection 调它会把默认值推向 0 |

- 定义：`BardSafetyPolicy.DefaultIronJawsSafetyMs`、`BardAiSettings` 的 `iron_jaws_safety` 控件（0–5 秒、步长 0.5）；秒数 → 毫秒的夹取在 `BardSafetyPolicy.ClampSafetyMs`。
- 生效方式：**改判**。`BardTwoLayerResolver.ForcedRefresh` 命中时直接把 L1 的选择换成判据指定的动作并计 `IronJawsOverrides`；候选域里没有它时（禁 DoT / DoT 黑名单）这条自然失效。
- 验收：不看 aggregate；看 `death-recovery` 全格、`dotUptime` 下限与断档计数。
- 口径：调大 = 更保守，代价是少量期望伤害。

# 门禁

| 门 | 判据 | 出处 |
|---|---|---|
| 噪声线 | 同一份 `Selection` 上 < 0.3 % 不作结论 | 训练器打印的 ruler 提示 |
| 换人判据 | 配对 seed 的 95 % 下界 > 0 才晋升 | `--ruler` / `--bootstrap` |
| 两层 R | `eval two-layer` 的 held-out 中位 ≥ 基线（R = 1.0）；当前 5 副本 **1.0411**（均值 1.0434、单侧下界 1.0295） | [readings.md](readings.md) |
| 影子对照 | 两链 GCD 发数相对差 ≤ 5 %、DoT 威力相对差 ≤ 5 % | `eval two-layer-shadow`（schema `two-layer-shadow-v1`） |
| 端到端 | `--ai-run` 六阶段全过（含关爆发 / 关 DoT / 禁用名单 / 定时抑制恢复 / 倒计时预拉） | `test/AEAssist4.Simulator/AiRunCheck.cs` |
| 结构 | `dotUptime ≥ 95 %`、`ControlViolations = 0` | `tools/AEAssist4.BardAI.Trainer/Kpi/Gate/BardKpiGate.cs` |
| 安全层 | `death-recovery` 全格通过；DoT 断档事件 = 0；不看 aggregate | [recovery.md](recovery.md) |
| 分配 | `two-layer decisions` 档不超基线（当前 4333 B/frame、no-plan 0.00 %） | `test/AEAssist4.CombatRoutine.Benchmarks` |

`eval` 默认不是门：分数与违规只打印，进程恒返回 0。给了 `--fail-below=<score>` 才在报完分数之后判门（分数严格小于门限时退出码 1）。真正的硬门是 `--ai-run`（失败抛异常）、`death-recovery`（失败格退出码 1）与基准工程（超阈值非零退出）。

# 机器成本

单副本 `eval two-layer` 约 3.3 秒跑完 466 秒战斗（≈140× 实时），260 次决策 ≈12.5 ms/决策。G2 坐标搜索是最贵的一条：4 段 2 轮 = 81 次闭环 ≈4 分钟，8 段 = 161 次 ≈8 分钟。反事实 DAgger 每条探针 = 一次整场重跑，`--probes=4` × 2 副本 × 4 轮 ≈ 十几分钟一轮。
