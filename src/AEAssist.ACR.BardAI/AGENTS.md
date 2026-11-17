# AEAssist.ACR.BardAI — 候选由约束集生成的诗人包

产物 `Output/ACR/AEAssist.ACR.BardAI/AEAssist.ACR.BardAI.dll`；`RotationId = "ai.bard"`，100 级。最多 2 个 `focus` 目标（对称、只互相续 DoT），>2 时主目标 + AoE；快死目标不刷，DoT 黑名单按时间轴 `data_id` 屏蔽；支持死亡恢复；不做移动与低等级链。见 [`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)。

决策面只有一个出口：**候选由约束集生成 + 一个策略提供者接口**。`BardResolver` 把当前帧投影成合法候选与精确即时收益，宿主可以用 `IPolicyProvider` 注入显式策略；包内不装载任何模型，也没有位策略、教师蒸馏与手写优先级门。开窗、歌轴顺序与药水时点由 `Policy/` 下的策略数据提供，见 `openspec/changes/autonomous-planning-acr/design.md` §8.1 与 §20。

## 目录

- `Runtime/` — 一帧事实、跨帧记忆、恢复、执行与编排（`BardResolver` 是唯一的执行面）。
- `Policy/` — 策略数据面：`SchedulePlan` 排班项、`BardPolicyParameters` 标量、把排班变成"这一帧交哪一件"的 `BardScheduler` 与 `BardScheduleArbiter`。
- `Valuation/` — 职业动作目录、伤害 / DoT / 歌估值（只保留威力算术）。
- `Decision/` — 候选生成（`GreedyCandidates` 只过车道、合法性、覆盖数）、选择规则、收益算术与安全 / 防御规则。
- `Diagnostics/` — 只读诊断面与提交测量接缝。
- `Bard/` — 诗人职业共用规划：规划内核、机制与事实表、起手 / 序列类型。
- `loc/` — `zh-CN.json` / `en.json`：两份键集合必须一致。

## 直属文件

- `BardAiPackageEntry` — 唯一 `IRoutinePackage`，持有 `BardControl`；`CreateRotation` 只装配策略，不装载任何模型。
- `BardAiRotationEntry` — 唯一 rotation 组合入口（catalog / 起手 / lane resolver / 命令 / UI / `OnEnter`）。
- `BardAiSettings` — 控制面 typed schema：控件、热键、mutation、预设。
- `BardAiCommands` — 命名命令：`SuppressBurst` / `SuppressDot`（手动）与 `Troubadour` / `NaturesMinne` / `WardensPaean` / `ArmsLength`（时间轴拉动防御动作）。

## 运行时

默认：动作空间展开 + 约束集过滤 + 可插拔策略 + `SongPlan.Auto`（只服务恢复期续歌）。选择规则由 `IPolicyProvider` 提供（默认 `GreedyPolicy`），架构里没有它的固定位置。

- `BardResolver.ResolveGcd` / `ResolveOgcd`（`BardPolicy` 一行转发）：每帧一次刷新，两条 lane 共享同一份投影状态。
- 每帧顺序：`BardControl.Advance` → 设置同步 → 帧门 → `BardObservation.Refresh` → `BardStateProjector.Project` → `BardConstraintSource.ObservePrune` → 约束重建 → `GreedyCandidates.Collect` → `IPolicyProvider.TrySelect` → `IntentBuild`。
- L1 打分：直伤用 `BardRewardModel.DirectRewardOf`（四张事实表乘积），DoT 用"新增有效跳数 × 新快照倍率 − 被覆盖剩余跳数 × 旧快照倍率 − 不刷新时的反事实基线"，绝峰箭再计灵魂之声存量（够 80 时按爆裂箭的边际价值兑现）。
- 零威力动作（三件爆发开关、纷乱箭、三首歌）收益算术给不出正值，所以它们不走收益排序：由 `Policy/BardScheduler` 按排班项到点强制交出（`BardScheduleArbiter` 查事实表 → 目录 → `kernel.IsLegal` 后直接给意图）。
- 第一槽叠 `kernel.IsLegalIgnoringConstraints`（复唱/射程/前提/织入槽/预拉）+ `BardCandidateGate` 的两道约束门（硬禁令 + 裁剪 ledger）；恢复期爆发开关作为**软裁剪**进 ledger，不再手写在候选生成里。
- 宿主每帧至多一次动作提交；每 GCD 周期至多 2 发 oGCD（与本周期 `RemainingWeaveCapacity` 取小）。
- `BardTimeline` = 机制窗口 + `FightEndMs`；时刻优先 `BardState.TimelineElapsedMs`。
- 爆发窗：只读时间轴声明（`BardTimeline.BurstAllowanceAt`）。没有声明就是不知道，此时 `InBurstWindow` 为真、`BurstWindowKnown` 为假；不再有固定 120 秒相位判据。
- 投影：`BardStateProjector.Project` 起点为 `BardPlanningKernel.EmptyUnknown`，字段清单与来源见 [`docs/contracts/brd-projection-v1.md`](../../docs/contracts/brd-projection-v1.md) 与 `BardProjectionMatrix.Rows`。
- 目标：当前 + 最多两个 `focus`，寿命由 `TargetLifeEstimator` 估算；敌对动作对每个已用敌人各生成一条候选，收益按 `PlanEnemySlot.AoeCoverage` 乘群体覆盖数。
- 死亡/复活：`BardRecoveryController` 识别死亡边沿，按死前相位重置与恢复，资源重置；`BurstSwitchesHeld` 期间爆发开关由 `BardPruneRules` 登记进裁剪 ledger、被候选门剔除（关掉裁剪档即可看到它们回到合法集）。恢复期不自带选招：换歌与补 DoT 仍走候选域。
- 伶牙俐齿安全：`BardSafetyPolicy.TryGetForcedRefresh` 命中时直接改判成交出续期动作（不投票、加价也不行），设置值经 `ClampSafetyMs` 夹到 0–5 秒。
- 防御类零威力 oGCD（行吟 / 大地神的抒情恋歌 / 光阴神的礼赞凯歌 / 内丹 / 亲疏自行）：威力为 0，收益算术永远选不中，**完全不训练**，由 `BardDefensiveRules` 与命名命令两条来源改判——内丹按自身血量阈值（设置项 `defensive_hp`，30% 默认、10–90% 滑块），其余四件由副本轴上的 `command` 节点按时刻拉动（`BardControl.RequestDefensive` 三秒窗口，resolver 在候选域里认领）。
- 预拉：倒计时窗口内（`ExecutionWindow.PrePullOpenMs` 非 null）交出的意图带 `prePull: true`；零威力动作（歌 / 爆发开关）开怪前不发。
- 提交回执：交出不等于做到——登记 `PendingSubmission`，扫 `ExecutionHistory` 命中同 key 的 `Submitted` 才计 `SubmissionConsumed`。
- 内核视界：`new BardPlanningKernel(long.MaxValue)`，在线终止由死亡 / `CombatEndMs` / 投影出的空未知状态决定。
- 约束重建：`BardConstraintSource.ContributeMerged` 原子替换，`Owns` 按精确来源四档判定，避免误删时间轴等生产者。
- 段数与档位威力：奖励模型同时乘以段数（`HitsOf`）与档位威力（`PotencyOf`），且必须有消费者端断言覆盖。

## 策略数据不是基因组

生产侧没有可调参数集，也没有神经网络权重：`BardPolicy.Create` 只收 `BardPolicyOptions`（控制层、约束集、时间轴、`Schedule`、`Parameters`）。可调面是 `SchedulePlan` 的排班项——歌轴顺序与切歌提前量、爆发窗头之后的开关排班、药水时点；`BardPolicyParameters` 只剩两个排班机制容差（切歌织入余量、排班项搁置时长），**没有消费者的字段不许存在**。动作序号 `BardAction` 只追加、不重排。

## 约定

1. 包不读文件、不读时钟、不持有 frame；评测只用回调期帧。
2. `BardJobFacts` 为职业事实唯一源。
3. 一起改：`BardAction` 序号（append-only）与驱动它的动作事实表。
4. 设置读错抛 `SettingAccessException`；新增控件/热键必须补齐两份 loc。
5. 命名空间按层：`AEAssist.ACR.BardAI.{Runtime,Policy,Valuation,Decision,Diagnostics}`；职业共用规划在 `AEAssist.ACR.BardAI.Bard`。

## 关键文件

- `Policy/SchedulePlan.cs` — 排班项：歌轴顺序与切歌提前量、爆发窗头之后的开关排班、药水时点。
- `Policy/BardPolicyParameters.cs` — 策略标量：只剩排班机制的两个容差（切歌织入余量、排班项搁置时长）。**没有消费者的字段不许存在**；判定条件不写常数，由收益算术算。
- `Policy/BardScheduler.cs` — 把排班表变成"这一帧交哪一件"的状态机（歌轴到点、窗头按 GCD 序号）。
- `Policy/BardScheduleArbiter.cs` — 排班项 → 目录项 → 合法性的唯一翻译层，生产与评估宿主共用。
- `Runtime/BardPolicy.cs` — 装配与转发：对外统一接口，转发至 `BardResolver`。
- `Runtime/BardPolicyOptions.cs` — 策略装配入口纯值结构。
- `Runtime/BardResolver.cs` — 执行面：刷新、投影、约束、安全层、织入预算与提交。策略以 `IPolicyProvider` 从宿主侧注入，包内不再有第二决策者。
- `Runtime/BardStateProjector.cs` — world → `PlannerState` 的唯一投影入口。
- `Decision/BardExpectedGain.cs` — 精确即时收益算术（只做威力与 DoT 差值，不打包）。
- `Decision/BardCatalog.cs` — 动作空间的规范枚举（canonical id + 事实表 + 非被取代），不含"哪个动作值得考虑"的判断。
- `Decision/GreedyCandidates.cs` — 动作空间的薄适配器：车道 × 合法目标 × 机制合法性 × 约束门 × 覆盖数放大；不持有候选清单。
- `Decision/IPolicyProvider.cs` — 策略接缝（`TrySelect`）；`Decision/GreedyPolicy.cs` 是默认实现。
- `Decision/GreedyPolicy.cs` — 选择规则（依赖偏序 → 软裁少者 → 最大 Gain → 目录序号小者），可整体替换而不触碰候选生成。
- `Decision/BardConstraintSource` 的四档硬来源 + `BardPruneRules` 的裁剪裁定 → `BardConstraintLedger` → `BardCandidateGate`。
- `Decision/BardConstraintProfile.cs` — 三种作用（硬过滤 / 搜索排序 / 启发式裁剪）各自的开关；`Decision/BardDecisionAudit.cs` — 逐动作审计计数。
- `Decision/ResourceDependency.cs` — 资源存续依赖偏序：换歌前把诗心出口前置到那一发换歌之前。
- `Decision/WeaveCapacityFact.cs` — 本 GCD 周期剩余可提交 oGCD 发数的合成事实，作选择的显式入参。
- `Decision/BardOpenerGate.cs` — 起手期望剩下的唯一落点：这一段喝不喝药。
- `Bard/BardOpenerExpectation.cs` — 起手 plan key → 目标拍数。
- `Decision/BardSafetyPolicy.cs` — 安全层规则（用户设置驱动，不参与训练）。
- `Decision/BardDefensiveRules.cs` — 防御类零威力 oGCD 的硬性触发规则（血量阈值，不参与训练）。
- `Decision/BardCandidateGate.cs` — 候选资格门：先裁剪（ledger）、后硬过滤（约束集），三档全关时恒放行。
- `Bard/BardDotRefreshGate.cs` — 只留续期收益算术（`NetGainAt` / `TickGainAt` / `DotRemaining`）；"该不该续"由收益回答。
- `Diagnostics/BardDiagnostics.cs` — 只读诊断面与提交测量接缝。

## 验证

```powershell
dotnet build src/AEAssist.ACR.BardAI
dotnet build AEAssist4.sln -c Experimental
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research
```

`--ai-run` 的一、二级判据本轮允许退化（M1 只改决策面，不动策略数据），但编译与 `test/AEAssist4.CombatRoutine.Tests` 必须全绿。

参考：[`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)。
