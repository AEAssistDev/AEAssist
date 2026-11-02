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

- `BardModelBundleResource` — 嵌入的值模型产物与启动装载：`ReadBundle`/`Accept`/`Load`/`RequireConsistentTopology`/`IsUsableForProduction`。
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
- **`Own` 档决定选招，不只是"允许出手"（R4.3）**：让路门是否定式的（本 lane 不出手），"该出哪一手"要靠 `TryResolveFirstIntent` 才真的由方案决定。两条 lane 各有一个 `Own` 分支，位置在恢复扫描之后、`_decision.Select` 之前；命中时置 `LastGcd/OgcdFromFirstIntent` 且把 `LastGcd/OgcdScore` 写成 `NaN`——**没经过搜索就不许报搜索分**，否则读数会显示"搜索选了这一发"而实际是 token 指定的。**目标不许伪造**：`BardPlannerBridge.TryResolveTarget` 只把 `PlanTargetId` 换成 `ObjectId`，真正的 `BardTarget` 由 `FindTarget` 从观测层三个槽（当前 + 两个焦点）里取——DoT 剩余只存在于观测层，凭投影造目标会让"复活后不重上 DoT"的门读到 0 剩余而失效。拒绝理由写进 `LastIntentRejectReason`（`unknown-action`/`wrong-lane-kind`/`burst-switch-held`）：首动作被拒时两条 lane 都会**静默**退回搜索，症状是"方案说先打 X、实际打了 Y"，没有这个读数就只能靠打断点猜。**交出去不等于做到了**：两条 `Own` 分支命中后**只登记** `PendingSubmission(Action, Key, FrameMs, IsGcd)` 并累加 `SubmissionHandedOut`，不划掉游标、也不 `RecordGcd`。游标要等 `ReconcilePendingSubmission` 在 `ICombatFrame.ExecutionHistory` 里看见**同键、`OccurredAtMs >= FrameMs`、`State == Submitted`** 的那一条才 `ConsumeFirstIntent()`（GCD 的记账仍由 `ObserveSubmittedGcds` 做，oGCD 在这里补 `NoteOgcdCommit`）。少了这一步，同一条方案会在它的**整个视界**里每帧重签同一发——视界两秒 = 三到四发 GCD，症状是"方案说先补伶仃、连补三次"；`AConsumedStepIsNotSignedAgainOnTheNextFrame` 用二十秒视界 + 跨过一格 GCD 才撞得出来（两秒视界或只推进几百毫秒都会让测试假绿，分别被"越过视界"和"GCD 未就绪"两条独立判据挡住）。反过来，**在返回意图时立刻划掉也是错的**：窗口关、`ValidateLive` 拒发、`Request=false` 三种情况下玩家根本没出手，划掉等于白送方案一步——`ARejectedSubmissionDoesNotConsumeThePlanStep` 用 `ValidateLive` / `Request` 两支钉住它（判据必须成对：交出数涨、消费数不涨、且下一帧再交同一发）。
- **当帧的执行历史看不到当帧的提交。** `CombatScheduler.ExecuteFrame` 先 `PackageView`（`:406`）后 `Resolve`（`:551`），所以回执最早下一帧可见；而调度器在 GCD 转好前根本不调 resolver，实际要跨过一格 GCD 才消化得到。写测试时"提交后立刻断言 `SubmissionConsumed == 1`"必然红，红的是这条时序，不是实现。
- **桥给内核的构造期视界是 `KernelHorizonMs = long.MaxValue`，不是 `EventHorizonMs`。** 内核把 `state.NowMs >= horizonMs` 当终止（"终止状态没有任何合法动作"），而投影的 `NowMs` 是战斗绝对毫秒——填 2000 会让战斗打过 2 秒后**每个动作都判不合法**、token 永远签不出来，且没有任何读数报警。在线终止由死亡 / `CombatEndMs` / 每次搜索显式的 `EventHorizonMs`（`PlanDeadlineSearch.Run` 与 `AdvanceToNextEvent` 的实参）决定。
- **生产 bridge 不模拟执行（§3.1 第 3 条，验收 2）。** `PlanExecutionLoop` 已从生产路径整体摘除：它的 `StepAction` 在真实宿主提交**之前**就 `Apply` 并推进游标，是"模拟执行冒充真实执行"。现在 `AdvanceThroughOneEvent` 只做"投影到本帧 → `RunPlannerLoop` 算一次 → 记下下一个机制边界"，`AdvanceToNextEvent` 交出的 `next` **只进 `LastEventKind` / `LastEventAtMs` 读数、不写回 `_state`**：`State` 与 `ProjectedState` 逐位相等、都停在当帧。搜索内部仍可 `Apply`/`AdvanceToNextEvent` 展开候选，结果只提取当前首步。**不要用 `LoopStepsExecuted` 的增长当接管成功的判据**——它恒为 0，正是因为生产不再执行回路的步。
- **每个决策帧都要算一次，`PlanReplanTrigger` 只回答"为什么"，并且不许加任何重算间隔下限。** `RunPlannerLoop` 里不能写 `if (!decision.ShouldReplan) return;`：版本判据（`PlanDeclaredVersions.Next` 忽略 `NowMs`/`*RemainingMs`）在同一世界的连续帧上恒定不变，于是搜索会被永久锁死，而 `PlanAttempts` 停在 0 读起来像"回路没开"。**同样不能写 `nowMs - _lastPlanAttemptMs < MinReplanIntervalMs` 这种节流**：方案的第一步取决于**这一刻**哪些动作合法，节流会让方案总是产出于 GCD 未就绪的那一帧（首步因此是 oGCD），等 GCD 转好时缓存里那份方案的首步仍然是 oGCD —— 两段相位错开，`DeferredReplans` 恒 0 而 `LastGcdFromFirstIntent` 恒假。实测（600 帧）节流 250 ms 时 `gcdFromPlan=0`；去掉后 **6 发**（`handed=25`）。**数覆盖率要数上升沿，不能数标志置真的帧数**：窗口关着时调度器不调 resolver，`LastGcdFromFirstIntent` 会停在上一发的 `true` 上，一整格 GCD（约 20 帧）都算真——我先用帧数数出 120，比真值大一个数量级，并据此差点摘掉旧 `Select`。上升沿读数：GCD 窗口开 144 帧、其中 **6 发** 来自方案；oGCD 11 发。回归 `TheOwnerSearchesOncePerFrameOnTheRealProjectedState` 判 `PlanAttempts == 20`（20 帧、**两条 lane 都调**，所以同时证明"同帧只算一次"）、`EveryDecisionFrameRunsOneSearchAndThereIsNoThrottle` 判"10 帧 = 10 次搜索 + `DeferredReplans == 0`"、`AGcdWindowThatIsOpenCanBeFilledFromThePlan` 判"GCD 窗口开着时必须能从方案签出 GCD"（**数上升沿**）。
- **首步是未来推进时必须等待，不许穿过去找动作（验收 3）。** `TryReadFirstIntent` 是 `var step = aligned.Steps[aligned.StepIndex]; if (step.IsAdvance) return false;`。跳过推进步等于替玩家决定"先做后面那个动作"，而那个时刻还没到。`AFutureAdvanceMakesTheLaneWaitInsteadOfSkippingAhead` 钉住它（变异验证：把跳步加回去该条单条红）。
- **搜索视界必须同时覆盖一格 GCD 与一整段 DoT 的可见收益。** `EventHorizonMs = 18 * BardJobFacts.GcdSlotMs`（45 000 ms = `GeneratedFacts.DotDurationMs`），`PlanMaxDepth` 必须同步 `2 * 18 * 3`（视界涨而深度不涨，深搜会在见到快照之前撞深度上限——同一缺陷换一侧）。两次改错都有读数：① 2 000 ms 那版注释写着"2 秒覆盖一个 GCD 周期"——而 `GcdSlotMs` 是 2 500，视界短于一格 GCD 时搜索**结构上**算不出"动作 → 转好 → 再动作"，方案首步几乎总是推进步，再叠加验收 3 的等待判据 ⇒ 每帧都在等待、`HasPlan` 几乎永远为假；② 7 500 ms（3 格）那版够装动作序列了，但**看不见 DoT 的整段收益**：一条 DoT 挂 45 秒、每 3 秒一跳，而 `PassiveValueOver`/`HorizonScore` 只算区间内的跳数，于是搜索眼里"挂 45 秒 DoT"只值 2 跳、系统性输给瞬发 GCD —— 实测 `--combat-run` 的 DoT 总威力从 1 780 塌到 375、GCD 种类从 9 塌到 5，`AiBardCombatRunTests`（伤害下界）与 `SimulatorBardScenarioTests`（两条 lane 各自的动作种数）一起转红。改这个常量时读 `BardJobFacts.GcdSlotMs`，不要写字面量；测试读 `EventHorizonMilliseconds`，不要复述数字。**加长视界不会挤掉方案产出**：800 µs 预算下 18 格仍是 `PlansAdopted` 每帧都成（`PlannerCoverageTests` 5/0、`gcdFromPlan` 24/24），代价是套件耗时 17 s → 36 s。**18 是唯一有原则的停点**（= `DotDurationMs / GcdSlotMs`）：19/20/21/22/24/26/30/48 格都扫过，18 之后的收益全部落在 `dot` 1 755–1 780 这一档噪声里，而 22–30 格的总威力反而从 22 260 回落到 22 125（视界越长、单节点越贵，看得远被算得糊抵掉一部分）。判据要的是"不短于一条 DoT"，不是"尽量长"。
- **在线搜索的状态估值曾经恒 `NaN`，让"最佳优先"整体退化成贪婪播种。** `BardPlannerBridge.EstimateReturnToGo` 链到 `BardRewardModel.TerminalValue`，而它**只对"战斗结束 / 过 `CombatEndMs` / 死亡"返回 0，其余一律 `NaN`**；`PlanDeadlineSearch` 的排序分因此全是 `NaN`，前沿堆把 `NaN` 排最后 ⇒ 交出去的方案逐位等于贪婪那一条。读数：34 071 次估值、34 071 次 `NaN`、`ComparisonUsedEstimate=False`；冷起点方案 `3562,0,3558,0,16495,0,36975,...` **一条 DoT 都没有**，唱了放浪神后退化成铁颚 ×18（ledger 6 655 → 3 093）。现在 `V` 为 `NaN` 时退回 `BardRewardModel.HorizonScore`（只结算已挂 DoT 的剩余跳数、**不猜未做的决策**，是下界不是 `V`）：cold `6655 → 7480`（DoT 0 → 12）、sung `3093 → 5965`、60 秒跑道 DoT 威力 **0 → 750**。不要改成常数（退化成"只比累计收益"）或 `s.NowMs`（交出一串纯推进步）。回归 `PlannerCoverageTests.TheSearchHeuristicReadsAFiniteValueOnARealStart`（7 → 8 条），变异回 `return terminal;` ⇒ `finite=0 of 600`。**`NaN` 在排序里不报错、只排最后**，所以任何把估值喂进比较器的路径都要有"读得出有限值"的回归。
- **投影里"读不到的事实"必须真的来自观测层，不能因为注释说没有就写 `Unlocked`。** `ProjectEnemyStatuses` 曾把 DoT 槽位的 `DotSnapshot` 写成 `PlanDotSnapshot.Unlocked`，注释理由是"观测层不报面板数"——而 `BardSessionMemory.ProjectDotSnapshots` 从 W1 起就在拍倍率（经 `BardObservation.SetDotSnapshotMultipliers` 写进 `BardTarget.Caustic/StormSnapshotMultiplier`）。未锁定会让 `BardRewardModel.TryResolveTickWindow` 返回 false ⇒ 奖励 NaN ⇒ 播种的 incumbent 被 `PlanDeadlineSearch` **静默丢弃** ⇒ `HasPlan` 恒假，而读数上只看到 `PlanAttempts` 在涨、`PlansAdopted` 为 0，**没有任何一处报错**。现在由 `LockDotSnapshot(statusId, nowMs, in target)` 只对 1200/1201 上锁，锁定时刻用观测时刻、暴击/直击填 `UnknownMilli`（填 0 会被读成"永远不暴击"）。回归 `TheProjectedDotSlotsCarryTheObservedSnapshotMultiplier`。
- **`owns-any-status` 有两个状态 id，别只读第一个。** 事实表里 `refulgent-arrow(7409)` 与 `shadowbite(16494)` 的前提是 `owns-any-status(3861, 128)`，世界侧 `SimulatedCombatWorld.Effects` 判"任意一条在身"。内核上一版只判 `condition.StatusId`（3861，鹰眼），于是"纷乱箭(107) → 辉煌箭(7409)"这一对**从未被枚举**——奖励模型把 3 段算得再准也没用，因为那一对根本不在候选里。症状只出现在端到端读数上（`--combat-run` 的"纷乱箭加成 0 段"）。
- **奖励模型要认"命中段数"，不只是静态威力。** `BardHitScalings.HitsOf(in state, actionId)` 与 `BardRewardModel.DirectRewardOf` 一起用，段数来自世界侧 `SimulatedActionSpecs.BardHitScalings` 的同一份声明（98 与 7409 在持有 128 时打 3 段）。`BardHitScalingParityTests` 逐条对账，并钉住"没有声明档位的动作恒 1 段"——否则族判据会把 AoE 也算成 3 段。**这是两件事**：段数让"3 段值钱"，`owns-any-status` 让"能打"，少任何一个这一对都不出现在轨迹里。
- **奖励模型还要认"档位威力"，它和段数是同一张表上的两条声明、两个方向。** `BardPotencyScalings.PotencyOf(in state, actionId, spec.Potency)` 给"一段值多少"，`BardHitScalings.HitsOf` 给"打几段"，两个都要乘。事实表里的 `Potency` 只是**基础档**：绝峰箭按灵魂之声线性取档（20→140、每点 +7、100→**700**，满资源被低估 5 倍）、完美音调按诗心 100/220/360（两头都错、相对顺序会翻）、返场余音按尾声种类数 700/800/1100、影噬箭/百首龙牙箭在纷乱箭下 300/220。**症状在 fidelity 上完全不可见**（三场逐位未变，它们走脚本回放），只在模拟器跑道上表现为"资源被囤着不用"（灵魂之声峰值 75 → 40、威力 +1 060、辉煌箭加成 0 → 2 段）。
- **对账测试必须有一条打在**消费者**上，不能只打在表上。** `BardPotencyScalingParityTests` 只验 `PotencyOf` 与世界侧一致；把 `DirectRewardOf` 里的 `PotencyOf` 换回裸 `spec.Potency` 做变异验证时，那三条**照样全绿**——表是对的、没人用它。所以另有 `BardRewardTests.TransitionRewardPricesTheDeclaredPotencyTier`，判据直接打在 `TransitionReward` 上手算绝对值（绝峰箭 700/140、完美音调 360/100）。这条变异下它红：`Expected: 700 / Actual: 140`。线性档还有一条边界：`soulVoice < 20` 时必须退回基础档，否则公式会算出 `140 − 7 × 20 = 0`。
- **让路必须以"对方现在真的接得住"为前提。** `PlanFirstIntentGate.MustYield(Route)` 的 `otherLaneCanSubmit` 由调用方传 `frame.ExecutionWindow.CanSubmitOgcd`。GCD lane 原来给 oGCD token **无条件**让路，实测 64 条 token 里 `canOgcd` 全为 false（冷启动 `weavesThatFit == 0`、动画锁未消），于是 GCD 白白空转：单场 GCD 24 发、整格空转 1 次。修好后 49 发、空转 0 次。**拿不到这个读数时传 `false`（不让路）**——让错的方向是不出手，比少插一发 oGCD 严重得多。`PlanFirstIntentTests` 的让路断言必须同时有"传 `true` 则让路"与"缺省不让路"两支，夹具要用停在 GCD 中段的 `WorldWithBothDotsMidGcd()`（收尾在 GCD 刚转好时 `weavesThatFit == 0`，测的是另一件事）。
- **候选域要跳过已被替换的动作，`IsLegal` 不要跳。** 100 级下 `facts.json` 的七条 `ReplacementMinLevel` 边（`16495→97`、`7409→98`、`7406→100`、`7407→113`、`16494→36974`、`25783→106`、`36975→110`）意味着低级 id 在现场不会被用到，但**搜索会选它们**——于是方案首步是 `id=97`、包里 `BardActions.TryFindByCanonicalId` 只认 `16495`，`LastIntentRejectReason` 停在 `unknown-action`，**方案签得出来、一发也交不出去**，而 `PlansAdopted` 仍是每帧都成、读数上一个字都不报警。过滤只能加在 `BardPlanningKernel.CandidateActions`（`BardActionTable.IsSuperseded`）；加进 `IsLegal` 会让 4 条"逐点机制查询"测试转红——`IsLegal` 必须允许问任何事实表里的动作。
- **`PlanCapacity.ActionUseCounters` 必须容得下**全部**动作，不是只容 proc 门控那几条。** `PlannerState.RecordActionUse` 对每个用过的动作都记一次（这条行为被 `BardCapacityGateTests.TheUseCounterAdvancesForActionsWithoutStatuses` 钉住），表满时**抛**。容量曾经是 16（按 7 条 proc 动作定的），而 12 格视界的深搜必然走过 16 条以上 ⇒ **204/216 次搜索在内部抛异常**，被外层吞掉后 `EmptyPlanAttempts` 恒 0（看起来像好事）。现在是 40（= 事实表全部动作数），`PlannerState` 7536 字节 / 91.99 %，余量 246。门禁分母是 `EveryActionInTheFactTableIsRepresentable`。
- **量"本帧发生了 X"必须数上升沿。** `LastGcdFromFirstIntent` 只在 `ResolveGcd` 里置位，而窗口关着时调度器根本不调 resolver ⇒ 标志跨帧粘住，一整个 GCD（约 20 帧）都算真。我据此得出"覆盖率 120/144"，**大了一个数量级**（真值 6）。任何"这一层在不适用的帧上不被调用"的布尔读数都要 `previous` 变量数 `false → true`。另外 `opportunity` 不是"窗口开着的帧数"（一格 GCD 里窗口开约 6 帧是排队余量），而是 `CanSubmitGcd` 从假到真的那一帧：60 秒 24 个机会，不是 144 帧。判"这一发是不是方案给的"要用 `SubmissionHandedOut` 增量配合同帧标志（`LastGcdFromFirstIntent` 对应的是**提交**帧，不是机会帧）。

- **"搜索回退次数太多"不是缺陷指标，先看那些回退有没有落地。** 600 帧里 120 次回退看着刺眼（方案只交出 24 发 GCD），我加过一个"方案在说等就别问搜索"的标志把它堵到 0 —— 判据全绿，但 `SimulatorBardScenarioTests` 立刻报"有 2 次整整一格 GCD 白白过去"，单场 GCD 从 49 发掉到 38 发。那些回退里相当一部分发生在 GCD 就绪**之前**约 500 ms 的队列窗口里，作用是把动作**提前排进宿主队列**（会在 2 500 ms 边界落地），不是替方案改主意。已整体撤回（见 `docs/ai-acr/negative-results.md` §31）。这条判据是"每个 GCD 机会都由方案交出"（`PlannerCoverageTests.EveryGcdOpportunityIsFilledByThePlanAndTheFallbackDoesThePreQueueWork`，实测 24/24），**不是**"搜索一次都没被问过"。整格空转只有 `CombatRunCheck` 的"相邻 GCD 间隔 / 空掉一格的次数"看得见，30 秒无压力夹具看不出来。
- **两条 lane 的回退要分开数。** 只数一个 `GcdSearchFallbacks` 看不出"哪条 lane 还没被接管"：
  实测 60 秒 / 600 帧是 `gcdOpp=24 gcdPlan=24 gcdFb=120 | ogcdOpp=41 ogcdPlan=25 ogcdFb=6`。
  **GCD 侧是 24/24 全覆盖、回退在做提前排队**；**oGCD 侧只有 6 次走回退**，
  剩下 10 个机会两头都没沾 ⇒ 缺口不在"旧入口抢走"，而在"这些机会根本没有方案覆盖到"。
  摘 `Select` 对 oGCD 几乎不损失什么，但那 10 个机会会直接变成不插 oGCD（见
  `PlannerCoverageTests.TheOgcdLaneTakesSomeButNotYetAllOfItsOpportunities`）。
  **但那 14 帧的真实成因是 `best == null`（`LastOgcdScore == -∞`，`FirstOgcd` 为 null），
  不是"分数为 0 被阈值挡掉"；而且这些帧上 `FirstIntent` 根本没签出来**（`used == false`）。
- **oGCD 的旧 `Select` 今天不是"回退"，是歌的唯一入口，动它之前先把歌迁进方案。**
  我按"只有 6 次走回退"判断摘掉它损失很小，实测灾难：`SimulatorBardScenarioTests` 报
  `歌一次都没切换过`（歌切换 3 → **0**），威力 20 415 → **16 990**（−17 %），oGCD 46 → 20 发，
  `AiBardCombatRunTests` 同红（`Potency below 20600. potency=16630`）。
  **歌走两条路**：分数为正时走普通路径（实测 `MagesBallad score=118.8`），分数不为正时靠
  `structuralSongPlan` 那支豁免出手阈值（实测 `MagesBallad score=-∞`）——两条路都以 `Select`
  为前置。所以读数落成 `BardResolver.SongHandedOut`（**两条路都算**），回归
  `PlannerCoverageTests.TheSongChannelStillHandsOutSongs`（变异：短路 `Select` ⇒ `songs=0` 单条红）。
  **别只数豁免那一支**：我曾按 `structuralSongPlan` 写断言，实测那份夹具里它一次都没触发（假红）。
  ⇒ **覆盖率数字看着够，代价可能在形状完全不同的地方**；这是"先量代价再摘"的第二个反例
  （第一个见 §31 的 120 → 0）。
- **跑道的计数基线在真实墙钟下是抽签，而且"换个确定时钟"不是去抖、是改算力。**
  `SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow` 偶发红
  （空载 150 连 1 次、8 个忙等进程 30 连 2 次，两次红的断言还不是同一条）。把 `check.Summary`
  落盘后定性：真实墙钟下同一份代码 4 连得到 **3 种读数**（威力 21475 / 21365 / 21365）。
  原因是 `ReplanBudgetMicros = 800` + `PlanDeadline.After(...)` 是搜索的唯一上限，探针实测
  **每次搜索中位数只展开 12 个节点**（`p50=12 p90=17 max=27`，669 次里 38 次为 0）。
  我注入过"每读一次推进 1 µs"的替身，读数确实可复现了，但那等于 **750 个节点 vs 真实的 12 个**：
  DoT 威力 1780 → 165、伤害事件 168 → 97。**已撤回**。要可复现必须先把预算从微秒换成节点数
  （`PlanDeadlineSearch.Run` 已有 `nodeBudget`），那是生产口径改动，属计划外决策。
  见 `docs/ai-acr/negative-results.md` §34 与计划 §8.7。
- **`--ai-run` 的六阶段是绿的，靠的是把视界补满到一整条 DoT。** 它曾在阶段 ② 抛
  `关爆发不该把 DoT 一起关掉：DoT 威力 1370`（门槛 `MinDotPotency = 1_500`，
  `test/AEAssist4.Simulator/AiRunCheck.cs:69`），当时归因为"基线本来就红"（只在阶段 ③ 红
  `关 DoT 后 GCD 发数 23 < 48`）。**那个归因是错的**：A/B 只改 `EventHorizonMs`（12 格 ↔ 18 格，
  各自整体 `-t:Rebuild`）——12 格 **10/10 失败**（全部阶段 ②），18 格 **0/15 空载 + 0/8 负载**，
  而门槛一个字节没动。根因与 §43 那条回归同源：视界短于 `DotDurationMs` 时搜索只给 DoT 算三分之二。
  **"基线也红"只证明"不是本轮引入的"，不证明"与我已知的缺口无关"**——收尾的正确问法是
  "这条红会不会正是我已知那个缺口造成的"。门槛不要调低；也不要在它红着时把它报成通过。
  见 `docs/ai-acr/negative-results.md` §35 的更正与计划 §8.8 的更正。


- 约束重建：`BardConstraintSource.ContributeMerged` 一次原子替换（暂存集贡献 → 保留 `!Owns(source)` 的逐条 → 追加 → 一次 `ReplaceAll`），`Owns` 按**精确来源**四档判，不按 `ai.bard:` 前缀（前缀属于整包，会误删时间轴窗口/义务等第二个生产者）。装不下时 `full > 0` 由 `_diagnostics.NoteConstraintOverflow` 记成可观测读数。
- 搜索口径（R3.1）：`PlanDeadlineSearch` 的**推进边**必须用 `kernel.RewardOfTransition(node.State, default, advanced, fromMs, toMs)` 结算跨过的被动——默认动作 `ActionId == 0`、`IsWait == false`，`BardRewardModel.DirectRewardOf(0)` 返回 0，所以这个调用恰好只返回被动，与 `PlanIndependentReplay` 同一表达式。**动作边**展开前必须独立过 `IsLegal`（`Apply` 更宽松，复唱组没充能仍可能返回 true ⇒ 交出重放器会拒绝的轨迹）。结果里 `Score` **始终是重放可复现的 ledger 数**，`EstimatedTotal` 才是含叶值估值的比较分；`Feasibility` 三态只在 `DomainComplete` 时才允许给出 `Feasible`/`ProvenInfeasible`，否则一律 `Unknown`（"没找到"不许冒充"不存在"）。前沿空的归因按 `PlanSearchTruncation` 分档，`Exhausted` 只在三个维度都没截断时成立。
- 模型产物（R4.2）：`src/AEAssist.ACR.Shared/Planning/` 下的 `PlanFeatures`（68 维定序特征表）/`PlanMlp`/`PlanModelBundle`/`PlanModelBundleLoader`/`LoadedPlanModel`/`PlanModelBundleSerializer` 是一套**冻结产物**的载体。判据只有一处 —— `PlanModelBundle` 只保存字段（属性全可空），`PlanModelBundleLoader.Inspect/Load` 是唯一判定者，`LoadedPlanModel` 构造函数私有（只有 loader 能造）。**别把校验写回产物构造器**：那样 loader 里的分支就永远是死代码，"看起来在检查、实际是装饰"。黄金向量必须是导出时用同一套前向算出来的，加载时强制要 `MissingInput` 与 `Saturated` 各至少一条，容差用装载环境声明的而不是产物自报的。**包启动接线已做**（`BardModelBundleResource`：产物以嵌入资源 `plan-model.bundle.json` 编进单 DLL，`BardAiPackageEntry.CreateRotation` 在做出任何决策之前先 `Load` 再 `RequireConsistentTopology`），所以"坏产物会让 ACR 不启动"现在是**真的**，由 `tests/Bard/BardModelBundleWiringTests` 钉住。两条硬约定：①嵌入资源的逻辑名与 `BardModelBundleResource.ResourceName` 必须逐字相同；②`PlanModelIdentity` 是 facts/mechanics 两个哈希的**唯一**出处，CLI 与运行时都调它——两侧各算一套会让装载校验恒不通过（曾真发生过，产物 `a3a4d9b2…` vs 事实表 `a1fba106…`）。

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
