# AEAssist.ACR.BardAI — 模型臂默认的诗人包

产物 `Output/ACR/AEAssist.ACR.BardAI/AEAssist.ACR.BardAI.dll`；`RotationId = "ai.bard"`，100 级。最多 2 个 `focus` 目标（对称、只互相续 DoT），>2 时主目标 + AoE；快死目标不刷，DoT 黑名单按时间轴 `data_id` 屏蔽；支持死亡恢复；不做移动与低等级链。见 [`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)。

## 目录

- `Ai/Runtime/` — 一帧事实、跨帧记忆、恢复、执行与编排。
- `Ai/Decision/` — 候选判据、双焦点仲裁、评分器之后的安全层、开关枚举。
- `Ai/Search/` — 束搜索、rollout、oGCD 集合与搜索请求；rollout 的逐动作表是定长内联数组（`ActionFloatTable` / `ActionByteTable`，`[InlineArray]`），复制不分配。
- `Ai/Valuation/` — 职业数据、伤害 / DoT / 歌 / 窗估值、参数集。（D3 影子价格与 D4 续期价值两条研究臂已在 R4.3 删除。）
- `Ai/Diagnostics/` — 只读诊断面与训练器接缝。
- `loc/` — `zh-CN.json` / `en.json`：控件、热键、动作文案；两份键集合必须一致。

## 直属文件

- `BardAiPackageEntry` — 唯一 `IRoutinePackage`，兼 `ICombatRoutinePackageHost`；持有 `BardControl`，重载后开关仍在。
- `BardAiRotationEntry` — 唯一 rotation 组合入口（catalog / 起手规则 / 两条 lane 的 resolver / 命令 / `UI` / `OnEnter`）；`Create` 取 `ICombatTimeline` 快照，缺省 `BardTimeline.Empty`，每帧检查换轴。
- `BardAiSettings` — 控制面 typed schema：控件、热键、mutation、预设、浮层窗格。
- `BardAiCommands` — 命名命令 `SuppressBurst` / `SuppressDot`：mutation 写固定值，`lock_seconds` 由命令读成剩余秒。

## 运行时

默认：束搜索（8 槽 / 束宽 8）+ `WindowPlan.Auto` + `SongPlan.Auto`；排序只有模型评分器一条通道。

- `BardResolver.ResolveGcd` / `ResolveOgcd`（`BardPolicy` 同名一行转发）：`Refresh` 每帧一次；两条 lane 读同一份 `BardState` 与同一个 `BardSequenceDecision`；`_refreshedAtMs`、`_searchAtMs` 两道门在 `BardDecisionLoop`，每帧一次搜索。
- 排序只读 `BardDamageModel.ObjectiveDamage`（纯伤害 + 团辅 θ）；唯一可训输入是 `BardPolicy.Tuning`（10 维），不读旧 388 维权重；阈值 `score > 0`。`BardDiagnostics` 只留 oGCD 提交测量的接缝（旧的 `CurrentIntent` 派生标签已在 X2 删除）。
- 第一槽叠 `view.Ready` + `BardControl` 禁用判据，后续槽用 `BardRollout.CanUse`：玩家控制、DoT 黑名单、复活保护绕不过去。
- 宿主每帧至多一次动作提交；每槽至多 2 发 oGCD（`OgcdPerSlot`，默认 2；训练器 `--ogcd-per-slot=` 只做 D6 结构扫描）。oGCD 是集合分支：`CollectOgcdOptions` 生成 0–2 发，只有第一槽多分支（`OgcdOptionSlots=1`）；第二发由下一帧提交。
- `BardTimeline` = 窗（`Untargetable` / `Invulnerable` / `ActionLocked`）+ `FightEndMs`；由 `ICombatTimeline` 快照经 `BardTimelineAdapter` 构造，缺省 `Empty`；时刻优先 `BardState.TimelineElapsedMs`。
- 投影：`BardPlannerBridge.Project` 把一帧翻成 `PlannerState`，起点是 `BardPlanningKernel.EmptyUnknown`（0 层复唱 + `Unknown` 戳、量谱一个槽不写、`CombatEndMs` 留未知），**不**走训练夹具的 `CreateStart`。字段清单与每行的来源/已知性/消费者见 [`docs/contracts/brd-projection-v1.md`](../../docs/contracts/brd-projection-v1.md) 与 `BardProjectionMatrix.Rows`。`GcdRemainingMs` / `AnimationLockRemainingMs` 读不到时**同时**写 `UnknownMs` 与 `GcdRemainingUnknown` / `AnimationLockUnknown`（哨兵 `long.MinValue <= 0`，只写数值会被 `IsGcdReady` 读成"已就绪"）。缺口记在 `ProjectionGaps`，只在会改变决策时出现。
- 目标：当前 + 最多两个 `focus` 的 `BardTarget`，每目标两条 DoT；寿命由 `TargetLifeEstimator` 估，DoT 定价按 `min(15, floor(寿命/3s))` 剪；两个焦点各跑一次搜索，次焦点只取 DoT 首格且须高于当前目标首格；选中目标写 `BardSequenceDecision.Target`，执行用显式 ObjectId。
- 死亡/复活：`BardRecoveryController` 识别 `IsDead` 边沿，按死前 `BardBurstPhase` 记 `BardDeathSnapshot`，死亡清空计划与搜索缓存；`BurstJustOpened` 压到下一周期，复活 10 秒内不重上已有 DoT，歌重起、资源从 0 重建。
- 首动作 token（§5.2 ①②）：`BardResolver.Refresh` 末尾 `SignFirstIntent` 每帧从 `BardPlannerBridge.TryReadFirstIntent` 重签一张 `PlanFirstIntentToken`，**版本每帧 +1**（上一帧的 token 必然版本不符 ⇒ 结构上无法跨帧沿用）；死亡当帧走 `InvalidateFirstIntent`。`ResolveGcd` 一进门就问 `PlanFirstIntentGate.MustYield`：首动作是 oGCD 时 GCD lane 返回 `NoDecision` 并置 `LastGcdYieldedToFirstIntent`，反过来不让（GCD 一发占掉 GCD 槽与动画锁，oGCD 不占）。空/过期/版本不符的 token 一律回 `Free`，行为与没有 token 相同。
- **`Own` 档决定选招，不只是"允许出手"（R4.3）**：让路门是否定式的（本 lane 不出手），"该出哪一手"要靠 `TryResolveFirstIntent` 才真的由方案决定。两条 lane 各有一个 `Own` 分支，位置在恢复扫描之后、`_decision.Select` 之前；命中时置 `LastGcd/OgcdFromFirstIntent` 且把 `LastGcd/OgcdScore` 写成 `NaN`——**没经过搜索就不许报搜索分**，否则读数会显示"搜索选了这一发"而实际是 token 指定的。**目标不许伪造**：`BardPlannerBridge.TryResolveTarget` 只把 `PlanTargetId` 换成 `ObjectId`，真正的 `BardTarget` 由 `FindTarget` 从观测层三个槽（当前 + 两个焦点）里取——DoT 剩余只存在于观测层，凭投影造目标会让"复活后不重上 DoT"的门读到 0 剩余而失效。拒绝理由写进 `LastIntentRejectReason`（`unknown-action`/`wrong-lane-kind`/`burst-switch-held`）：首动作被拒时两条 lane 都会**静默**退回搜索，症状是"方案说先打 X、实际打了 Y"，没有这个读数就只能靠打断点猜。**交出去必须划掉这一步**：两条 `Own` 分支命中后都调 `BardPlannerBridge.ConsumeFirstIntent()`（内部 `_cache.Store(entry.AdvanceCursor())`）。少了它，同一条方案会在它的**整个视界**里每帧重签同一发——视界两秒 = 三到四发 GCD，症状是"方案说先补伶仃、连补三次"。这个缺陷长期没被发现，是因为视界到点会整体换方案，把它盖住了；`AConsumedStepIsNotSignedAgainOnTheNextFrame` 用二十秒视界 + 跨过一格 GCD 才撞得出来（两秒视界或只推进几百毫秒都会让测试假绿，分别被"越过视界"和"GCD 未就绪"两条独立判据挡住）。
- **桥给内核的构造期视界是 `KernelHorizonMs = long.MaxValue`，不是 `EventHorizonMs`。** 内核把 `state.NowMs >= horizonMs` 当终止（"终止状态没有任何合法动作"），而投影的 `NowMs` 是战斗绝对毫秒——填 2000 会让战斗打过 2 秒后**每个动作都判不合法**、token 永远签不出来，且没有任何读数报警。在线终止由死亡 / `CombatEndMs` / 每次搜索显式的 `EventHorizonMs`（`PlanDeadlineSearch.Run` 与 `AdvanceToNextEvent` 的实参）决定。
- **执行回路交出的 `next` 仍然是丢弃的，这是如实保留的缺口，不要"顺手接上"。** 2026-10-30 试过：采用 `loop.Next` 并让 `AdvanceToNextEvent` 让路之后，回路**一步都执行不了**（`attempts=20 adopted=20 steps=0 outcome=NeedsPlan reason=StalePlan`），而 `PlansAdopted` 每帧 +1 让读数看起来完全正常。根因是前提互斥：`AdvanceThroughOneEvent` 每帧第一步 `Project(...)` 把 `NowMs` 钉在本帧，而缓存里的方案建在上一帧锚点上、推进步是**绝对**时刻；`PlanExecutionLoop.StepAdvance` 用内核在当前状态重导出下一事件，与方案记的时刻不等即判 `LateArrival` + `StalePlan`。要接上必须先决定哪一边让步（同一帧内连续执行到追上时间 / 投影在方案视界内不重置 `NowMs`），是设计决定而不是一处 `if`。详见 `docs/ai-acr/negative-results.md` §20。
- **回路的执行与出口档必须有读数转发。** `BardPlannerBridge` → `BardResolver` → `BardPolicy` 三层各转发 `LoopStepsExecuted` / `LoopProvisionalExecutions` / `LoopConclusiveExecutions` / `LastLoopOutcome` / `LastLoopReplanReason`。在加这五个之前，回路自己的 `StepsExecuted` 与出口档在包外**一个读者都没有**——上面那条缺口能藏那么久，正是因为它不可观测。`PlanFirstIntentTests.ThePlanLoopProducesPlansButItsStepsAreDiscarded` 钉住缺口的存在（含 `StalePlan` 这个指纹）：它变红时先查清是"谁真的把回路接上了"还是"方案都产不出来了"，两种情况的处置相反。
- 约束重建：`BardConstraintSource.ContributeMerged` 一次原子替换（暂存集贡献 → 保留 `!Owns(source)` 的逐条 → 追加 → 一次 `ReplaceAll`），`Owns` 按**精确来源**四档判，不按 `ai.bard:` 前缀（前缀属于整包，会误删时间轴窗口/义务等第二个生产者）。装不下时 `full > 0` 由 `_diagnostics.NoteConstraintOverflow` 记成可观测读数。
- 搜索口径（R3.1）：`PlanDeadlineSearch` 的**推进边**必须用 `kernel.RewardOfTransition(node.State, default, advanced, fromMs, toMs)` 结算跨过的被动——默认动作 `ActionId == 0`、`IsWait == false`，`BardRewardModel.DirectRewardOf(0)` 返回 0，所以这个调用恰好只返回被动，与 `PlanIndependentReplay` 同一表达式。**动作边**展开前必须独立过 `IsLegal`（`Apply` 更宽松，复唱组没充能仍可能返回 true ⇒ 交出重放器会拒绝的轨迹）。结果里 `Score` **始终是重放可复现的 ledger 数**，`EstimatedTotal` 才是含叶值估值的比较分；`Feasibility` 三态只在 `DomainComplete` 时才允许给出 `Feasible`/`ProvenInfeasible`，否则一律 `Unknown`（"没找到"不许冒充"不存在"）。前沿空的归因按 `PlanSearchTruncation` 分档，`Exhausted` 只在三个维度都没截断时成立。
- 模型产物（R4.2）：`src/AEAssist.ACR.Shared/Planning/` 下的 `PlanFeatures`（68 维定序特征表）/`PlanMlp`/`PlanModelBundle`/`PlanModelBundleLoader`/`LoadedPlanModel`/`PlanModelBundleSerializer` 是一套**冻结产物**的载体。判据只有一处 —— `PlanModelBundle` 只保存字段（属性全可空），`PlanModelBundleLoader.Inspect/Load` 是唯一判定者，`LoadedPlanModel` 构造函数私有（只有 loader 能造）。**别把校验写回产物构造器**：那样 loader 里的分支就永远是死代码，"看起来在检查、实际是装饰"。黄金向量必须是导出时用同一套前向算出来的，加载时强制要 `MissingInput` 与 `Saturated` 各至少一条，容差用装载环境声明的而不是产物自报的。**包启动接线仍未做**（`Load` 今天没有任何生产调用方，`BardAiPackageEntry.CreateRotation` 也没有加载模型的路径），所以"坏产物会让 ACR 不启动"仍不成立。

## 基因组

基因组是 `BardTuning` 的 10 维：`BardPolicy.Create(float[])` 只接受 10 维，生产传 `BardTuning.Prior`；旧 388 维布局的解码已删除（X1），其它长度一律抛。

- 9 维接进决策：θ → `ObjectiveDamage` / `WindowScore`；`DotRefreshRatio` / `ApexHoldForWindowMs` / `PitchPerfectSlackMs` → 三道资格门；`WindowGateLeadMs` / `WindowDeadZone` → `BardWindowPlanner`；两个溢出价 → `BardRollout`；`OgcdSetBranches` → `CollectOgcdOptions`。`DotRefreshWindowMs` 是**死训练维**（X4 推迟）：只经 `BardValuation.FromTuning` 夹取后存进 `BardValuation`，包内没有消费者；基因组槽位保留只为兼容。
- `FromWeights` / `ToWeights` 只认 10 维；训练器 `LoadWeights` 同样只认 10 维，其它长度抛。
- 全 0 的 10 维 = `default(BardTuning)`，按先验处理（构造守卫），不是合法基因组；搜索范围 θ ≥ 0.5。要证明参数活着用极端值（θ = 4、`ApexHoldForWindowMs` = 10 000）。
- `BardTuning` 字段顺序只追加、不重排；`BardAction` 序号同样 append-only。权重哈希不进包，`ProfileHash` 由轨迹携带。
- 估值只在 `BardValuation` 夹取一次：**唯一入口 `FromTuning`**（只读 `DotRefreshWindowMs`）。

## 约定

1. 包不读文件、不读时钟、不持有 frame；评测只用回调期帧。
2. `BardJobFacts`（`src/AEAssist.ACR.Shared/BardJobFacts.cs`，链接进包）是职业事实（GCD / 歌 / DoT / 威力）的唯一源；包内旧常量是它的别名。
3. 一起改：`BardTuning` 字段顺序 / 长度校验、`BardAction` 序号（都 append-only）。
4. 设置读错抛 `SettingAccessException`；包不 try/catch，也不回退成“没关”；加控件/热键必须补两份 loc。
5. 目录不参与命名空间：`namespace AEAssist.ACR.BardAI.Ai;` 覆盖 `Ai/`；新增类型同步本文。
6. 文档只写现状；过时的开关、读数直接删除。

## 关键文件

- `Ai/Runtime/BardPolicy.cs` — 装配与转发：构造组件与读数，`ResolveGcd` / `ResolveOgcd` 转给 `BardResolver`。
- `Ai/Runtime/BardPolicyOptions.cs` — 策略装配的唯一入口（`BardPolicy.Create` 收的纯值，初值即出厂行为）：束深 / 束宽 / `OgcdPerSlot` / `GcdBranches` 四个结构整数（D6，默认 8/8/2/6）+ 开窗 / 歌轴 / 安全冗余。
- `Ai/Runtime/BardDecisionLoop.cs` — 搜索 / 选招 / 开窗；每帧一次的刷新与搜索缓存。
- `Ai/Search/BardSequenceSearch.cs` — 束搜索核心：`Decide(in BardSearchRequest)`、`Expand`、`CollectGcdCandidates`；四个结构整数从 `BardSearchSettings` 进（束深 / 束宽 / `OgcdPerSlot` / `GcdBranches`，默认 = 出厂常量；诊断面 `LastOgcdPerSlot` / `LastGcdBranches`）；叶子 `Damage + TerminalStock`（D3 价格层与 D4 价值层已在 R4.3 随两条研究臂删除，叶子不再有这两条分支）。
- `Ai/Valuation/BardSequenceValuation.cs` — 定价与候选资格（纯函数）：单发/团辅定价、`TerminalStock`、`LeafScore`。
- `Ai/Valuation/BardTuning.cs` — 唯一的可训参数集（10 维）；`FromWeights` / `ToWeights` 是基因组往返。
- `Ai/Decision/BardSafetyPolicy.cs` — 安全层：用户设置驱动、不训练；评分器之后触发时直接改判。
- `Ai/Decision/BardTargetArbiter.cs` — 双焦点仲裁与第一槽位图的唯一构造点。
- `Ai/Diagnostics/BardDiagnostics.cs` — 只读诊断面与 oGCD 提交测量接缝；不改决策。
- 其余见 [`decision-path.md`](../../docs/ai-acr/decision-path.md) 模块表。

## 验证

```powershell
dotnet build src/AEAssist.ACR.BardAI
dotnet build AEAssist4.sln -c Experimental   # 实验构建配置（X0 起不含实验臂源码）
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection `
  --allow-research
```

参考：[`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)；上一份计划（已完成）：[`2026-10-26-bard-ai-structure-and-leftovers.md`](../../docs/archive/plans/2026-10-26-bard-ai-structure-and-leftovers.md)。
