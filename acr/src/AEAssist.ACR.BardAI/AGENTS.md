# AEAssist.ACR.BardAI — 候选由约束集生成的诗人包

产物 `Output/<配置>/ACR/BardAI/BardAI.dll`（文件夹名=入口程序集名，`PackageId` 仍是 `AEAssist.ACR.BardAI`）；`RotationId = "ai.bard"`，100 级。最多 2 个 `focus` 目标，>2 时主目标 + AoE；快死目标不刷，DoT 黑名单按时间轴 `data_id` 屏蔽；不做移动与低等级链。见 [`README`](../../docs/ai-acr/README.md)。

决策面只有一个出口：**候选由约束集生成 + 一个策略提供者接口**。`BardResolver` 把当前帧投影成合法候选与精确即时收益，宿主可用 `IPolicyProvider` 注入策略；包内不装载模型。开窗与歌轴由 `Policy/` 数据提供；药水时点由 `BardPotionRule` 判。

## 目录

- `Runtime/` — 一帧事实、跨帧记忆、恢复、执行与编排（`BardResolver` 是唯一执行面）。
- `Policy/` — 策略数据面：`SchedulePlan` 排班项、`BardPolicyParameters` 标量、`BardScheduler`（歌轴到点 / 窗头按 GCD）、`BardScheduleArbiter`（生产与评估共用）、`ScheduleFingerprint`（SHA-256，报告用它定位排班版本）。
- `Valuation/` — 职业动作目录、伤害 / DoT / 歌估值。
- `Decision/` — 候选生成（`GreedyCandidates` 过车道、合法性、覆盖数）、选择规则、收益与安全规则。
- `Diagnostics/` — 只读诊断面与提交测量接缝。
- `Bard/` — 诗人职业共用规划：规划内核、机制与事实表、起手 / 序列类型。
- `loc/` — `zh-CN.json` / `en.json`：两份键集合必须一致。

## 直属文件

- `BardAiPackageEntry` — 唯一 `IRoutinePackage`，持有 `BardControl`；`CreateRotation` 只装配策略。
- `BardAiRotationEntry` — 唯一 rotation 组合入口（catalog / 起手 / lane resolver / 命令 / UI / `OnEnter`）。
- `BardAiSettings` — 控制面 schema：控件、热键、mutation、预设。
- `BardAiCommands` — 命名命令：`SuppressBurst` / `SuppressDot`（手动）与 `Troubadour` / `NaturesMinne` / `WardensPaean` / `ArmsLength`（时间轴拉动防御动作）；`SelectMitigation` 响应宿主群攻减伤请求。

## 运行时

默认：动作空间展开 + 约束集过滤 + 可插拔策略 + `SongPlan.Auto`（只服务恢复期）。选择规则由 `IPolicyProvider.TrySelect` 提供（默认 `GreedyPolicy`：依赖偏序 → 软裁少者 → 最大 Gain → 目录序号小者）。

- `BardResolver.ResolveGcd` / `ResolveOgcd`（`BardPolicy` 一行转发）：每帧一次刷新，两条 lane 共享同一份投影状态。`Refresh` 里是 `BardControl.Advance` → 设置同步 → 帧门 → `BardObservation.Refresh` / DoT 快照写回 → 安全层 → **`BardConstraintSource.ObservePrune` → 约束重建 → `BardConstraintScope` → `BardStateProjector.Project`（投影在最后）**；两条 lane 随后用那份 `_state` 走 `GreedyCandidates.Collect` → `IPolicyProvider.TrySelect` → `IntentBuild`。训练器 `RoutineHost.Project` 的投影在 `ObservePrune` 之前，顺序与生产相反；两处 `ObservePrune` 都只读 `BardObservation.State`、不读投影后的 `PlannerState`，所以这个差异不改变裁剪事实。
- L1 打分：直伤用 `BardRewardModel.DirectRewardOf`（四张事实表乘积）；DoT 用「刷新的有效跳数 × 新快照倍率 − 被覆盖的剩余跳数 × 旧快照倍率 − 不刷新的反事实基线」；绝峰箭再计灵魂之声存量。奖励乘段数（`HitsOf`）与档位威力（`PotencyOf`），有消费者端断言覆盖。
- 零威力动作（三件爆发开关、纷乱箭、三首歌）收益算术给不出正值，不走收益排序：`BardScheduler` 按排班项到点强制交出（`BardScheduleArbiter` 查事实表 → 目录 → `kernel.IsLegal`）。
- 第一槽叠 `kernel.IsLegalIgnoringConstraints`（复唱/射程/前提/织入槽/预拉）+ `BardCandidateGate` 的两道约束门（硬禁令 + 裁剪 ledger）；恢复期爆发开关作为**软裁剪**进 ledger。候选域里还有一条默认开启的职业机制 `Decision/PitchPerfectHoldRule`：oGCD 车道上只要「再攒一层还能涨档位、歌不会被切掉、目标可打」就把 `PitchPerfect` 剔出本帧候选（记 `HeuristicPrune`），到顶/歌末/目标不可打必交——这是机制不是可调策略，没有开关。
- 宿主每帧至多一次动作提交；每 GCD 周期至多 2 发 oGCD（与 `RemainingWeaveCapacity` 取小）。`HasCharge` 读复唱充能；`CanDeferSongCut(long costMs)` = `_songDeferralSpentMs + costMs <= SongCycleSlackMs`——让位预算只能吃到歌轴余量为止；`BardScheduleArbiter.MinWeaveSlotsToYield = 2` 要求本 GCD 至少两格。
- `BardTimeline` = 机制窗口 + `FightEndMs`，时刻优先 `BardState.TimelineElapsedMs`。爆发窗只读时间轴声明（`BardTimeline.BurstAllowanceAt`）：没有声明时 `InBurstWindow` 为真、`BurstWindowKnown` 为假，没有固定相位判据。
- 投影：`BardStateProjector.Project`（唯一入口）起点为 `BardPlanningKernel.EmptyUnknown`，字段清单见 [`docs/contracts/brd-projection-v1.md`](../../docs/contracts/brd-projection-v1.md) 与 `BardProjectionMatrix.Rows`。
- 目标：当前 + 最多两个 `focus`，寿命由 `TargetLifeEstimator` 估算；敌对动作对每个已用敌人各生成一条候选，收益按 `PlanEnemySlot.AoeCoverage` 乘覆盖数。
- 死亡/复活：`BardRecoveryController` 识别死亡边沿，按死前相位重置与恢复；`BurstSwitchesHeld` 期间爆发开关由 `BardPruneRules` 进 ledger 并被候选门剔除；恢复期不自带选招，换歌与补 DoT 仍走候选域。两条硬门：刚开完爆发的**补交门**（层数只从 `coda` 取，`NoCoda = -1` 表示这次恢复 RF 没亮过）与复活初期「还剩得住的 DoT 不重上」。
- 伶牙俐齿安全：`BardSafetyPolicy.TryGetForcedRefresh` 命中时直接改判为交出续期动作（设置驱动），设置值经 `ClampSafetyMs` 夹到 0–5 秒。
- 防御类零威力 oGCD（行吟 / 大地神的抒情恋歌 / 光阴神的礼赞凯歌 / 内丹 / 亲疏自行）不参与训练或伤害打分。内丹按设置项 `defensive_hp`（30% 默认、10–90）；其余四件由副本轴 `command` 节点按时刻请求（`BardControl.RequestDefensive` 三秒窗口，resolver 在候选域认领）；行吟也可由宿主自动群攻减伤触发。
- 预拉：`ExecutionWindow.PrePullOpenMs` 非 null 时交出的意图带 `prePull: true`，零威力动作开怪前不发。提交回执：`PendingSubmission` 在 `ExecutionHistory` 命中同 key 的 `Submitted` 才计 `SubmissionConsumed`。
- 内核视界 `long.MaxValue`，在线终止由死亡 / `CombatEndMs` / 投影出的空未知状态决定；约束重建用 `BardConstraintSource.ContributeMerged` 原子替换，`Owns` 按 `BardConstraintRoleMap` 的族表判定。

## 策略数据

`BardPolicy.Create` 只收 `BardPolicyOptions`（控制层、约束集、时间轴、`Schedule`、`Parameters`）。可调面是 `SchedulePlan` 的排班项：**团辅落点 `BurstHead` 现为 `101@0 / 118@1 / 25785@1 / 107@3`**（`Policy/SchedulePlan.cs:50-69`）。每件带织入槽 `WeaveSlot`：`BurstHeadStep(uint ActionId, int GcdOffset, int? GcdOffsetWhenHeadUnweavable = null, int WeaveSlot = 0)`（`SchedulePlan.cs:236`），到期时刻 = `_burstAnchorMs + EffectiveOffsetOf(gcd) + WeaveSlot × 600`（`Policy/BardScheduler.cs:791-794`，常量 `:143`，同槽按表序 `:769`）。默认四件全 `0`（`BardSchedulerWeaveSlotTests.TheProductionDefaultSitsInTheFirstSlot` 钉死）。歌轴：`BardSongCycle.DefaultCycleSlackMs = 1500`。`BardPolicyParameters` 只有三个执行面容差（`SongCutWeaveLeadMs = 800`、`BurstStepSkipGraceMs = 5_000`、`SongCutRetryMs = 1_000`），没有消费者的字段不许存在。PP 攒层是 `Decision/PitchPerfectHoldRule.cs` 的默认开启机制（在 `Decision/GreedyCandidates.Collect` 剔出 oGCD 候选），不是可调参数、不进 `BardPolicyParameters`。逐项依据见 [`docs/ai-acr/policy-values.md`](../../docs/ai-acr/policy-values.md)，机制与配对判决见 [`docs/ai-acr/negative-results.md`](../../docs/ai-acr/negative-results.md) 的 S4 节。

## 约定

1. 包不读文件、不读时钟、不持有 frame；评测只用回调期帧。
2. `BardJobFacts`（在 `src/AEAssist4.JobPack.Bard/`）为职业事实唯一源。
3. 一起改：`BardAction` 序号（append-only）与驱动它的动作事实表。
4. 设置读错抛 `SettingAccessException`；控件与热键必须在两份 loc 中都有文案。
5. 命名空间按层：`AEAssist.ACR.BardAI.{Runtime,Policy,Valuation,Decision,Diagnostics}`；职业共用规划在 `AEAssist.ACR.BardAI.Bard`。

## 其余关键文件

`Runtime/BardPolicyOptions.cs`；`Decision/BardCatalog.cs`；`Decision/BardExpectedGain.cs`（精确即时收益算术，`RefreshSlotGain` 回答"该不该续"）；`Decision/BardConstraintProfile.cs`（硬过滤 / 搜索排序 / 启发式裁剪）；`Decision/BardDecisionAudit.cs`；`Decision/ResourceDependency.cs`；`Decision/WeaveCapacityFact.cs`；`Decision/BardOpenerGate.cs`（这一段喝不喝药）；`Bard/BardOpenerExpectation.cs`；`Bard/BardDotRefreshGate.cs`（`RefreshDeadlineMs` 与 `DotRemaining` 读法）。

## 验证

```powershell
dotnet build src/AEAssist.ACR.BardAI
dotnet build AEAssist4.sln -c Experimental
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research
```
