# AEAssist.ACR.BardAI — 候选由约束集生成的诗人包

产物 `Output/<配置>/ACR/BardAI/BardAI.dll`（文件夹名=入口程序集名，`PackageId` 仍是 `AEAssist.ACR.BardAI`）；`RotationId = "ai.bard"`，100 级。最多 2 个 `focus` 目标（对称、只互相续 DoT），>2 时主目标 + AoE；快死目标不刷，DoT 黑名单按时间轴 `data_id` 屏蔽；支持死亡恢复；不做移动与低等级链。见 [`README`](../../docs/ai-acr/README.md)。

决策面只有一个出口：**候选由约束集生成 + 一个策略提供者接口**。`BardResolver` 把当前帧投影成合法候选与精确即时收益，宿主可以用 `IPolicyProvider` 注入显式策略；包内不装载任何模型。开窗与歌轴由 `Policy/` 数据提供（design §8.1、§20）；药水时点不在排班面，由 `BardPotionRule` 的起手期望判。

## 目录

- `Runtime/` — 一帧事实、跨帧记忆、恢复、执行与编排（`BardResolver` 是唯一的执行面）。
- `Policy/` — 策略数据面：`SchedulePlan` 排班项、`BardPolicyParameters` 标量、把排班变成「本帧交哪一件」的 `BardScheduler`（歌轴到点 / 窗头按 GCD）、`BardScheduleArbiter`（生产与评估共用），以及把两者压成 SHA-256 的 `ScheduleFingerprint`（报告用它定位「这次读数用的哪版排班」）。
- `Valuation/` — 职业动作目录、伤害 / DoT / 歌估值。
- `Decision/` — 候选生成（`GreedyCandidates` 只过车道、合法性、覆盖数、不持有清单）、选择规则、收益与安全规则。
- `Diagnostics/` — 只读诊断面与提交测量接缝。
- `Bard/` — 诗人职业共用规划：规划内核、机制与事实表、起手 / 序列类型。
- `loc/` — `zh-CN.json` / `en.json`：两份键集合必须一致。

## 直属文件

- `BardAiPackageEntry` — 唯一 `IRoutinePackage`，持有 `BardControl`；`CreateRotation` 只装配策略。
- `BardAiRotationEntry` — 唯一 rotation 组合入口（catalog / 起手 / lane resolver / 命令 / UI / `OnEnter`）。
- `BardAiSettings` — 控制面 schema：控件、热键、mutation、预设。
- `BardAiCommands` — 命名命令：`SuppressBurst` / `SuppressDot`（手动）与 `Troubadour` / `NaturesMinne` / `WardensPaean` / `ArmsLength`（时间轴拉动防御动作）。`SelectMitigation` 响应宿主的群攻减伤请求并选择行吟。

## 运行时

默认：动作空间展开 + 约束集过滤 + 可插拔策略 + `SongPlan.Auto`（只服务恢复期续歌）。选择规则由 `IPolicyProvider.TrySelect` 提供（默认 `GreedyPolicy`：依赖偏序 → 软裁少者 → 最大 Gain → 目录序号小者），可整体替换。

- `BardResolver.ResolveGcd` / `ResolveOgcd`（`BardPolicy` 一行转发）：每帧一次刷新，两条 lane 共享同一份投影状态。
- 每帧顺序：`BardControl.Advance` → 设置同步 → 帧门 → `BardObservation.Refresh` → `BardStateProjector.Project` → `BardConstraintSource.ObservePrune` → 约束重建 → `GreedyCandidates.Collect` → `IPolicyProvider.TrySelect` → `IntentBuild`。
- L1 打分：直伤用 `BardRewardModel.DirectRewardOf`（四张事实表乘积），DoT 用"刷新带来的有效跳数 × 新快照倍率 − 被覆盖剩余跳数 × 旧快照倍率 − 不刷新时的反事实基线"，绝峰箭再计灵魂之声存量（够 80 时按爆裂箭的边际价值兑现）。
- 零威力动作（三件爆发开关、纷乱箭、三首歌）收益算术给不出正值，所以它们不走收益排序：由 `Policy/BardScheduler` 按排班项到点强制交出（`BardScheduleArbiter` 查事实表 → 目录 → `kernel.IsLegal` 后直接给意图）。
- 第一槽叠 `kernel.IsLegalIgnoringConstraints`（复唱/射程/前提/织入槽/预拉）+ `BardCandidateGate` 的两道约束门（硬禁令 + 裁剪 ledger）；恢复期爆发开关作为**软裁剪**进 ledger，不手写在候选生成里。
- 宿主每帧至多一次动作提交；每 GCD 周期至多 2 发 oGCD（与本周期 `RemainingWeaveCapacity` 取小）。
- 资源与让位：`HasCharge(in PlannerState state, uint actionId)`（`Policy/BardScheduler.cs:715`）读复唱充能；`CanDeferSongCut(long costMs)`（`:470`）= `_songDeferralSpentMs + costMs <= SongCycleSlackMs`——**让位预算只能吃到歌轴余量为止**；`BardScheduleArbiter.MinWeaveSlotsToYield = 2`（`Policy/BardScheduleArbiter.cs:27`）要求本 GCD 至少两格：第一格交完美音调、第二格交歌切。
- `BardTimeline` = 机制窗口 + `FightEndMs`；时刻优先 `BardState.TimelineElapsedMs`。
- 爆发窗：只读时间轴声明（`BardTimeline.BurstAllowanceAt`）。没有声明就是不知道，此时 `InBurstWindow` 为真、`BurstWindowKnown` 为假；没有固定 120 秒相位判据。
- 投影：`BardStateProjector.Project`（唯一入口）起点为 `BardPlanningKernel.EmptyUnknown`，字段清单与来源见 [`docs/contracts/brd-projection-v1.md`](../../docs/contracts/brd-projection-v1.md) 与 `BardProjectionMatrix.Rows`。
- 目标：当前 + 最多两个 `focus`，寿命由 `TargetLifeEstimator` 估算；敌对动作对每个已用敌人各生成一条候选，收益按 `PlanEnemySlot.AoeCoverage` 乘群体覆盖数。
- 死亡/复活：`BardRecoveryController` 识别死亡边沿，按死前相位重置与恢复，资源重置；`BurstSwitchesHeld` 期间爆发开关由 `BardPruneRules` 登记进裁剪 ledger、被候选门剔除。恢复期不自带选招：换歌与补 DoT 仍走候选域。**恢复四件**：①死亡/复活两条边沿（死亡那一帧观测到的已是清空后的 buff，分类必须读上一帧，没有上一帧才退回当前帧）；②`BardDeathSnapshot` 死前相位快照；③复活后按歌复唱网格选第一首、补焦点缺的 DoT、量 `recoveryGcds` 并在对齐成立时给重锚点；④两条硬门——刚开完爆发就死的**补交门**（按「能叠多久 vs 会漂多久」算）与复活初期「还剩得住的 DoT 不重上」。**终章门**：补交门要读光明神的最终乐章层数，层数只从 `coda` 读数取（`NoCoda = -1` = 这次恢复 RF 没亮过），不猜。
- 伶牙俐齿安全：`BardSafetyPolicy.TryGetForcedRefresh` 命中时直接改判成交出续期动作（设置驱动，不训练），设置值经 `ClampSafetyMs` 夹到 0–5 秒。
- 防御类零威力 oGCD（行吟 / 大地神的抒情恋歌 / 光阴神的礼赞凯歌 / 内丹 / 亲疏自行）不参与训练或伤害打分。内丹按自身血量阈值触发（设置项 `defensive_hp`，30% 默认、10–90 滑块）；其余四件由副本轴上的 `command` 节点按时刻请求（`BardControl.RequestDefensive` 三秒窗口，resolver 在候选域里认领）。行吟也可由宿主的自动群攻减伤触发。
- 预拉：倒计时窗口内（`ExecutionWindow.PrePullOpenMs` 非 null）交出的意图带 `prePull: true`；零威力动作（歌 / 爆发开关）开怪前不发。
- 提交回执：交出不等于做到——登记 `PendingSubmission`，扫 `ExecutionHistory` 命中同 key 的 `Submitted` 才计 `SubmissionConsumed`。
- 内核视界：`new BardPlanningKernel(long.MaxValue)`，在线终止由死亡 / `CombatEndMs` / 投影出的空未知状态决定。
- 约束重建：`BardConstraintSource.ContributeMerged` 原子替换，`Owns` 按 `BardConstraintRoleMap` 的族表判定（`TagOf` 认得的所有裁剪来源都算自有），避免误删时间轴等生产者。
- 段数与档位威力：奖励模型同时乘以段数（`HitsOf`）与档位威力（`PotencyOf`），且必须有消费者端断言覆盖。

## 策略数据

`BardPolicy.Create` 只收 `BardPolicyOptions`（控制层、约束集、时间轴、`Schedule`、`Parameters`）。可调面是 `SchedulePlan` 的排班项：**团辅落点 `BurstHead` 现为 `101@0 / 118@1 / 25785@1 / 107@3`**（`Policy/SchedulePlan.cs:50-69`）。每件带织入槽 `WeaveSlot`：`BurstHeadStep(uint ActionId, int GcdOffset, int? GcdOffsetWhenHeadUnweavable = null, int WeaveSlot = 0)`（`SchedulePlan.cs:236`），到期时刻 = `_burstAnchorMs + EffectiveOffsetOf(gcd) + WeaveSlot × 600`（`Policy/BardScheduler.cs:791-794`，常量 `:143`，同槽按表序 `:769`）。**默认四件全 `0`**（`BardSchedulerWeaveSlotTests.TheProductionDefaultSitsInTheFirstSlot` 钉死）；搜索能找到「猛者第二格」但配对中性（+0.022 %、p=0.82）故不采纳——先验可被搜索复现，只是在 150 s 无上天木桩上拿不到可判定收益。歌轴：`BardSongCycle.DefaultCycleSlackMs = 1500`（周期 121 500，每首余量恒 1500）。`BardPolicyParameters` 只有五个标量——三个执行面容差（切歌织入余量 `SongCutWeaveLeadMs = 800`、排班项搁置时长 `BurstStepSkipGraceMs = 5_000`、歌切重问配额 `SongCutRetryMs`）与两个措施面 gate（`PpMinStacksToHold = 0`、`PpProcGuardMs = 0`，默认关），**没有消费者的字段不许存在**。逐项依据见 [`docs/ai-acr/policy-values.md`](../../docs/ai-acr/policy-values.md)。动作序号 `BardAction` 只追加、不重排。

## 约定

1. 包不读文件、不读时钟、不持有 frame；评测只用回调期帧。
2. `BardJobFacts`（在 `src/AEAssist4.JobPack.Bard/`）为职业事实唯一源。
3. 一起改：`BardAction` 序号（append-only）与驱动它的动作事实表。
4. 设置读错抛 `SettingAccessException`；控件与热键必须在两份 loc 中都有文案。
5. 命名空间按层：`AEAssist.ACR.BardAI.{Runtime,Policy,Valuation,Decision,Diagnostics}`；职业共用规划在 `AEAssist.ACR.BardAI.Bard`。

## 其余关键文件

- `Runtime/BardPolicyOptions.cs` — 策略装配入口纯值结构。
- `Decision/BardCatalog.cs` — 动作空间规范枚举（canonical id + 事实表 + 非被取代），不含价值判断。
- `Decision/BardExpectedGain.cs` — 精确即时收益算术（只做威力与 DoT 差值，不打包）。
- `Decision/BardConstraintProfile.cs` — 三种作用（硬过滤 / 搜索排序 / 启发式裁剪）各自的开关；`Decision/BardDecisionAudit.cs` — 逐动作审计计数。
- `Decision/ResourceDependency.cs` — 资源存续依赖偏序：换歌前把诗心出口前置到那一发换歌之前。
- `Decision/WeaveCapacityFact.cs` — 本 GCD 周期剩余可提交 oGCD 发数的合成事实，作选择的显式入参。
- `Decision/BardOpenerGate.cs` — 起手期望剩下的唯一落点：这一段喝不喝药。
- `Bard/BardOpenerExpectation.cs` — 起手 plan key → 目标拍数。
- `Bard/BardDotRefreshGate.cs` — 只留 uptime 地板常量 `RefreshDeadlineMs` 与 `DotRemaining` 的读法；"该不该续"由 `Decision/BardExpectedGain.cs` 的 `RefreshSlotGain` 回答（快照差价），这里不再有第二份判据。

## 验证

```powershell
dotnet build src/AEAssist.ACR.BardAI
dotnet build AEAssist4.sln -c Experimental
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research
```
