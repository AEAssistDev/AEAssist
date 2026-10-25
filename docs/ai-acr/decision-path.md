> 回答什么问题 / 读者 / 不回答什么：回答每个目标模块负责什么、一条判据归哪一层、改代码前必须守住哪些不变量；读者是改决策 / 搜索 / 估值的人；不回答公式推导（见 [valuation.md](valuation.md)）与训练流程（见 [tuning.md](tuning.md)）。

> 代码行号锚定 2026-10-25 的 A8/B 收口（本轮重钉）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 目标态：Learned 已删除（A8b-4）、PlanLayer 已移入 `Experimental`（A8b-3）。本文按目标模块写，`现状（HEAD）` 一列只用于对照，不承诺这些类型名在 A8 后仍存在。

> **效用层的目标态不在这里。** 本文的「目标模块」只到 A 阶段的模块抽出，判据归属仍按现行实现写。哪条判据在目标态里由 `Exact` / `Π` / `V` 接管、哪几条保留为 mask 或兜底，见 [utility-model.md](utility-model.md)「迁移映射」。

# 目标架构与装配

| 目标模块 | 现状（HEAD） | 职责 |
|---|---|---|
| `BardAiRotationEntry` | 同名 | 动作目录、起手 plan、两条 lane 的 resolver、命令与 UI；**唯一装配入口**是 `BardAiRotationEntry.Create`，策略本身经 `BardPolicy.Create` + `BardPolicyOptions` 装配（构造函数私有，`src/` 只有这一个调用点） |
| `BardDecisionLoop` | `BardDecisionLoop`（A1-4：`Select` / `EnsureSequenceDecision` / `EnsureWindowStart` / `CopyCandidates` 与两份每帧缓存已抽出；两条 lane 的执行面在 `BardResolver`，A1-6） | 决策编排：Refresh → 恢复覆盖 → 评分器 → 安全层改判 → 结果 |
| `BardResolver` | `BardResolver`（A1-6：`ResolveGcd` / `ResolveOgcd`、每帧 `Refresh` 与 `LastGcd*` / `LastOgcd*` 读数已抽出；`BardPolicy` 只留一行转发） | 执行 / 提交面 |
| `BardFrameFacts` | `BardObservation` + `BardState` | 一帧只读事实：State / Views / Timeline / Control / Tuning |
| `BardSessionMemory` | 同名（A1-1） | 上一发 GCD、窗起点、DoT 刷新与快照、历史水位 |
| `BardRecoveryController` | 同名（A1-2） | 死亡 / 复活、补歌、补 DoT |
| `BardWindowScheduler` | `BardDecisionLoop.EnsureWindowStart`（A1-4）+ `BardWindowPlanner` | 开窗迟滞与预测 |
| `BardCandidateGate` | 同名（A1-3：`AllowedByKnowledge` / `ActionInRange` / `IsDotAction` / `RequiredDotTicks` / `PickSecondaryTarget` / `ProjectTargetState` 已抽出；`BardSequenceSearch.CollectGcdCandidates` 仍内联） | **唯一**的可用性 / 候选判据 |
| `BardTargetArbiter` | `BardDecisionLoop.EnsureSequenceDecision` 的双焦点段（A1-4） | 双焦点仲裁 |
| `BardSafetyPolicy` | `BardSafetyPolicy`（B-安全层：判据 `MustRefresh`、默认值 `DefaultIronJawsSafetyMs`、设置夹取 `ClampSafetyMs`；`BardDecisionLoop` 只负责在评分器之后调用） | 安全冗余，在评分器之后覆盖 |
| `BardScorer` | `BardDecisionLoop.SelectBySequenceSearch`（A1-4） | 把「选谁」从 `BardPolicy` 拆出 |
| `BardSequenceSearch` | 同名 | 束搜索、候选、资格门、叶子分 |
| `BardRollout` | 同名 | 可复制小状态 + `Advance` |
| `BardJobFacts` | 同名（`BardJobFacts.cs`，链接进包与模拟世界） | 唯一职业数据表（GCD / 歌 / DoT / 威力），与模拟世界同源 |
| `BardDamageModel` | 同名 | 动作 → 伤害 |
| `BardDotValuation` | 同名 | DoT 跳数 / 快照 / 刷新 |
| `BardSongValue` | `BardSongCoverage` + `BardSongSchedule` | 歌覆盖 + 计算式歌轴（固定表只作保底） |
| `BardWindowValue` | `BardWindowPlanner` + `BardWindowSchedule` | 队友窗 + 开窗打分 |
| `BardTuning` | 同名（`BardTuning.Prior`） | **唯一**可训参数集（10 维，不含安全参数） |
| `IBardDiagnostics` | `BardDiagnostics`（A1-5：派生标签 `CurrentIntent` + `SecondOgcd` 观察者接缝 `IBardOgcdCommitObserver`，生产为 `null`；`BardPolicy` 只转发） | 诊断；热路径一次 null 判断。`BardOgcdCommitDiagnostics`（报告实现）在训练器 `OgcdLoss/`，发布包不含（T3） |
| `Experimental/` | `BardPlanLayer` | 只在 `-c Experimental` 下编译；目前 plan 层已移入。单格 greedy 前瞻对照臂已随 S3 删除、学习版终端价值 V 已随 S3b 整条删除，都不在这里 |

**不再建的目标类型（2026-10-26 决定）**：`BardFrameFacts`（只是给每次调用加一层只读包装）、`BardScorer`（单通道 + 单实现是纯间接）、`BardWindowScheduler` / `BardSongValue` / `BardWindowValue`（重命名收益为零，现名各自准确）、`IBardDiagnostics`（诊断面留在包内，只有训练器专用报告在 `tools/AEAssist4.BardAI.Trainer/OgcdLoss/`）。上表这些行读作**职责归属**，不是"待建类型"；逐条理由见 [2026-10-26 计划](../archive/plans/2026-10-26-bard-ai-structure-and-leftovers.md) §1.2。
**已删除 / 已移出的类型**：`PolicyLayout` / `PolicyWeights` / `BardLookahead*` / `BardOgcdCommitment*` / `BardTerminalValue*` / `BardPlanInput` 不再在发布包；plan 层只在 `Experimental/`。逐条决定与读数见 [negative-results.md](negative-results.md) §4/§11/§12 与 [2026-10-26 归档计划](../archive/plans/2026-10-26-bard-ai-structure-and-leftovers.md)。

**默认值**：`BardPolicy.Default*` 常量与 `BardPolicyOptions` 的 init 初值（本文不抄值）。装配入口只有 `BardPolicy.Create`（`Ai/Runtime/BardPolicy.cs:47`），它只收 `BardPolicyOptions`（`Ai/Runtime/BardPolicyOptions.cs:9`）：**类型已存在**，不再是待办；训练器经 `EpisodePolicyOptions.ToPolicyOptions` 把 `EpisodeOptions` 映射过来。唯一可训参数集是 `BardTuning`（[tuning.md](tuning.md)）。

# 判据归属

一条判据只归一层。归属错了会出现「把确定性换成噪声」或「mask 藏在常量 0 里」。

| 判据 | 归属 | 实现 |
|---|---|---|
| 等级 / 复唱 / 射程 / 前提（`PreconditionsMet`） | 游戏事实 | `BardActionView.Ready`；第一槽读帧、后续槽读 rollout（`BardSequenceSearch.cs:403-413`） |
| 玩家禁用 / 关爆发 / 关 DoT | 玩家意图 | `BardCandidateGate`（A1-3）；搜索内的首槽/次焦点位图仍内联（`BardSequenceSearch.cs:395`、`:407-408`） |
| DoT 黑名单 | 环境事实 | `BardSequenceSearch.cs:384-385`、`BardTimeline.IsDotBlacklisted` |
| 无可攻击目标不出手 | 环境事实 | `FrameQuery.HasAttackableTarget`（`BardResolver.ResolveGcd`） |
| `PitchPerfectDue` | 候选资格 | `BardSequenceSearch.PitchPerfectDue` |
| `ApexArrowDue` | 候选资格 | `BardSequenceSearch.ApexArrowDue` |
| `IronJawsDue` | 候选资格 | `BardSequenceSearch.IronJawsDue`：只剩"倍率升级 / 快照保住"（8 秒窗口随 P2 退场） |
| `BardSafetyPolicy.MustRefresh` | 安全冗余（用户设置） | `BardSafetyPolicy.MustRefresh`：军神双 DoT 较短者 ≤ 冗余；爆发窗最后一件 buff ≤ 冗余且快照更低。`BardSequenceSearch.IronJawsMustRefresh` 保留为一行转发 |
| `DamageOgcdDue` | 候选资格 | `BardSequenceSearch.DamageOgcdDue` |
| 军神 DoT 风险 −150 | **B3 已删**（P3 建模 Army's Muse 后没有补偿对象） | — |
| 歌轴切歌 | 计算式（R10 已完成）：团辅歌各让 2 s、军神吃周期剩余；表只作保底 | `BardSongSchedule.CutLeadMs`、`BardSequenceValuation.IsSongCutDue` |
| 开窗门 | 估值 + 迟滞 | `BardWindowPlanner.Allows`；oGCD 爆发档在 `BardOgcdOptions.cs:158-159` 判它 |
| GCD 前 6 分支 + 3 个结构动作 | 搜索预算 | `BardSequenceSearch.GcdBranches`（`:62`）、`CollectGcdCandidates` 的结构动作段（`:440-463`）、`CollectOgcdOptions` |
| 死亡 / 复活恢复 | 产品行为 | `BardRecoveryController`（[recovery.md](recovery.md)） |

两条容易误判的边界：

- **防御动作的价是 0，不是被 mask**：`BardDamageModel.ExpectedDamage` 对五个防御动作返回 0（`BardDamageModel.cs:252-253`），出手阈值 > 0，所以它们事实上不出手。文档写「本包不打防御技」，不写「交给估值」。
- **`SecondOgcd` 没有跨帧执行通道（B1b / B1c / B1d → S4）**：oGCD 取法已从档位贪心改成集合枚举（`CollectOgcdOptions`，只在第一槽展开多分支）；搜索选出的第二发**不设承诺**——B1d 实测承诺（第一发提交后 1.2 秒内优先兑现，含兑现前比较与提交确认）打开与关闭时 `ogcd-loss` 的 planned/recovered/replaced/lost **逐位相同**，`Selection` 打开 29 601.34 / 关闭 29 614.02（默认），第二发本来就会被下一帧的正常选择选中并提交。承诺是冗余通道，已随 S4 删除（见 [negative-results.md](negative-results.md) §4）。

# 不变量

1. 宿主每帧至多一次动作提交；GCD 与 oGCD 各一个 resolver（`BardAiRotationEntry.Create`）。
2. 每帧只跑一次搜索；两条 lane 读同一份 `BardSequenceDecision`（`BardDecisionLoop` 的 `_searchAtMs` 按帧缓存，A1-4；`_refreshedAtMs` 的帧刷新门也在那里）。
3. 搜索绕不过玩家控制、DoT 黑名单与复活保护：第一槽位图把它们叠进去，后续槽走 `BardRollout.CanUse`（位图在 `BardDecisionLoop.EnsureSequenceDecision`，A1-4；候选收集在 `BardSequenceSearch.cs:367-466`）。
4. 候选面只有「游戏事实 + 玩家意图」；战术判据留在估值、资格门或安全层。
5. **单通道**：默认路径只走 Model + Beam；Learned 已删除，不保留「回退臂」分支。
6. 28 条动作全部有值；防御动作恒 0（`BardDamageModel.cs:252-253`）。
7. DoT 在施加 / 刷新那一刻锁倍率，之后每跳按快照结算（`BardSessionMemory`，A1-1 起由 `BardPolicy` 持有并转发）。
8. 死亡帧清空计划与搜索缓存；复活后重新求值，不续跑死前那一条（`BardDecisionLoop.ClearOnRecoveryEdge`，A1-4；边沿由 `BardRecoveryController` 识别）。
9. 同分裁决固定：束内先按叶分降序、再按第一槽立刻伤害降序、最后按动作序列与 oGCD 集合字典序（`BardSequenceSearch.NodeComparer`）；纯伤害 oGCD 短名单按**叶分边际**排（`BardSequenceSearch.CollectDamageOgcdShortlist`），不按即时伤害或档位。
10. 时间轴是输入，不是 mask；它只让规划器避开窗口、让 DoT 估值终点按战斗结束收紧（`BardTimeline.cs:7-12`）。
11. 安全层在评分器之后：`BardScorer` 先给选择，`BardSafetyPolicy` 只在触发条件成立时覆盖它（`MustRefresh`）。
12. 安全参数不进训练空间：`iron_jaws_safety` 只出现在用户设置与安全层默认值里（[tuning.md](tuning.md)）。
