# AEAssist.ACR.BardAI — 两层架构的诗人包

产物 `Output/ACR/AEAssist.ACR.BardAI/AEAssist.ACR.BardAI.dll`；`RotationId = "ai.bard"`，100 级。最多 2 个 `focus` 目标（对称、只互相续 DoT），>2 时主目标 + AoE；快死目标不刷，DoT 黑名单按时间轴 `data_id` 屏蔽；支持死亡恢复；不做移动与低等级链。见 [`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)。

决策分两层：**L1 贪心执行层**按精确即时收益在合法候选里选当前最值的一个动作与目标；**L2 指挥层**只输出 12 个二值位（Fire 组直接触发、Release 组放行/Hold），不选动作。

## 目录

- `Runtime/` — 一帧事实、跨帧记忆、恢复、执行与编排（含 `BardTwoLayerResolver`）。
- `Valuation/` — 职业动作目录、伤害 / DoT / 歌估值。
- `Decision/` — L1 贪心（收益、候选、执行器）、L2 指令（位图、组表、判定、映射）、学习面（特征与位策略）与安全 / 防御规则。
- `Diagnostics/` — 只读诊断面与提交测量接缝。
- `Bard/` — 诗人职业共用规划：规划内核、机制与事实表、起手 / 序列类型。
- `loc/` — `zh-CN.json` / `en.json`：两份键集合必须一致。

## 直属文件

- `DirectivePolicyResource` — 嵌入的 L2 位策略（`directive-policy.txt`）与启动装载；读不出来直接让装配失败，因为那等于指挥层整段消失。产物由 `two-layer-train --teacher=g1` 落盘。
- `BardAiPackageEntry` — 唯一 `IRoutinePackage`，持有 `BardControl`；`CreateRotation` 只装载位策略。
- `BardAiRotationEntry` — 唯一 rotation 组合入口（catalog / 起手 / lane resolver / 命令 / UI / `OnEnter`）。
- `BardAiSettings` — 控制面 typed schema：控件、热键、mutation、预设。
- `BardAiCommands` — 命名命令：`SuppressBurst` / `SuppressDot`（手动）与 `Troubadour` / `NaturesMinne` / `WardensPaean` / `ArmsLength`（时间轴拉动防御动作）。

## 运行时

默认：L1 贪心 + L2 位策略（嵌入的 `directive-policy.txt`）+ `SongPlan.Auto`（只服务恢复期续歌）。

- `BardTwoLayerResolver.ResolveGcd` / `ResolveOgcd`（`BardPolicy` 一行转发）：每帧一次刷新，两条 lane 共享同一份投影状态与同一次位判定。
- 每帧顺序：`BardControl.Advance` → 设置同步 → 帧门 → `BardObservation.Refresh` → `BardStateProjector.Project` → 约束重建 → 死亡/复活边沿 → L2 位 → `GreedyExecutor` 选动作 → `IntentBuild`。
- L1 打分：直伤用 `BardRewardModel.DirectRewardOf`（四张事实表乘积），DoT 用"新增有效跳数 × 新快照倍率 − 被覆盖剩余跳数 × 旧快照倍率 − 不刷新时的反事实基线"，绝峰箭再计灵魂之声存量（够 80 时按爆裂箭的边际价值兑现）。
- 零威力动作（三件爆发开关、纷乱箭、三首歌）L1 不估值，只在 L2 对应组为 Fire 时先打；填充 GCD 永不被 Hold。
- 起手期望门：`BardOpenerGate` 只表达"第 N 拍开完双团辅、这瓶药喝不喝"这个期望，不写死序列。第 N 拍之前把猛者 / 战斗之声 / 光明神的最终乐章从候选域里剔掉（`GreedyCandidates.Collect` 的 `opener.Holds` 门），过了第 N 拍立即退回稳态。拍数由 `BardAiSettings.Opener` 的设置值经 `BardOpenerExpectation.For` 换算，序数 = 当前 GCD 周期 − 首个战斗 GCD 周期 + 1（`GcdCycleTracker.Cycle` 单调不复位，必须减基址）。
- 第一槽叠 `kernel.IsLegal`（复唱/射程/前提/织入槽/预拉）+ `BardControl` 约束集 + 外部时间轴窗禁 + 换歌门；恢复期爆发开关在候选域里被剔除。
- 宿主每帧至多一次动作提交；每 GCD 周期至多 2 发 oGCD（`MaxWeavesPerCycle`，与本周期 `RemainingWeaveCapacity` 取小）。
- `BardTimeline` = 机制窗口 + `FightEndMs`；时刻优先 `BardState.TimelineElapsedMs`。
- 投影：`BardStateProjector.Project` 起点为 `BardPlanningKernel.EmptyUnknown`，字段清单与来源见 [`docs/contracts/brd-projection-v1.md`](../../docs/contracts/brd-projection-v1.md) 与 `BardProjectionMatrix.Rows`。
- 目标：当前 + 最多两个 `focus`，寿命由 `TargetLifeEstimator` 估算；敌对动作对每个已用敌人各生成一条候选，收益按 `PlanEnemySlot.AoeCoverage` 乘群体覆盖数。
- 死亡/复活：`BardRecoveryController` 识别死亡边沿，按死前相位重置与恢复，复活 10 秒内不重上已有 DoT，资源重置；`BurstSwitchesHeld` 期间爆发开关被候选域剔除。恢复期不自带选招：换歌与补 DoT 仍走 L1 的候选域，控制器只提供读数与三条硬规则（DoT 门、`RecoverySongDeferred`、120 秒预算）。
- 伶牙俐齿安全：`BardSafetyPolicy.MustRefresh(in BardState, long)` 命中时 L1 直接改判成交出伶牙俐齿（不投票、加价也不行），设置值经 `ClampSafetyMs` 夹到 0–5 秒。
- 防御类零威力 oGCD（行吟 / 大地神的抒情恋歌 / 光阴神的礼赞凯歌 / 内丹 / 亲疏自行）：威力为 0，L1 的收益算术永远选不中，**完全不训练**，由 `BardDefensiveRules` 与命名命令两条来源改判——内丹按自身血量阈值（设置项 `defensive_hp`，30% 默认、10–90% 滑块），其余四件由副本轴上的 `command` 节点按时刻拉动（`BardControl.RequestDefensive` 三秒窗口，resolver 在候选域里认领）。
- 预拉：倒计时窗口内（`ExecutionWindow.PrePullOpenMs` 非 null）交出的意图带 `prePull: true`；零威力动作（歌 / 爆发开关）开怪前不发。
- 提交回执：交出不等于做到——登记 `PendingSubmission`，扫 `ExecutionHistory` 命中同 key 的 `Submitted` 才计 `SubmissionConsumed`。
- 内核视界：`new BardPlanningKernel(long.MaxValue)`，在线终止由死亡 / `CombatEndMs` / 投影出的空未知状态决定。
- 约束重建：`BardConstraintSource.ContributeMerged` 原子替换，`Owns` 按精确来源四档判定，避免误删时间轴等生产者。
- 段数与档位威力：奖励模型同时乘以段数（`HitsOf`）与档位威力（`PotencyOf`），且必须有消费者端断言覆盖。

## 没有基因组

生产侧没有可调参数集：`BardPolicy.Create` 只收 `BardPolicyOptions`（控制层、约束集、时间轴、L2 模型）。唯一的学习产物是 L2 的 `DirectiveNet`（`Resources/directive-policy.txt`），动作序号 `BardAction` 只追加、不重排。

## 约定

1. 包不读文件、不读时钟、不持有 frame；评测只用回调期帧。
2. `BardJobFacts` 为职业事实唯一源。
3. 一起改：`BardAction` 序号（append-only）、`BardDirectiveGroup` 与位表、`DirectiveFeatures` 的维度。
4. 设置读错抛 `SettingAccessException`；新增控件/热键必须补齐两份 loc。
5. 命名空间按层：`AEAssist.ACR.BardAI.{Runtime,Valuation,Decision,Diagnostics}`；职业共用规划在 `AEAssist.ACR.BardAI.Bard`。

## 关键文件

- `Runtime/BardPolicy.cs` — 装配与转发：对外统一接口，转发至 `BardTwoLayerResolver`。
- `Runtime/BardPolicyOptions.cs` — 策略装配入口纯值结构。
- `Runtime/BardTwoLayerResolver.cs` — 两层执行面：刷新、投影、约束、安全层、织入预算、位策略与提交。
- `Runtime/BardStateProjector.cs` — world → `PlannerState` 的唯一投影入口。
- `Decision/BardExpectedGain.cs` — L1 的精确即时收益算术。
- `Decision/GreedyCandidates.cs` — 候选域（车道、位过滤、覆盖数、合法性，以及起手期望 / 诗心层数两道形状门）。
- `Decision/GreedyExecutor.cs` — 选择与并列规则（资源存续依赖偏序 → Fire 优先 → 最大 Gain → 目录序号小者）。
- `Decision/ResourceDependency.cs` — L1 资源存续依赖偏序：换歌前把诗心出口前置到那个换歌 Fire 之前。
- `Decision/WeaveCapacityFact.cs` — 本 GCD 周期剩余可提交 oGCD 发数的合成事实，作 L1 选择的显式入参。
- `Decision/BardOpenerGate.cs` — 起手期望门：第 N 拍之前压住双团辅与猛者，过期即退回稳态。
- `Bard/BardOpenerExpectation.cs` — 起手 plan key → 目标拍数，以及拍数上的猛者窗 / 团辅拍 / 过期判定。
- `Bard/BardPitchPerfectGate.cs` — 诗心层数门：未满层且切歌前还落得下下一拍时不进候选域（2026-11-10 接回 L1）。
- `Decision/BardDirective.cs` — 12 位指令位图与掩码。
- `Decision/BardDirectiveGroups.cs` — 组表（Fire 组 / Release 组与动作映射）。
- `Decision/DirectiveFeatures.cs` — 55 维特征（42 状态 + 13 Gain）。
- `Decision/DirectiveNet.cs` — 12 头线性位策略与纯文本权重往返。
- `Decision/BardSafetyPolicy.cs` — 安全层规则（用户设置驱动，不参与训练）。
- `Decision/BardDefensiveRules.cs` — 防御类零威力 oGCD 的硬性触发规则（血量阈值，不参与训练）。
- `Diagnostics/BardDiagnostics.cs` — 只读诊断面与提交测量接缝。

## 验证

```powershell
dotnet build src/AEAssist.ACR.BardAI
dotnet build AEAssist4.sln -c Experimental
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval two-layer --allow-research
```

参考：[`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)。
