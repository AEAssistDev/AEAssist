> 回答什么问题 / 读者 / 不回答什么：回答现在有哪些可调面、现值是多少、怎么跑评估、什么算过、哪些参数不进策略数据；读者是调参与验收的人；不回答估值公式（见 [valuation.md](valuation.md)）与逐格恢复读数（见 [recovery.md](recovery.md)）。

> 代码行号锚定当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> **本轮没有可训参数集，也没有位策略。** 收益算术是闭式的；策略出口是宿主的 `IPolicyProvider`。策略面是显式数据：`src/AEAssist.ACR.BardAI/Policy/SchedulePlan.cs`（排班项）与同目录的 `BardPolicyParameters.cs`（两个排班容差）；逐项取值与依据见 [policy-values.md](policy-values.md)。

# 策略数据面

| 数据 | 内容 | 消费者 |
|---|---|---|
| `SchedulePlan.SongAxis` | 三首的先后与各自的切歌提前量 | `BardScheduler.TryDue` 到点强制交出下一首；`BlocksSongSwitch` 把其它换歌候选剔出候选域 |
| `SchedulePlan.BurstHead` | 爆发窗头之后第几个 GCD 交哪件开关（猛者 / 战斗之声 / 光明神 / 纷乱箭） | 同上；窗头取时间轴的 `Allowed` 窗，没有时间轴时退回歌轴周期起点 |
| `SchedulePlan.ApexHold` | 绝峰箭的暂缓条件（猛者剩余 / 冷却两个时间门槛） | `BardScheduler.CollectHeldApex` 把绝峰箭剔出候选域 |
| `BardPolicyParameters` | 只剩两个排班机制容差：切歌织入余量（`SongCutWeaveLeadMs`）与排班项搁置时长（`BurstStepSkipGraceMs`）；判定条件由收益算术算，不落常数 | `BardScheduler`、`BardPolicyOptions` |

逐项取值的依据（事实 / 从哪条原则推出）与改动影响面在 [policy-values.md](policy-values.md)。

判据的原始出处与实测值在 `artifacts/analysis/v1-policy-parameters.md` 与 `artifacts/analysis/gates-rationale.md`（判据的原注释）。参数表只有 2 个排班容差（`BardPolicyParameters`）与 8 个排班项（`SchedulePlan`：3 条歌轴 + 4 件窗头开关 + 1 条绝峰箭暂缓），逐项依据见 [policy-values.md](policy-values.md)：**没有消费者的字段不许存在**。

# 现在能跑的评估

```powershell
# 单副本重放：无指挥基线臂，报告 schema scenario-v1
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research

# 五条原则的 KPI 采样与门槛
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --allow-research
```

`eval scenario` 走"约束集候选 + 收益选择"，再由排班项把零威力动作（三件开关、纷乱箭、换歌）按时刻强制交出。`R` 由 `ScenarioRunner` 按 top-20 parse 双侧重放报出，口径见 [workflow.md](workflow.md)。

# 没有可调参数集

生产侧不读任何参数文件：策略数据是代码里的两个默认值——`BardPolicyOptions.Schedule`（默认 `SchedulePlan.Default`）与 `BardPolicyOptions.Parameters`（默认 `BardPolicyParameters.Default`）。V2 每轮替换的是这两个默认值，不是代码分支。

- 收益算术是闭式的：`BardRewardModel.DirectRewardOf` + `BardExpectedGain.DotDelta` / `ResourceDelta` / `BardSongValue.Delta`，没有常数可调。
- 候选生成只剩硬判据：`kernel.IsLegal`、约束集、覆盖数；`BardDotRefreshGate` 只留续期收益算术（`FillerGcdPotency = 235`、`RefreshDeadlineMs = 3_000`），"该不该续"由收益回答。
- 用户侧可改的只有设置项：`burst` / `dot` / `opener` / `iron_jaws_safety`（见 `BardAiSettings`），它们是意图与尾部风险，不进策略数据。

# 安全参数不进策略数据

| 参数 | 现值 | 范围 | 为什么不可调 |
|---|---|---:|---|
| `iron_jaws_safety`（`IronJawsSafetyMs`） | 2 000 ms | 用户 0–5 秒，步长 0.5 | 用少量确定性收益换尾部保护：DoT 快断档 / 爆发窗最后一刻快照将掉时，机器 / 网络 / 诗心加速的意外会让「按算术还来得及」变成真机断档；按 Selection 调它会把默认值推向 0 |

- 定义：`BardSafetyPolicy.DefaultIronJawsSafetyMs`、`BardAiSettings` 的 `iron_jaws_safety` 控件（0–5 秒、步长 0.5）；秒数 → 毫秒的夹取在 `BardSafetyPolicy.ClampSafetyMs`。
- 生效方式：**改判**。`BardResolver.ForcedRefresh` 命中时直接把选择换成判据指定的动作并计 `IronJawsOverrides`；候选域里没有它时（禁 DoT / DoT 黑名单）这条自然失效。
- 验收：不看 aggregate；看 `death-recovery` 全格、`dotUptime` 下限与断档计数。
- 口径：调大 = 更保守，代价是少量期望伤害。

# 门禁

| 门 | 判据 | 出处 |
|---|---|---|
| 噪声线 | 同一份 `Selection` 上 < 0.3 % 不作结论 | 同条件重复运行的测量噪声 |
| 单副本 R | `eval scenario --allow-research` 的 held-out 中位 ≥ 基线 | `eval scenario --allow-research` 现取 |
| 端到端 | `--ai-run` 六阶段（本轮允许退化） | `test/AEAssist4.Simulator/AiRunCheck.cs` |
| 结构 | `dotUptime ≥ 95 %`、`ControlViolations = 0` | `tools/AEAssist4.BardAI.Trainer/Kpi/Gate/BardKpiGate.cs` |
| 安全层 | `death-recovery` 全格通过；DoT 断档事件 = 0；不看 aggregate | [recovery.md](recovery.md) |
| 分配 | `scenario decisions` 档不超基线（当前 3104 B/frame、no-plan 0.00 %） | `test/AEAssist4.CombatRoutine.Benchmarks` |

`eval` 默认不是门：分数与违规只打印，进程恒返回 0。给了 `--fail-below=<score>` 才在报完分数之后判门（分数严格小于门限时退出码 1）。真正的硬门是 `--ai-run`（失败抛异常）、`death-recovery`（失败格退出码 1）与基准工程（超阈值非零退出）。

# 机器成本

单副本 `eval scenario` 约 3.3 秒跑完 466 秒战斗（≈140× 实时），260 次决策 ≈12.5 ms/决策。
