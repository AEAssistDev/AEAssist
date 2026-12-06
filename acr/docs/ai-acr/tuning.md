# 策略数据面、安全参数与配对判决

生产策略无外部权重或模型文件：决策路径由闭式估值（`BardExpectedGain`）+ 显式策略数据（`SchedulePlan.Default` / `BardPolicyParameters.Default`）+ 安全改判（`BardSafetyPolicy`）构成。

## 策略数据面与边界

策略可调面严格限定在 `acr/src/AEAssist.ACR.BardAI/Policy/` 下两份纯值记录，无消费者字段不得存在（逐项默认值与依据见 [policy-values.md](policy-values.md)）：

| 数据面 | 内容 | 消费者 |
|---|---|---|
| `SchedulePlan.SongAxis` | 三首歌顺序与切出提前量（WM/MB/AP） | `BardScheduler.TryDue` 绝对网格强交；`BlocksSongSwitch` 剔除其余换歌候选 |
| `SchedulePlan.BurstHead` | 四件爆发开关（101 / 118 / 25785 / 107）的 `GcdOffset`、可选 `WeaveSlot` 与不可织入备用偏移 | `BardScheduler.TryDueBurst` 到点强交 |
| `SchedulePlan.ApexHold` | 绝峰箭暂缓时间门槛（猛者剩余 / 冷却） | `BardScheduler.CollectHeldApex` |
| `SchedulePlan.BurstHeadHold` | 窗头未交齐前扣留列表（默认 `[3560]`） | `BardScheduler.CollectHeldBurstHead` |
| `SchedulePlan.WindowTailDot` | 可选窗尾 DoT 强交（默认 `null`） | `BardScheduler.TryDueWindowTail` |
| `BardPolicyParameters` | 三项执行容差：`SongCutWeaveLeadMs` / `BurstStepSkipGraceMs` / `SongCutRetryMs` | `BardScheduler`、`BardScheduleArbiter` |

不在策略数据面内的内容：
- **闭式估值常数**：`FillerGcdPotency = 220`（取自 `Generated/Facts.g.cs` 的 `burst-shot`）与 `RefreshDeadlineMs = 3000`（`BardDotRefreshGate`）。
- **职业机制**：`PitchPerfectHoldRule` 默认启用且无开关。
- **用户意图设置**：`BardAiSettings` 的 `burst` / `dot` / `opener` / `iron_jaws_safety`。

## 安全参数例外：`iron_jaws_safety`

| 参数 | 默认值 | 用户范围 | 生效方式 |
|---|---|---|---|
| `iron_jaws_safety`（`BardSafetyPolicy.DefaultIronJawsSafetyMs`） | `2000 ms` | `0–5 s`（步长 `0.5 s`，经 `ClampSafetyMs` 钳位） | 策略选择后的直接改判（计入 `IronJawsOverrides`），而非加价 |

- **不进策略优化面**：安全冗余以少量期望伤害换取真机抖动与加速下的 DoT 防断档保护；若交由离线优化器按总分调优，会被压向 `0`。
- **与窗头扣留协同**：当 `BardSafetyPolicy.TryGetForcedRefresh` 命中强制续期时，`BardPruneRules` 对该动作豁免 `BurstHeadHold`（计入 `LastPruneExemptions`）；若该动作因关 DoT 或黑名单不在候选域，安全改判不触发。
- **验收口径**：看 `death-recovery` 全格门禁、`dot-uptime >= 0.95` 与断档计数，不看 `aggregate objective`。

## 逐副本配对判决（`eval scenario --paired`）

同条件单次重放完全确定（重复运行逐字节一致），但不同副本 parse 与 proc 序列之间离散度远大于策略微调效应（单次跨副本 level 差不可靠）。因此凡以相对参考比值 `R` 为判据的改动——包括排班项、执行容差、候选域规则调整——必须采用**逐副本配对**（`Scenario/PairedScenarioCommand.cs`）：

```powershell
# 1) 导出基线装配快照（不跑重放）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario `
  --snapshot-out=artifacts/reports/scenario/base.json

# 2) 同 parse / 同副本轴 / 同 proc 脚本配对重放（Δ_i = 候选 − 基线）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research `
  --paired=artifacts/reports/scenario/base.json,artifacts/reports/scenario/cand.json `
  --sets=reference,reference-101,reference-102 --copies=20 `
  --paired-out=artifacts/reports/scenario/paired.json
```

也可用 `--baseline=<snapshot 或 scenario-v1 报告>` 将当前出厂装配直接作为候选侧。

### 配对硬约束与判决规则

1. **指纹守卫**：两侧 `PolicyAssembly.Hash` 相同直接退出 2，防止产出全零假无效应表（仅确定性自检时传 `--paired-allow-same`）。
2. **同源校验**：每份 parse 两侧共用同一副本轴与参考侧重放；若参考侧威力或重放时长不等，整轮中止并报错。
3. **判决口径**（三集各 ≥ 20 副本，输出 `paired-v1` JSON）：
   - **接受**：三集合计 `median Δ > 0` 且合并双侧精确符号检验支持；无任一集在符号检验上成立地为负；收益机制可明确解释。
   - **拒绝**：三集合计为负，或任一集符号检验成立地为负且无合理解释。
   - **效应量参考**：无固定百分比接受/拒绝线；`DeviationRules.NoiseLinePercent (0.3%)` 仅用于标记单集/单副本读数过小而不单独下结论。
4. **只读归因**：`Replicas[].Attribution` 记录逐动作与逐时间片差值，仅用于定位收益来源，不进目标函数与符号检验。

### 非 `R` 类判决与硬门禁

| 类别 | 判决工具 / 门禁 | 判据 |
|---|---|---|
| 保真与世界机制 | `fidelity` / `eval kpi` | 同语料、同轴逐字节复现，按保真阈值与 KPI 桶判定，不用 `R` 替代 |
| 端到端行为 | `AEAssist4.BardAI.Trainer.dll ai-run --config=Release` | 六阶段全通过（异常即非零退出） |
| 恢复行为 | `death-recovery --allow-research` | 五条恢复门全通过（失败格退出 1） |
| 结构底线 | `eval kpi --fail-on-regression` | `control-violations == 0`、`dot-uptime >= 0.95` |
| 帧分配预算 | `acr/test/AEAssist4.CombatRoutine.Benchmarks` | `scenario decisions` 档不超基线与绝对上限 `500 B/frame` |
| `eval` 可选分门 | `eval ... --fail-below=<score>` | `eval` 默认只打印并返回 0，仅显式传 `--fail-below` 时低于门限返回 1 |
