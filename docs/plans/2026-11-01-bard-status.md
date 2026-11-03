# 诗人 Top20：现行状态表

只记实测事实与出处。计划与判据见 [2026-11-01-bard-top20-delivery-plan.md](2026-11-01-bard-top20-delivery-plan.md)；门禁的拟议变更见归档文件 [2026-11-01-bard-gates-review.md](../archive/plans/2026-11-01-bard-gates-review.md)。

基线身份：`HEAD 43b794fa8691676dd19cf438c7992e1d3beb3e3c` 加工作区内容（工作区 dirty，不是干净 HEAD）。SDK 10.0.101，Windows 10.0.26200，i7-12700K，31.8 GB。机器可读清单在 `artifacts/reports/w0/run-manifest.json`，W0 明细见 `artifacts/reports/w0/w0-report.md`。

## 阶段

| 阶段 | 状态 | 已完成的具体版本与命令 | 未完成范围 |
|---|---|---|---|
| W0 复现基线与数据冻结 | 已完成 | `data audit`（`artifacts/reports/data/top20-audit-w0.json`）与三次逐集 `fidelity`（`artifacts/reports/fidelity-w0/*.json`）均 exit=0，读数与 2026-10-30 逐项相同；`dotnet build AEAssist4.sln -c Release` 0 警告 0 错误；门禁九步连续四轮 exit=0；`data score` 的两处语义缺口已修（`PartyWeight` 进 `settingsHash`、`dPartyDelta` 可空以区分合法 0 与缺失）并补 3 条用例；输入/输出 hash 与清单在 `artifacts/reports/w0/run-manifest.json`，明细见 `artifacts/reports/w0/w0-report.md` | 独立测试集 UNTESTED；`data score` 端到端 UNTESTED（`top20-results.jsonl` 不存在）；`P_raw` / `P_effective` 两侧 ledger 无生产者 |
| W1 外部事件因果与目标生命周期 | 已完成 | 行级 cast 对账表（`--cast-ledger`）三场产出：`artifacts/reports/w1/{lindwurm,m1s,m2s}-casts.jsonl`，守恒逐条成立（5932+11=5943、5932+0=5932；7797+16=7813、7797+0=7797；7575+16=7591、7575+0=7575）；未匹配原因**六档互斥**，`late` 与 `never submitted` 三场全为 0，残差只剩动作表缺口（4/7/6）、队列没轮到（5/0/0）与真实拒绝（2/9/10）；世界补了两车道各一格的 500 ms 动作队列（窗口取自 `CombatScheduler.ActionQueueWindowMs`），配对改落 cast 边，`unmatchedWorld` 三场归零、recall 95.12/96.89/93.02 → **99.81/99.80/99.79 %**、precision 全部 100 %；事件账手算反例 10 条（`EventLedgerCounterexampleTests`）、生命周期手算反例 3 条（`TargetLifecycleCounterexampleTests`）、对账表 16 条（`FidelityCastLedgerTests`）全绿；退出条件里的第八类（重复输入与跨副本 report 分组）由既有 4 条用例钉住并复核通过（`FidelityGateTests.DuplicateLinesFromAPageBoundary...`、`Top20AuditTests.DuplicateCachesSelect...`、`Top20AuditTests.SameReportDifferentFightsShareOneClusterAndOneSplit`、`Top20ScoreTests.DuplicatedSeedsDoNotIncrease...`）；§10 人工复核已完成：冻结 `jHtGCRBJZQ83MD6X` fight 1，逐 actor 时间轴 + 40 条逐条核对（29 一致 / 8 AoE 双落点 / 3 无伤害事件）+ rank1 全部 335 条与原始 `events.jsonl` 机器对账 0 条不一致；明细见 `artifacts/reports/w1/{w1-report,w1-manual-review}.md` | 双 boss 实例下的 `dot` / `dotAll` 报告口径未回核（本轮只核 cast 账与世界伤害账）；动作表缺口 7551/7553/7554 未修（归 W2）；`dot` 与 `allTargets` 仍不达认证线，本轮未动那两条判据 |
| W1 补做：目标级时间轴 | 已完成 | 时间轴把"可选中"下沉到**目标自己**（`TimelineTarget.Targetable` 此前只被写进实体 `IsTargetable`，DoT 跳伤循环只查全局窗）；`m2s.json` 的 `targets` 从 `[]` 补成两个 focus 目标（Red Hot `dataId 19287`、Deep Blue `dataId 19288`），区间取自 20 份 parse 的逐 actor `targetabilityupdate` 共识（20/20 出现、抖动 <1.5 s）；`SimulatedCombatWorld.Time.cs` 的 DoT 结算在全局窗之外再查 `IsTimelineTargetUntargetableAt`；`TimelineTarget` 加 `ObjectId` + `BindTo` 支持显式绑定；参考序列回填 `actorTarget`（`BackfillActorTargets`）；严格口径改用与世界同一条目标规则（此前日志侧按主目标记、世界侧按小怪格记）；`m2s.json` 的 `lengthMs` / `despawnMs` 由 532600 → 573300（17/20 份 parse 打到 573270）。读数：m2s `dot` 83.57 → **100 %**、`allTargets` 73.42 → 91.94 %、`precision` 恒 100 %、`coverageExcess` 70 → 0；m1s `dot` 95.85 %、lindwurm 100 %。判据改动也覆盖了 16 ms / 100 ms 那条质疑：两侧现在都按**施法边**报时刻，`CastWindowMs` 由 100 收到 1（实测配对误差 p50/p90/p99/max 全为 0，收窗后读数一位未变），`DirectWorldReplay` 的 `stepMs` 确认是死参数（重放按日志时刻精确 `Advance`）。明细见 `docs/ai-acr/negative-results.md` 第 67 条 | 全局 `untargetable` 段是否还需要单独声明：两种跑法都测过（带 `segments` cast 0.993808 / dot 1.0 / allTargets 0.919448，`segments: []` 则 0.993940 / 1.0 / 0.921749），差别是一发 cast 与 2 个窗口，保留（它仍是非时间轴实体的唯一可选中声明）；`allTargets` 还剩 m1s/m2s 两场未达 95 %；动作表缺口 7551/7553/7554 仍归 W2 |
| W2 删除旧策略与统一动作协议 | 已完成 | 生产装配里**旧择优、固定自动起手、恢复择优三条路径已逐符号删除**，选招归唯一 owner（规划内核）：`BardResolver` 两条 lane 的 `_decision.Select` 调用与 `GcdSearchFallbacks`/`OgcdSearchFallbacks` 一并删掉，改成 `RecordPlanSilence(lane)` 可数地记录"方案没说话"（`GcdPlanSilences`/`OgcdPlanSilences`，映射 `plan-wait-step`/`plan-wait-queue-window`/`plan-illegal`/`plan-unknown-action`/`plan-no-lane`/`no-plan`）；`BardAiRotationEntry.Create` 删除 `.Plans(BardAiPlans.Build(control))` 与 `ResolverLane.Always` 的 `StartOpener`；`_recovery.TryRecoveryDot`/`TryRecoverSong` 两条择优删掉，恢复限制改写成 `PlanConstraintSet` 硬禁令（`BardConstraintSource` 新增第四个来源串 `RecoveryDotSource`）。**协议层**：新增 `PlanFirstIntentReading`（`Action`/`Wait`/`None` 三态 + `PlanWaitCause` + `NextReviewMs`），`PlanFirstIntentToken` 新增 `EffectiveAtMs`（生效时刻）与 `NotBeforeMs`（可提交时刻）分开、`IsPrePull`；`ReadFirstIntent` 按宿主 `GcdQueueOpenMs` 算 `notBeforeMs = effectiveAtMs - queueWindowMs`，"未来 GCD 在 500 ms 排序窗口内排队"因此由 owner 自己完成而不是靠每帧重选。**宿主**：`ActionIntent.PrePull` + `ExecutionWindow.PrePullOpenMs` + `CombatScheduler.PrePullLeadMs = 1500`，倒计时里不再一律 `planRequestsOnly` 而是"只接受显式声明预拉的意图"，`ResolverLaneRunner.Resolve` 新增 `prePullOnly`。**关掉三处架构缺口**：(a) 墙钟退出决策路径（`PlanDeadline.Unbounded` + 纯节点预算 `PlanNodeBudget = 2000`，`ReplanBudgetMicros` 降级为只记录），同代码同二进制在 1394 条并发负载下不再抖动；(b) **织入容量成为状态里的一等事实**：`PlannerState.WeaveSlotsAvailable` + `WeaveCapacityKnown`（极性刻意与 `GcdRemainingUnknown` 相反：没报 = 不拦），投影只认宿主真的填过 `ExecutionWindow.GcdQueueOpenMs` 的帧，`IsLegal` 才据此判"这一格没有织入槽"。此前 `PlannerState` 里根本没有 weave 概念（`grep -i weave` 三处零命中），宿主 `weavesThatFit` 在 `GcdRemainingMs == 0` 时恒 0，于是方案把交不出去的 oGCD 忠实排成首步、两条 lane 互让出 10 秒整格空转；只在宿主侧修会把红从 11 条推到 14 条，只在 `IsLegal` 里硬判会把 Planner 套件推成 28 条红——两次错法都记在第 69 条里；(c) `PlanEnemySlot.EstimatedRemainingLifeMs` + `BardActionTable.IsDotAction` + `MinimumDotTicks = 4` 把"目标活多久"这条宿主事实进了状态与合法性（此前 3 秒后消失的目标会被优先铺 45 秒 DoT），`DotTicksWithin` 对非正寿命一律按"未知"处理（零值曾是"一跳也跳不出"，让所有默认状态下的 DoT 变非法）。**约束集不再是可选项**：`BardPolicy` 把 `options.Constraints` 改成 `?? new PlanConstraintSet()`，否则包自己的生产者整段不执行（这正是训练器路径里恢复禁令一次没生效的真因）。读数：`PlannerCoverageTests` 8/8、`PlanFirstIntentTests` 22/22、`CombatSchedulerTests` 68/68、`BardTargetModelTests` 19/19、`DeathRecoveryPolicyTests` 11/11 全绿；全量 1591 条只剩 2 条 `gate.yml` 已排除的历史宿主红。视界 18 → **15 槽**（37 500 ms，实测选的；24/36 槽均否掉）；`AiBardRunsTheProductionPipeline` potency 19 415 / gcd 48 / 三首歌各 1 / 四个爆发开关各 1；`ReferenceSuiteTests` 聚合重钉 24 688.88 → **24 897.03**（+0.84 %，两次跑逐位相同，涨的就是那部分"可打却因互让丢掉"的窗口）。明细见 `docs/ai-acr/negative-results.md` 第 68、69 条 | 九天被过早交出（"压在窗口里值多少"要等 W4）；`Iron Jaws` 刷新节奏仍由 W3/W4 决定；权重在新内核里是死参数，跨代可比性要等 W4 重扫 |
| W2 补做：倒计时预拉归规划器 | 已完成 | **倒计时不再是宿主常量，而是规划器状态里的一等事实。** `PlannerState` 新增 `CountdownRemainingMs` + `InCountdown` + `PullAtMs`（极性刻意是"在倒计时里"、默认 false，否则所有直接写 `NowMs` 的夹具会一夜之间被当成开怪前），两者进 `ValueEquals`/`ComputeCheapKey`，`AdvanceTo` 让读数跟着走而不动开怪时刻；`BardPlannerBridge.ProjectCountdown` 每帧投影（**`InCombat` 优先**，这正是抢开路径：队友提前拉怪时 `InCombat` 先翻真、倒计时读数可能残留一帧，预拉门整段退出）。内核新增 `PrePullLandingGuardMs = 300`（硬约束：会造成伤害的动作不许在"开怪前还剩 300 ms"之前落地）与 `PrePullLandingDelayMs = 1_200`（"按下 → 伤害生效"的延迟；事实表里诗人所有 GCD 的 `CastMs` 都是 0，不显式建模就写不出"提前按下去、让伤害卡在开怪那一瞬落地"）；`IsLegal` 判**落地时刻** = 生效时刻 + 延迟，且只约束 "有威力**或**会挂目标状态"（`Potency > 0` 或 `RequiresHostileTarget`）。**删掉写死 id 的那一套**：`BardAiPlans.PrepullKey` / `PrepullSequence` / `opener.prepull` plan、`BardAiSettings` 的 `prepull` 候选项与两条 loc 文案、CLI 的 `--opener=prepull`（改成当场抛并且指名"已迁到规划器"）、`tools/bard-baseline.ps1` 的取值。宿主侧 `PrePullOpenMs` 从"最后 1 500 ms"扩成**整个倒计时**，`PrePullLeadMs` 降级为命名保留位。读数：`BardPrePullTests` 9/9（时基、走零、落地三档 1 600 拒 / 1 500 过 / 800 过、自身 buff 不受限、开打后不参与、状态等价与便宜键）、`BardCountdownEpisodeTests` 3/3（真实世界端到端：12 000 ms 倒计时下第一发 GCD 落在 **10 500 ms**，即剩 1 500 按下、落地 11 700 = 剩 300 恰好踩线；抢开 4 秒后照常出手）；`CombatRoutine` **1 615/0**、`Planner` **797/0**、`Fidelity` **209/0** | `PrePullLandingDelayMs = 1 200` 是从"玩家普遍压到剩 1.5 秒"这条观测反推的，真机动画锁与回包延迟若明显不同要重标；`BardOpeners` 六套起手里的 `countdown: 1_500` 只服务训练器固定起手对照组（生产装配不引用任何 plan），未动 **倒计时期间的爆发不再提前开（第 84 条）**：`--ai-run` 首次报出"锚点之前提交了 2 发"，探针读到 `[early] remaining=14900 id=101` / `12000ms` 之后的 `118`——29 秒爆发被提前 14.9 秒开掉，整段加成窗落在开怪之前。三组隔离实验（加成价值按开怪起算 330→132：两发都在、逐位不变；节点预算抬 80 倍：两发都在、逐位不变；倒计时期间记 0：两发全消失）证明缺的不是估值大小而是**边**：`RankOf = accumulated + (V(next) − V(start))` 只看已挂效果 ⇒ 开得越早越划算，而"等开怪再开"在 `BardEventSchedule.Walk` 里没有边界可停。修法两处缺一不可：`BuffCarryValue` 在倒计时期间返回 0（下界修正，与该方法整体定位一致）、`PlanEventKind` 新增 `PullBoundary = 18` 并由 `BardEventSchedule.Walk` 按 `PullAtMs` 报（`WaitBoundary` 顺延到 19 —— 契约"派生事件最后结算"，放反了两条契约测试立刻红）。`--ai-run` 六阶段从此全通（`early=0`、起手 `stormbite`、`potency=20620 gcd=48`）。**同时修掉一个阈值设计错误**：旧 `MinLockedPotency = 17_700` 一个数同时管三件不同的事，实测 18 065 / 19 120 / 16 745 ⇒ 只有中间那档合适，"禁用两个能力技掉得多"被读成失败；拆成 `MinBurstOffPotency`/`MinDotOffPotency`/`MinBannedPotency` 三格。`--ai-run` **仍不在十步门禁里**（`gate-run.ps1` 与 `gate.yml` 都没有这一步），这是它长期带病运行的原因，待决策是否补入 |
| W3 真实帧预算内选方法 | 进行中（性能已收口到计划 §6 的"给取舍"档） | **前沿堆槽位池化 + 节点预算 250**：`PlanFrontierHeap.Slot` 改为可复用池（`Refill` 重填、`Pop` 先取值再还池），消掉"每节点 24.7 KB 垃圾、2000 节点一帧 49 MB"那条把 gen0 拖成多次回收的路径；`PlanNodeBudget` 由 2000 降到 **250**，依据是 150 秒免费场逐档扫描（120→27 105、150→27 595、180/200/250/**2000**→26 585），即 **2000 与 250 质量逐位相同**、多出的 1750 个节点只把 p99 从 2.3 ms 拖到 11.5 ms。读数（20 000 帧高压重规划帧）：p99 **12.86 → 2.34 ms（5.5×）**、max 25.24 → **9.10 ms**、分配 **25.2 MB → 2.75 MB（9.2×）**/帧，`lastExpanded=250`。测试：`AEAssist4.Planner.Tests` **0/797**、`AEAssist4.CombatRoutine.Tests` **0/1589**（预算 150 时 4 条红、200 时 1 条红，250 时全绿 ⇒ 换档不是免费，250 是同时满足质量与全绿的最小档）。**一次被自己推翻的改动**：曾把 `IPlanningKernel.CandidateActions` 的文档改成"写进来即已合法"并删掉主循环与下潜里的两处 `IsLegal`，Planner 立刻 2 条红（`ScriptedKernel` 故意塞非法候选，钉的就是"搜索不能假定内核守约"）⇒ 已回退，并把接口文档改写成"这是实现侧的义务、不是搜索的假设"；那约 42 % 的重复判定只能靠让 `CandidateActions` 变便宜或把判定结果带出来消除 | 已续做三笔并各自记条：第 71 条（播种与改进**共用同一口节点预算**——原本各算一笔，实际是"250 + 最多 600"，而 `ExpandedNodes` 只报主循环那一半，`lastExpanded` 因此恒等于 250，多出来的成本只在最坏帧显形；现在 `SeedShareOf` 给播种 3/4、`lastExpanded` 变成真实的 219）、第 72 条（**路径 `PlanStep[]` → 不可变链表 `PlanPathLink`**：原实现每次扩展都 `new PlanStep[len+1]` 加 `CopyTo` 整个前缀，实测占内核那段的 29 %，改后与深度无关）。十万帧门禁读数 **p99 2.34 → 2.38 ms / max 9.10 → 13.88 ms**（20 000 帧短跑 1.79 / 4.19 ms，与十万帧的量级差异来自最坏帧落在 GC 上而不是搜索上）。**仍高于 1 ms / 2 ms**：剩余成本确定在"每节点 23 条候选各自的 `Apply`（整块复制 7 552 B 状态）"，要再进一档必须做 arena 或增量状态——那是内核级重写，按计划 §6 应停在实验报告里给取舍，不直接改阈值。预算 160 与 200 都试过并否掉（各 4 条行为红），250 仍是"全绿的最小档"。 |
| W4a 环境感知（时间轴进内核） | 进行中（①② 已落盘，③ 实测否掉，④ 阻塞） | **`PlanTimelineEvent` 拿到生产者与消费者。** 新增 `BardTimelineProjection`（只投影严格未来的窗口、起点夹到 now 以免"正在生效"在推进路径上消失、容量 32 满了按"丢最远"截断并计 `Dropped`），由 `BardPlannerBridge.Project` 在 `ProjectTargets` 之后写入 `PlannerState.TimelineEvents`；时基用 `offset = facts.NowMs - facts.TimelineElapsedMs`（缺 `TimelineElapsedMs` 时**整段不投影**——猜偏移会把窗口挪错位置而读数上看不出）。`PlanTimelineEventKind` 新增 `UntargetableWindow=6` 与 `ActionLockWindow=7`：`TargetableWindow` 是肯定式"这段打得到"，它的补集需要战斗终点而 `CombatEndMs` 常态是 `UnknownMs`，一条"20 秒后升空 8 秒"会被读成"从 20 秒起永远打不到"；`ActionLockWindow` 与 `PlanConstraintKind.ActionLock` 的区别是**远近**（约束集说"此刻已被锁"，事件说"将来某段会被锁"）。`PlannerState` 新增 `IsInsideDeclaredUntargetableWindow`/`IsInsideDeclaredActionLockWindow`/`NextDeclaredMilestoneAfter`（只认 `IsReliable` 戳，终点不可用时按 `long.MaxValue` 读即"一直关着"——与可攻击区间方向相反且有意）。`BardPlanningKernel.IsLegal` 按**生效时刻** `EffectiveInstantOf(now, spec)` 判这两条窗，等待分支加 `SpansDeclaredActionLock`（相接不算相交，`Wait(12_000)` 落在锁 `[12_000,20_000)` 的起点上合法）。`BardEventSchedule` 让两类窗**两端都报**，否则搜索会一路连推几十个 GCD 越过整个窗口。`Invulnerable` **暂不投影**（收益模型没有无敌这个量，写成不可选中会让免疫窗口里连 DoT 都不肯续，方向错，缺口语义已登记）。**读数**：`BardTimelineKernelTests` 5/5（投影时基、空轴、缺时基、按生效时刻判定、等待跨锁）、`BardTimelineFrameTests` 3/3（真实帧上"喂轴才有事件"、时基不重复加偏移、战斗终点按 `Estimated` 投影从不否决动作）；`CombatRoutine` **1597/0**、`Planner` **797/0**、`Fidelity` **209/0**；**无轴三场 cast recall 逐位不变**（0.998149 / 0.997952 / 0.993808，与 W2 收尾一致），`ReferenceSuiteTests` 聚合回到 24 928.96。明细见 `docs/ai-acr/negative-results.md` 第 75 条 | ③「按里程碑拉长视界」四次实测全部掉分（无条件 2× −320.43、加守卫 −78.27、再加比例预算 −93.47、预算放大 8 倍 −134.91；`MilestoneHorizonFactor = 1` 对照臂逐位回到 0），代码整段摘除、常量与实测表保留——"看得更远"要求估值在远处也准，而 `BuffCarryValue`/`PassiveValueOver` 都是下界近似，跨度一长误差被放大到第一步。④`FocusDotSource` **阻塞未做**：`PlanConstraintSet.CountSoftProhibitions` 在生产代码里零消费者，做成软约束等于什么都没做，必须先解决"软约束怎么进打分"；`Invulnerable` 的缺口语义同批登记 |
| W4b 真实终局教师与可部署价值模型 | 进行中（产物链路 + 教师管线 + 消费者 + dev/cert 分离已通；端到端增益 **115 275 / 121 400 = 95.0 %**；**认证产物仍被凭据门正确拒绝**，缺口 6 125） | 两层 64 单元 MLP 的**推理与前向已落地**（`PlanMlp` 从 `68→64→1` 改成 `68→64→64→1`，规范权重随特征宽度派生，拓扑/激活改为固定并由 loader 拒载）；训练器两层反向传播已改；**产物身份与启动装载已接线**（见 §W4b 产物链路）；**教师管线改用真实终点**（见 §W4b 教师管线）；**模型已成为决策路径里的消费者**（见 §W4b 消费者接线）；**dev/cert 分离成两条命令两个目录**（见 §W4-cert 的两条通路）；成对排序损失第二臂已落盘并可测（§W4b 第二臂）；三处特征口径已修（第 82 条）；DoT 缺口定性 + 采样深度扫描（见 §W4-cert 的 DoT 缺口，第 83 条）；**归一化设 ±4 上界**（第 85 条）；**目标槽补 DoT 身份 + 量谱段 + 自身状态 id**（第 86 条）；**DoT 预铺与 `MaxEpochs` 安全阀**（第 87 条，`dotCoverage` 13.5 % → 53.6 %，`dot` 1 000 → 3 025 / 4 815）；**8 目标容量 + DoT 归属 + AoE 覆盖数**（见 §多目标与 DoT 归属） | **产不出一份 Certified 产物**：端到端增益 `115 275 / 121 400`（缺口 5.0 %），凭据门判 `WorseThanBaseline` 并**拒绝签发**（`artifacts/planner/cert/` 不存在），生产路径退回闭式——这是设计行为不是故障。剩余缺口的构成已逐动作定位：`iron-jaws` 3 / 17、`refulgent-arrow` 42 / 62（proc 触发率偏低）、辅助技能（`troubadour` / `arms-length` / `second-wind` / `natures-minne`）各 0 发——三类共同点是**样本里稀有**，下一步继续按"这个局面采不到"查而不是调网络。另：采样深度与端到端仍是单峰关系（峰在 6），深 8/12 的机制在归一化修复后不再崩塌但未查清（UNTESTED） |
| W5 模拟对照验收 | 未开始 | — | 全部 |
| W6 部署 | 未开始 | — | 全部 |

### W4b 产物链路（本轮已完成部分）

**为什么先做这一段**：计划 §7.2 第 6 条要求"生产路径必须有实际 loader 和消费者"，而 `src/AEAssist.ACR.BardAI/AGENTS.md` 自己写着"`Load` 今天没有任何生产调用方 …… 所以'坏产物会让 ACR 不启动'仍不成立"。这条不成立时，产物的形状/身份/黄金向量三类校验全都没有实战意义——它们只是库函数。

1. **两个哈希统一到一处出处**。CLI 曾自己按 `ActionId:Key;` 拼串算 `factsHash`（产物里落 `a3a4d9b2…`），而运行时手里只有事实表的 `a1fba106…`，于是装载校验**恒不通过**。"坏产物拒载"在那套算法下根本立不起来。现在 `src/AEAssist.ACR.Shared/Planning/PlanModelIdentity.cs` 是唯一出处（`FactsHash => GeneratedFacts.FactsHash`、`MechanicsHashOf(in PlannerState)`），CLI 与运行时都转发到它。
2. **产物重训成两层**。旧 bundle 是单隐层（`weights=4481`），固定拓扑之后必然装不进去——这正是"产物文件存在不算部署"的实例。新产物 `hiddenCount=64 / weights=8641 / factsHash=a1fba106… / mechanicsHash=08d8fb36… / reloadDrift=0`。
3. **启动装载**。`BardModelBundleResource` 从嵌入资源读出产物并交给 `PlanModelBundleLoader`；`BardAiPackageEntry.CreateRotation` 在**做出任何决策之前**先 `Load` 再 `RequireConsistentTopology`，失败即抛。`Accept` 与 `Load` 分开，是为了让"坏产物会不会被拒"能钉在生产入口所用的**同一条路径**上，而不必往 DLL 里塞坏 JSON。
4. **一条实测出来的坑**：接上装载之后 `ProductionAcceptanceTests` 的三条 ALC 回收用例立刻红（"collectible AI package context remained alive"）。根因是 `JsonSerializer` 的**反射**路径会把被序列化类型的元数据缓存进默认 ALC 的静态表 —— 包被装进可回收 ALC，默认 ALC 强引用着包里的类型，于是永远回收不掉。序列化器因此改成手写 `Utf8JsonWriter` / `JsonDocument`，格式逐字不变（`mask` 仍是 base64 字符串）。

**读数**：`AEAssist4.CombatRoutine.Tests` 1 619 条 2 失败（`-method-` 排除的就是这 2 条 `gate.yml` 已登记的历史宿主红，全量跑时它们仍红）、`AEAssist4.Planner.Tests` 817 条 0 失败、`AEAssist4.BardAI.Fidelity` 209 条 0 失败、`BardModelBundleWiringTests` 8/8、`--ai-run` 六阶段全通（`early=0`、`potency=20620 gcd=48 dot=1780`）。

### W4b 消费者接线（模型真的进了决策路径）

**接上之后立刻掉分，而那不是接线的错。** `LoadedPlanModel` 原本只被装载、不被使用——计划 §7.2 第 6 条要的"消费者"因此仍然缺着。这一轮把它一路接到估值里：`BardModelBundleResource.Load` → `BardAiPackageEntry.CreateRotation` → `BardAiRotationEntry.Create(…, valueModel)` → `BardPolicyOptions.ValueModel` → `BardResolver` → `BardPlannerBridge.EstimateReturnToGo`。桥上新增 `TryModelledValue`，在终止判定之后替换闭式的 `HorizonScore + BuffCarryValue`；特征行、scratch、mask 全部跨帧复用（W3 量过整帧分配 2.75 MB，每帧新开 `float[68]` 会把这变成新热点）。模型与闭式**同量纲可互换但不相加**——模型已经把 DoT 与增伤算进去，再叠就是重复计价。

**实测**：装模型后 1200 帧读数从 **GCD 48 / DoT 1 780 / 威力 19 415** 掉到 **GCD 31 / DoT 0 / 威力 12 840**（`AiBardRunsTheProductionPipeline` 与 `SimulatorBardScenarioTests` 同时红）。真因不是接线：产物是 `source=dev-uncertified`，**只有 86 个样本、验证集 24 行**，`normalizationMean` 里大量分量相同（`OffsetRemainingMs = 6600`、`GcdSlot = 2500`），模型把绝大多数输入估到训练集均值附近 ⇒ 搜索对"哪条路更值"失去分辨力。

**修法是把"能不能用"落成产物事实，而不是代码开关。** 计划 §7b.1 本来就分了 `W4-dev`（冻结未认证世界跑通整条链路）与 `W4-cert`（环境冻结后重采重训），两层产物形状相同、都能装载、都能前向，区别只在有没有认证过：

1. `PlanModelCertification { Development = 0, Certified = 1 }`，`PlanModelBundle` 末尾加 `certification` 参数，**默认 Development**（"忘了写"的错误方向应该是少用）。
2. 认证等级**进内容哈希**（`ToCanonicalString()` 里 `certification=<byte>`）：把 dev 标成 certified 必须是另一份产物，否则"改了声明但哈希不变"就是拒载机制的盲区。
3. 序列化器落 `certification` 字段，**缺字段的旧产物读成 Development**（默认必须是最保守那一档）。
4. 装载器拒绝**未知**枚举值（`certification 7 is not a known level`），但不拒绝 dev——装载回答"这个文件读得成一份模型吗"，不回答"它该不该当生产估值来源"。
5. `BardModelBundleResource.IsUsableForProduction(model)` 是那道分界：`Certification == Certified`。生产入口据此决定传 `model` 还是 `null`；`null` 就是"退回闭式估值"这条正常配置。**没有**做成 `LoadForProduction` 抛异常版——把两者合成一条门会让"训了个还不够好的模型"变成"插件装不上"。

**读数（改后）**：GCD 48 / DoT 1 780 / 威力 19 415 复原；`Planner` 797/0、`BardModelBundleWiringTests` 8/8（新增两条：`AnUncertifiedBundleLoadsButMustNotDriveProductionValuation`、`AnUnknownCertificationLevelIsRejectedInsteadOfFallingBackToDevelopment`）、`CombatRoutine` 只剩 2 条已排除历史红。明细见 `docs/ai-acr/negative-results.md` 第 79 条。

### W4b 教师管线（真实终点 + 截断可数 + 三条对照臂）

**起点是一个结构性的谎**：`RunTrainModel` 原本把每个样本的终点钉在搜索视界末端（`samples[index].CombatEndMs = samples[index].NowMs + step.HorizonMs`），而 `PlanEpisodeTerminations.ClassifyWindow` 的判据是 `horizonMs < start.CombatEndMs` ⇔ `HorizonReached`。两者在表达式上相等，于是 **`HorizonReached` 结构上不可达**：100 % 的标签都被读成"走到真实终局"，而它们实际只走到窗口末端。这正是计划 §7b.1 禁止的"把搜索视界冒充终点"。

1. **终点改成真实值**：`samples[index].CombatEndMs = samples[index].NowMs + fightLengthMs`，新增 `--fight-length`（默认 60 000）；内核视界 `new BardPlanningKernel(fightLengthMs)` 与它对齐。改完立刻暴露真问题：`--starts 6 --budget 8000` 一个完整回报都产不出来（`examples=0 truncated=63`，其中 `budget-reached=60`）。
2. **滚动教师的段长是结果不是输入**：新增 `LabelByRolling`，段数由"还剩多久到终点 / 段长"算出来再交给 `PlanRollingTeacher.LabelRolling`。`--segment-horizon 0` 保留"不滚动"的老路。
3. **段长实测把默认值定死**：段长 4 000 配 8 000 / 200 000 / 500 000 三种预算**全部 `budget-reached`**（`PlanOracleLimits.Small` 的 50 万节点在 4 000 ms 的诗人域上搜不完）；段长 1 000 + 预算 500 000 ⇒ 86 条样本、7 秒。默认值因此改成 `budget = 500_000` / `segmentHorizonMs = 1_000`——**一条跑不通的命令，参数再快也没有意义**。
4. **截断与覆盖变成读数**：`truncatedKinds=horizon-reached=77`、`labelled=163 perStage=…`。逐阶段走到真终局的条数：`MinimalVerifiable` 4/4、`BasicMechanics` 32/32、`FullCycle` 32/32，而 `NonStandardResources` 8/32、`Disruption` 8/32、`Obligations` 2/31。**高阶段的完整回报产不出来**——这就是计划要求"先报截断率与幸存样本选择偏差"的那个偏差，现在可数了。
5. **三条对照臂在同批留出样本上比**：`blind` / `linear` / `mlp`。第一版让线性臂去吃 MLP 的 68 维特征行，立刻抛 `a feature row must have 3 entries`——那不是缺陷，是设计：两个函数类的输入本来就不同，"同批可比"说的是**同一批留出状态**，不是同一行数字。改成各算各的特征编码（留住 `exampleStates`/`exampleHorizons`，线性臂用 `PlanLinearValue.FeaturesOf`）后读数：`arms=blind:val=1.53E+08|linear:val=2.25E+07|mlp:val=22326.1 chosen=mlp` ⇒ **MLP 的验证误差是线性的 1/1006、盲猜的 1/6853**。这是 W4b 额外退出判据第 2 条（"MLP 比线性好多少"）的第一份真实答案。

**读数**：`examples=86 truncated=77 unreadable=1`、`split=44/24/18`、`trainMSE=26086.4 validationMSE=22326`、`bundleHash=51a9315ff7a3…`、`reloadDrift=0`、`certification=none scope=development-only`；`train-model` 无参数即 `EXIT=0`。产物 159 505 B 已编进 DLL 并通过 `BardModelBundleWiringTests` 6/6。

### W4b 第二臂（成对排序损失）与"两臂怎么比"

**计划的第 5 条要求两件事，第一件是损失，第二件才是可比性。** `--loss mse|pairwise|both` 落进 CLI，`PlanMlpTrainer.Train` 收 `PlanTrainingLoss`，成对臂按批内两两组合做 logistic 损失并用同一套反向传播更新：整批先向前一次把激活存进 `_batchOutput/_batchHidden/_batchHiddenTwo`（每对重算前向会贵三倍以上），`gap = TargetOf(first) - TargetOf(second)`、`margin = gap * (out_first - out_second)`，loss 用按符号分两支的稳定形式，梯度对 first 传 `-slope`、对 second 传 `+slope`。梯度先除**实际贡献数**（MSE 臂 = 样本数、成对臂 = 配对数）再按 L2 范数裁剪。

**一个记账缺陷必须先修：两条臂的损失不可互比。** `Train` 末尾原本统一乘 `targetScale * targetScale` —— 对平方误差那是还原物理单位，对 logistic 是**造数**：它把 0.458 nats 印成 19 212，看上去跟 MSE 臂的 42 091 是同一个量。修法是 `measureScale` 按臂取值（成对臂取 1），并把 `PlanTrainingLoss` 记进报告与 `Describe()`。**读数不是被修正了，是被标注了单位。**

**于是可比量换成排序一致率**：新增 `PlanRankingEvaluator`，在同一批留出样本上对全部有序对求一致率（采样会让两臂拿到不同对集合从而重新不可比），预测打平算排错，目标差小于 `MinimumTargetGap = 1` 的对不计入。`--loss both` 同批把两条臂都训一遍、落盘 MSE 那条：

```
examples=140  split=70/43/27
ranking=blind:0.0000(0/882) | linear:0.4989(440/882)
      | mlp-mse:0.7540(665/882) | mlp-pair:0.7585(669/882)   pairs=882 gap=1
```

三条结论按重要性排序：**函数类差异是压倒性的**（MLP 0.754/0.759 对线性 0.499，后者等同抛硬币）；**换损失臂的收益是边际的**（+0.0045 = 882 对里多排对 4 对）；**MSE 臂不是错的选择**（这个样本量上已经拿到九成排序能力）。`--loss mse` 单独跑逐位复现同一 `bundleHash=bfb0d5ff…`，证明 `--loss both` 的报告路径没污染落盘产物。`--loss pairwise` 单独跑印 `validation=0.458302`（个位数 nats，证明 `scale²` 记账修正生效）。

**读数**：`PlanRankingMetricTests` 10 条全绿（含 `ThePairwiseLossIsNotScaledIntoPowerSquared`——钉的不是数值而是"两者量纲不同"这个事实），`AEAssist4.Planner.Tests` **817 / 0**。明细见 `docs/ai-acr/negative-results.md` 第 80 条。

### W4-cert 的两条通路与本次实测

**dev 与 cert 现在是两条命令、两个目录。** `train-model` 落 `artifacts/planner/dev/`（bundle + `plan-model.report.json`），报告行印 `certification={值} scope=development-only`；`certify-model` 读 `--from/--report/--reading/--certified-on`，走 `PlanModelPromotion.ToCertified` → `Issue` → `PlanModelCertificateGate.Evaluate`，**先判再写**，不过就把目录留空（留下"文件都在、门没过"正是 `cert/` 最不该有的状态）。端到端读数由训练器 `plan-model-reading` 产出：每个 seed 各建一份 policy，候选臂装模型、基线臂用闭式，同一批场景配对比较。

**证据不许手填。** `PlanModelReport` 的每一栏都由 `train-model` 当场算出（含 `rankingAgreement` / `linearAgreement` / `rankingPairs`），`PlanProductionReading` 记 `instrument`——端到端至少有三种仪器（真插件 / `--ai-run` 模拟器 / 训练器生产调度链），不写仪器过一个月就分不清是哪一种。凭据里手填证据与手填 `certification` 是同一件事。

**第一次真正跑通，判定是拒绝：**

```
train-model:  examples=265  ranking=mlp-mse:0.8523(2325/2728)  linear:0.3754  out=artifacts\planner\dev\
plan-model-reading:  frames=6000  potency=75250 / 97200  gcd=187 / 244
certify-model:  certified-on=2026-11-02  verdict=WorseThanBaseline (nothing written)
  the candidate scores 75250 against a closed-form baseline of 97200 over 6000 frames;
  shipping it would be a regression, keep the fallback
```

**这是凭据门按设计工作**，不是故障：`Load` 通过（能读）、`IsUsableForProduction` false（未认证）、端到端打不过闭式 ⇒ 不签发，`artifacts/planner/cert/` 一个文件都没留，ACR 继续走闭式（`GCD 48 / DoT 1 780 / 威力 19 415`，与 W2 时逐位相同）。

**在此之前先修了三处特征口径**（详见第 82 条）：`Mp` 只在教师侧 `CreateStart()` 有值而生产侧恒 0（z=−10 000）、`CombatEndMs` 训练时已知而生产时永远未知（估值 +60 576 对 −360 498）、`OffsetRemainingMs` 在搜索内部随节点缩短而教师侧写常数。逐项修、逐项量的读数：

| 阶段 | 排序一致率 | 端到端威力 | GCD |
|---|---|---|---|
| 三处都未修 | 0.8523 | **0** / 93 315 | 0 / 255 |
| 修 `LookAheadMs` | 0.8523 | 0 / 93 315 | 0 / 255 |
| + 抹 `CombatEndMs` | 0.8523 | 0 / 93 315 | 0 / 255 |
| + 抹 `Mp` | 0.8523 | 2 210 / 97 200 | 4 / 244 |
| + 视界恒为常量 | 0.8523 | **75 250 / 97 200** | **187 / 244** |

**两个已量到、留给下一步的事实**：①样本量不是唯一瓶颈——`--starts 48`（403 样本）把排序一致率推到 **0.8788**，端到端却从 75 250 **掉到 14 960**，离线涨、在线跌，偏差在"标签口径与生产可达状态之间的距离"而不在样本数；②`OffsetGaugeSlotCount` 仍有 `z=−5`（生产按帧写量谱、教师侧是 `CreateStart`/`ApplyMechanicSurface` 造的固定形状），下一步要么两侧同源、要么从特征表去掉。

### W4-cert 的 DoT 缺口：先分清是"采不到"还是"看不见"

**缺口本身是量到的**：`plan-model-reading` 里候选拿到 `dot=1300/4815`，只有基线 27 %，而 GCD 是 187/244、总威力 75 250/97 200。但"缺口在 DoT"**不能直接推出该改什么**——至少有三种成因（采不到 / 特征看不见 / 网络没学会），`examples=289` 对三者完全同形。这正是计划 §7b 额外退出判据第 3 条要防的形状。

**先加一条能把它们分开的读数**，再动任何东西：

```
train-model: dotCoverage rows=22/265 slots=22
```

判据是 `slot.IsUsed && slot.DotSnapshot.IsLocked && slot.IsActiveAt(now)`。用 `DotSnapshot.IsLocked` 而不是状态 id 白名单，因为全仓只有 `PlanStatusSlot.RefreshDotUntil` 会锁快照（普通 buff 走 `RefreshUntil`、不锁）⇒ 这个标记**由构造保证**，不依赖任何人记得更新一张表。

`rows=22/265` 且 `slots=22` ⇒ 8.3 % 的行带 DoT，且每行**恰好一个**——"多条 DoT 同时挂着"一条都没有。

**把采样深度做成参数（`--walk-steps`，原硬编码 4）后扫：**

| 深度 | examples | DoT 行 / 槽 | 端到端（10000–10010） | 端到端（10100–10110） |
|---|---|---|---|---|
| 4 | 265 | 22 / 22 | 130 860 | 142 975 |
| **6** | 289 | 39 / 44 | **162 885** | **167 035** |
| 8 | 279 | 63 / 67 | 23 980 | 45 065 |
| 12 | 291 | 85 / 97 | 19 110 | 未测 |

**覆盖随深度单调上升**（且 `slots > rows` 从深度 6 起出现）⇒ "采不到"这一支得到证实。**但端到端是单峰，峰在 6**——再深两档就塌到深度 4 的三分之一以下。

**崩塌已排除三项**：不是样本不够（例子数 265/289/279/291 基本持平，深度 12 的截断数反而最低 120 条）、不是确定性（同参数重跑 `bundleHash` 逐位相同）、不是覆盖率（深度 12 的 DoT 覆盖是深度 4 的近 4 倍）。**机制尚未查清**，按额外退出判据第 3 条记为 UNTESTED。默认值取实测峰 6，两张表逐字写进常量上方注释——这条曲线非单调，"再调大一点更保险"的直觉会直接把它调坏。

**深度 6 的产物与判定**：`examples 289 / truncated 199 / validation 78 / ranking=0.8315 / linear=0.4508 / bundleHash=142420fe6bd7…`，端到端 `85 905/97 200`（比深度 4 的 75 250 **+14.1 %**），`dot=2540/4815`（几乎翻倍）。**仍然打不过基线**，`certify-model` 再次 `WorseThanBaseline (nothing written)`，`artifacts/planner/cert/` 连目录都没建。ACR 继续走闭式。明细见第 83 条。



## 门禁（`.github/workflows/gate.yml` 九步，本机 `artifacts/gate-run.ps1` 十一步）

| 步骤 | exit | 用时 |
|---|---:|---:|
| Build | 0 | 2 s |
| Facts export | 0 | 0 s |
| Codegen verify | 0 | 0 s |
| KPI read-only | 0 | 12 s |
| Test (ci filter) | 0 | 48 s |
| Fidelity | 0 | 1 s |
| Planner | 0 | 38 s |
| Planner execution loop | 0 | 3 s |
| Benchmark gate | 0 | 117 s |
| AI run (`--ai-run`) | 0 | 6 s |
| Analyzer tests | 0 | 1 s |

本机与 CI 的两处偏差（VSTest testhost 不可用、`%TEMP%` 不可写）记在 `docs/combat-routine-release-baseline.md` 的「本机（开发机）与 CI 的两处已知偏差」。`artifacts/gate-run.ps1` 不替代 CI。

## 保真（棘轮与认证是两件事）

| 副本 | parses | cast | dot 主目标 | dot 全目标 | buff(141) | 棘轮门 | 认证 |
|---|---:|---:|---:|---:|---:|---|---|
| lindwurm | 20 | 99.81% | 100% | 100% | 98.68% | pass | FAIL |
| m1s | 20 | 99.80% | 95.85% | 85.64% | 100% | pass | FAIL |
| m2s | 20 | 99.38% | 100% | 91.94% | 98.98% | pass | FAIL |

cast 一列是 W1 补上世界动作队列、按 cast 边配对之后的值（改前 95.12 / 96.89 / 93.02 %）；`dot` / `allTargets` 是目标级时间轴落地后的值（m2s 改前 83.57 / 73.42 %），出处 `artifacts/reports/w1fix/*.json`。m2s 的 cast 从 99.79 % 退到 99.38 % 不是回退：严格口径现在对**目标**也逐条比对（此前日志侧按"打主目标"记、世界侧按"打小怪格"记，同一发同时算漏打和多发），47 条残差全是"日志真打了、世界按可选中规则正确拒绝"（`rejected-target-7` 24 条、`rejected-target-8` 7 条、其余 16 条）。

认证线是 99 / 95 / 95 / 100，`cast` 与 `dot` 两列三场全部过线，`dot-all-targets` 只有 lindwurm 到线（m1s 85.64 %、m2s 91.94 %），所以认证整体仍 FAIL。棘轮规则是 `floor(measured - 2.0 pp, 0.1 %)`、clamp `[0.60, 0.99]`、永不超过实测（`config/fidelity-thresholds.json` v7.5）。

## 开关层：策略的第一层已经落地（2026-11-03）

用户第 ① 条要的是**策略分两层**：第一层（开关层）只回答"现在在不在爆发窗里"，
第二层（行为策略）在窗外天然不交放浪神 / 双 buff / 猛者 / 纷乱。

落点三个文件：`BardBurstSwitches`（名单从事实表形状推，不写死）、`BardBurstWindow`（窗的开合判据）、
`PlannerState.InBurstWindow` / `BurstWindowKnown`（**极性：没报 ⇒ 按窗开着**）+ 候选域门
（只减候选、不减合法性——窗外的开关玩家手按照样打得出去）。

`--ai-run` 六阶段全通且**逐位不变**，重训后 `bundleHash` 与落地前**逐位相同**（`49faa0a8…`）。
这两件事都不是"开关层没用"，而是它**按设计不参与**：教师状态的 `BurstWindowKnown` 是 false，
窗外的行没被剪；而 120 秒战斗里四个 110~120 秒复唱的开关让窗几乎恒开。
真正的收益要等 S5 的阶段图把"0s/150s 进、30s/180s 退"写成场景事实。

一轮被当场否决的实现记在 `docs/plans/2026-11-03-bard-value-model-rework.md` 的 S3b-①：
按队友支援窗相位算窗，在 `timed-burst` 阶段（关爆发 60 秒 / 阶段长 120 秒）解除时正落在窗与窗之间。
**没有一条全局周期能假装知道"该不该开爆发"。**

### 时间轴上的爆发时段接管开关层（2026-11-03，同日续）

上面那句"要等场景事实"已经接上：`schedule.burstWindows` 从 schema v2 起就在轴文件里
（`TimelineBurstWindow(StartMs, EndMs, Allowed|Forbidden)`，半开区间），但全仓只有训练器的
`DecisionStrata.DeclaredBurst` 读它做统计，**策略侧一个字都没读**。现在补齐四处：

1. `BardTimeline` 收下声明并给出 `bool? BurstAllowanceAt(long nowMs)`；
   **三态不是布尔**——没声明 ⇒ `null`（退回状态自己的答案，无轴路径逐位不变）、
   命中 `Allowed` ⇒ `true`、命中 `Forbidden` ⇒ `false`（**压过同段的 `Allowed`**）、
   声明了但没命中 ⇒ `null`（写成 `false` 会让没写全的轴把策略锁死）。
2. `BardTimelineAdapter.From` 与训练器 `BardEpisodeRunner.ToTimeline` 都传下去（否则离线与在线又分叉）。
3. `BardPlannerBridge.Project` 改成两级：`时间轴的答案 ?? BardBurstWindow.IsOpen(...)`，顺序不能反。
4. 5 条用例：三态各一条（含重叠时禁止优先）、一条证明声明真的写进了规划起点、一条端到端
   （前 12 秒禁止 ⇒ 禁止段内零开关、之后至少一发）。

端到端那条的第一版是红的（`action 101 was submitted at 3200ms, inside a forbidden burst window`），
原因不是判据而是**夹具自己没喂轴**（`FeedTimeline: false` 把 `BardTimeline.Empty` 塞给策略）——
它反过来证明桥只在时间轴说话时改口。

### 正列表与负列表：`Allowed` 会收紧、`Forbidden` 只排除

同日紧接着发现第 ④ 条判据实现错了，而错误恰好让用户那句"30s 退"执行不了。两版都试过：
一律 `null` ⇒ 轴只能**加上**许可不能**收回**许可（写了 127 秒的许可，60 秒自己开一轮仍然合法）；
一律 `false` ⇒ 只写 `Forbidden` 的轴把整场锁死，读数像"策略变笨了"（第 74 条同型）。
正确分界是**这份声明是正列表还是负列表**：有 `Allowed` ⇒ 没命中的时刻是 `false`；
只有 `Forbidden` ⇒ 没命中的时刻是 `null`（退回开关表）。两条 `Forbidden` 都压过 `Allowed`。
两条新用例分别钉这两种声明，外加一条重叠用例。

### 三场的爆发时段来自 73 份 parse 实测（数据源从队友改成诗人自己）

**第一版取错了信号**：用队伍爆发（战斗连祷 / 战斗之声 / Divination / Radiant Finale / 两首歌）的
`applybuff` 当锚点，18 份 parse 只得到 10/18、9/18 的覆盖，且五波之间**互相重叠**——队友的爆发窗
是各自独立的 20 秒，不同队伍开法差 39 秒，它不是一张时间表。

**改成诗人自己的四个开关**（`101` / `107` / `118` / `25785` 的 `cast` 事件）之后：

| 副本 | parse 份数 | 波数 | 每波覆盖 | 每波首交跨度 |
|---|---|---|---|---|
| `m1s` | 20（`v2-101-*`） | 5 | **20/20 每波** | 3.7 – 7.6 s |
| `m2s` | 20（`v2-102-*`） | 5 | 20/20、20/20、17/20（+3/20 零散）、20/20、18/20 | 3.1 – 16.6 s |
| `lindwurm` | 33（`v2-*`） | 4 | **33/33 每波** | 3.9 – 7.5 s |

**这本身是一条结论**：高难里"什么时候开爆发"是队伍层面的共同决定；3.7 秒的首交跨度说明他们
同意在**哪一波**开，但四个开关是**逐 GCD 陆续**交出的。

**窗口规则（三场同一套）**：`start = floor100(簇最小 − 200)`，`end = floor100(簇最大 + 20 000)`。
那 20 秒尾巴不是凑的——`GeneratedFacts` 里 `101` / `118` / `25785` 的持续时间**都是 20 000 ms**。
`lindwurm` 第四段被 `lengthMs` 裁到 390 000（窗口不许越过战斗终点，装载器会直接拒）。

| 副本 | 写入的 `burstWindows`（全部 `allowed`） |
|---|---|
| `m1s` | `[1400,25400)` `[123500,149100)` `[244300,269300)` `[365100,390200)` `[485100,513000)` |
| `m2s` | `[2000,25400)` `[122600,159500)` `[243600,267900)` `[390900,418700)` `[511800,541500)` |
| `lindwurm` | `[1000,25200)` `[122200,146700)` `[242400,270300)` `[363300,390000)` |

**第一版窗口太窄，聚合掉 337 点（本节最该记的一条）**：先按"簇最小 − 200 到 簇最小 + 20 000"写过一版，
`eval --suite=reference` 从 26 240.77 掉到 **24 591.88**；改成簇最大起算后回到 **26 530.06**。
原因是窄窗**裁掉了合法决策**：窗外禁止开、窗内又来不及，那 3.7–7.6 秒里晚交的一半被系统性丢掉。
**同一份数据两种窗口差 1 938 点**——窗口声明本身就是策略输入，和阈值一样不能凭直觉定。

| 量 | 无 `burstWindows` | 有（窄窗） | 有（本版） |
|---|---|---|---|
| `eval --suite=reference` 聚合 | 26 240.77 | 24 591.88 | **26 530.06** |
| `eval --suite=selection` 聚合 | 24 928.96 | — | **25 011.88** |
| `lindwurm` `partyBuff` | 9 456 | — | **10 640** |
| `m2s` `partyBuff` | 13 591 | — | 12 506 |

`lindwurm` 涨的 1 184 是**五原则第 1 条第一次出现可测的读数**：声明第三波 `[242400,270300)` 之后，
规划器不再在 242 秒前把三个自身增益交出去，它们落进队友增益窗而不是打在前面。`m2s` 掉 1 085 是
同一机制的镜像（第二波 `[122600,159500)` 比队友窗宽，规划器选更早的时刻）。两场一涨一跌、
净 +289，**不声称"变好了"，只声称"变的是爆发时刻"**。

**保真度三场逐位不变**（必须验：`burstWindows` 只影响候选域，fidelity 重放照日志时序打）：
`lindwurm` 0.9981490829547367 / `m1s` 0.9979521310636119 / `m2s` 0.9938084573837439，
`strict.recall` 同值、`precision` 1、`dot.rate` 1 / 0.9584905660377359 / 1、
`dot.allTargets.rate` 1 / 0.8564437194127243 / 0.9194476409666283，`gate` 全部 `pass`。
`--ai-run` 六阶段全通且读数未变；重训 `bundleHash=49faa0a8…` 与落地前**逐位相同**（教师侧
`BurstWindowKnown == false`，不参与）；`Planner` 822/0、`CombatRoutine` 1630/0、`-Tier std` 九项全绿。

**仍未做**：`BardCandidateGate.IsBurstWindowOpen`（旧判据，恢复控制器与 resolver 在用）还没接这条
声明——一次改两个决策者会让读数无法归因；`m2s` 第二波跨度 16.6 秒明显大于其他波，原因没查
（疑似两支队伍的第二波起点差 16 秒）。

## 阶段图：血量轴第一次可以被写出来（2026-11-03）

用户提的那种轴——**阶段由血量触发、阶段内的机制是相对偏移**——在原来的
`FightSchedule`（只有绝对 `StartMs/EndMs`）里**没有语言可以写**。所以不是"判定了它不是血量轴"，
而是"从来没表达过"。现在有了一整套：

| 层 | 落点 | 钉住什么 |
|---|---|---|
| 类型 | `test/AEAssist4.Simulation/FightPhase.cs` | 五类触发（`time` / `hp-below` / `ability-cast` / `actor-spawn` / `voice-line`）+ 阶段内相对脚本 |
| 展开 | `FightPhaseExpansion.cs` | 阶段名 → 起点毫秒，`ToSegments` / `ToSchedule` / `Matches`（逐段比三个字段） |
| 轴文件 | `FightScheduleFile` 的 `schedule.phases` | 写轴的人有语言可用；`null` = 不是阶段化的，与"空图"刻意区分 |
| 用例 | `test/AEAssist4.CombatRoutine.Tests/Bard/FightPhaseTests.cs`（7/7） | m2s 逐段往返、缺解析必抛、血量轴因果可见、重叠必抛、轴文件读出来再展开 |

**三条拒绝比三条接受更重要**：缺阶段解析、负起点、展开后重叠——全部抛。
半张图展开出来的窗口比"完全没有轴"更危险：世界会按缺段的表翻转可选中位，
而读数看起来正常（第 74 条同一类失败）。

m2s 的判定没有改变：18 份 parse 的首个边界落在 89 000…90 144 ms（跨度 1 144 ms），
击杀时长 466 749…573 270 ms（跨度 106 521 ms），`corr = −0.118`，边界时 boss 血量 6 %…95 % 乱跳
⇒ 它是**时间轴副本**。阶段图不是为了改它，是为了让另一种形态**能被写下来**。

仍未做：`Phases` 还没接到 `FightSchedules` / `SimulatedCombatWorld` 的消费侧（世界仍只吃展开好的
`Schedule`）；数据侧的 95/85/75/65 分位抽样与偏移稳定性分析未开始。

## 性能

`replan high-pressure frames`（`artifacts/CombatRoutineBenchmarks/benchmark-results.md`，warmup 10 000 帧、measurement 100 000 帧，门禁里跑出来的那一份）：均值 1 498 959.93 ns、p95 1 064 695.96 ns、**p99 2 246 800 ns、max 17 463 700 ns**、无方案率 0 %、`lastStop=NodeBudget lastExpanded=219`。

W3 退出线 p99 ≤ 1 ms、max ≤ 2 ms、提前量 ≥ 200 ms：**p99 与 max 都还没到**（三次十万帧门禁读数 p99 = 2.38 / 1.87 / **2.25 ms**，max = 13.88 / 17.27 / **17.46 ms**；20 000 帧短跑是 1.79 ms / 4.19 ms —— **最大值在几次运行之间摆动 ±3 ms，那是 GC 不是搜索**，p99 才是稳定的那一个）。相对 W3 起点（p99 12.86 ms、max 25.24 ms、25.2 MB/帧）是 **5.4 倍时间、9.2 倍分配**，中间三笔改动各记一条：第 70 条（前沿堆池化 + 节点预算 250）、第 71 条（播种与改进共用同一口节点预算，`lastExpanded` 从"恒等于 250"变成真实的 219）、第 72 条（路径 `PlanStep[]` → 不可变链表 `PlanPathLink`，p99 −22 %、max −77 %，且聚合基线一字未动）。剩下的成本确定在"每节点 23 条候选各自的 `Apply`（每次整块复制 7 552 B 状态）"上——路径拷贝那 29 % 已经拿掉。**为什么停在这里（这是取舍，不是放弃）**：实测单次 7 552 B 状态拷贝 = 0.375 µs，乘 23 条候选 ≈ 8.6 µs，占 `Apply` 那一段 19.5 µs 的 44 %、占整节点约 25 %。**把拷贝全部消掉也只到 1.8 ms**——而"拷贝"本身是 struct 栈内复制（本来就不分配），换 arena 不会让 memcpy 变快。要真进 1 ms 只剩两条路：减少每帧搜索量（250 已是"全绿的最小档"，160/200 各 4 条行为红）或做**增量状态内核**（每步只写差异，需要把 `PlannerState` 的十张内联表全部改成可撤销的写入日志 + 回滚，等于重写内核与全部内核测试）。按计划 §6 "若目标不可达，停在实验报告并提出明确取舍，不能直接把阈值改大"：**当前 p99 约 2.3 ms / max 约 17 ms 相对 200 ms 提前量有约 85 倍余量，功能上早已够用；1 ms 是性能目标不是正确性或体验目标**，所以把增量内核作为独立提案留给后续，先推进 W4（离线价值函数，才是"AI 离线训练"这条主线）。

顺带一个可观测的副产品：`Test (ci filter)` 这一步从 413 s 降到 **99 s**——同一批用例，只是每帧搜索从 2 000 节点降到 250。

## 数据

| 事实 | 读数 |
|---|---|
| 清单行 / report / player | 60 / 60 / 53 |
| 排除 | 0 |
| 13 条门 | 10 PASS、`cluster-count-floor` / `encounter-identity` / `environment-completeness` 三条 UNTESTED |
| `datasetHash` | `948262c471ad0ab80cdb3f96fcc7bd3a2ef26f1c970fa731962e4afb400f5a12` |
| 上一版 `datasetHash` | `47799fc0f2d0cf2be4e7653ca7f9697059508ecc000f7d251b1017b50dba8c4e` |

`datasetHash` 变化只来自 `artifacts/fflogs/reference-102/reference-sequences.jsonl` 在 2026-10-31 的重写（684384 → 684381 字节）。20 份逐份与原始缓存内容全等，差异是 `rank` 编号、Unicode 转义与行尾；60 条 row 的身份与时长新旧一致。旧字节流不可复现。

## 两条历史宿主失败

仍红，且 HEAD 同样红，`gate.yml` 的 `--filter` 已排除：

- `AEAssist4.CombatRoutine.Tests.Scheduling.PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety`（`PriorityRequestTests.cs:98`，`Expected: 1 / Actual: 2`）
- `AEAssist4.CombatRoutine.Tests.Scheduling.DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements`（`DetachedSettlementClockTests.cs:156`，`Expected: 117100 / Actual: 139100`）

## 已核实的反证

计划 §3 第 5 条与 gates-review §3 指控 `Top20ScoreCalculator` 有「逐副本跨 fight 污染」与「seed 截断重采样错误」，两条都不成立。`Top20ScoreCalculator.cs:327-328` 在重采样前用 `pairs.Select(pair => pair.Row.ReportGroup).Distinct()` 过滤聚类；`BuildClusters` 按 `Row.ReportGroup` 分组；`SuperiorityPValue` / `ComputeKpis` / `ComputePrecision` 共用同一条 `usedClusters` 与各自独立的 `ScoreRandom` 流；`ComputePrecision` 的 seed 上界是 `fightPairs.Min(pair => pair.Ai.Length)`。⇒ §3.5 不需要「先修才能用」。

## 未关闭的缺口

| id | 状态 | 缺口 |
|---|---|---|
| sealed-test-set | UNTESTED | 60 份全为开发可见，`sealedAvailable=false` |
| data-score-end-to-end | UNTESTED | `artifacts/reports/data/top20-results.jsonl` 不存在 |
| p-effective-ledger | 未实现 | 两侧 `P_raw` / `P_effective` 无生产者 |
| party-weight | 未认证 | `w_party` 默认 0；已进 `settingsHash`，无认证读数 |
| cluster-count-floor | UNTESTED | 最小有效样本数未定 |
| encounter-identity | UNTESTED | reference-101/102 的 `patch` 为 `unknown` |
| environment-completeness | UNTESTED | 缺 `potion-conditions` 与 `target-lifecycles` |
| critical-mapping-denominator | UNTESTED | 分母只覆盖 cast，未含药 / 自动攻击 / 资源与状态事件 |
| index-only-decision-chain | 已完成 | 生产装配里三条旧路径已逐符号删除：`grep` 确认 `src/` 里 `BardDecisionLoop.Select`/`SelectBySequenceSearch` 零调用者、`BardAiRotationEntry.Create` 不再挂 `.Plans(...)` 与 `Always` lane、`BardResolver` 不再调 `_recovery.TryRecoveryDot`/`TryRecoverSong`。选招归唯一 owner，两条 lane 只在 `Wait`/`None` 时 `RecordPlanSilence` 并计 `GcdPlanSilences`/`OgcdPlanSilences` | `BardDecisionLoop.CopyCandidates`（离线蒸馏与 Ceiling 的观测面）与 `SequenceDecision`（`PolicyRotationHost.SearchScore`、`BardTargetModelTests`）仍保留，属"测量面不是决策面"；W5/W6 打包时逐符号删 |
| action-catalog-graze | 已关闭（按决定不做） | 查清后真缺口是 **5 条**不是 3 条：`112 repelling-shot`、`7551`/`7553`/`7554`（伤头/伤足/伤腿）、`7557 peloton`——它们都是零输出或低于普通 GCD 的工具动作（伤头/伤足/伤腿 25 威力 vs 普通 180，且对免疫打断的目标无效）。**决定：不进决策空间**，改成在 `BardActions.DeliberatelyExcludedActionIds` 里显式登记"知道它们存在且不要它们"，理由与重评估条件都写在那个常量的 doc 里。副作用已核实无污染：这类 mapped cast 仍留在 `casts` 分母里记 `skipped`（三场 4/7/6 发），且报告原因串现在是 `not run on purpose (see BardActions.DeliberatelyExcludedActionIds)` 而不是 `not in the world action table`——两者分开，将来没人会误以为这是漏配。**同时查出一个真回归并修掉**：`HostileTargetFor` 的逐 actor 路由此前被限制在 DoT 族，导致 m2s 在两个 boss 同时不可选中的 `[339900,392900)` 里 290 发 `16495`（`target=party`，诗人实际在打小怪）被送回不可选中的主目标、`casts.strict` 从 0.9938 静默掉到 **0.9215 而 gate 仍报 pass**（门槛是 0.785）。恢复成"`party` 上按 `ActorTarget` 寻小怪格、不分动作族"，安全边界是 `ActorTarget > 0`（挡负 targetID 的环境 AoE）与"表外非 DoT 动作回主目标"。三场逐位回到 0.998149 / 0.997952 / 0.993808，`dot`/`buff` 全部未动。详见第 74 条 |
| dot-window-certification | FAIL | `dot-windows-main-target` 三场已过 95 %（lindwurm 410/410、m1s 508/530、m2s 426/426）；`dot-all-targets` 有两场未达：m1s 525/613（85.64 %）、m2s 799/869（91.94 %），lindwurm 410/410 达标（W2 实测） |
| timeline-per-actor-targetable | 已完成 | 目标自身的可选中区间已进世界并参与 DoT 跳伤裁决（`IsTimelineTargetUntargetableAt`），m2s 两个 boss 按 actor 分别升降；全局 `untargetable` 段是否保留待定（`m2s.json` 的 `unresolved.global-vs-per-actor-windows`） |
| proc-replay | FAIL | 41 缓存审计至少 650 个推测 grant 无 apply/refresh 证据 |
| planner-sampling | FAIL | Quadrature 仍只生成 `floor(n*p)` 单条确定轨迹 |
| high-pressure-max | FAIL | 高压帧 max 2.37 ms 超 2 ms 线 |

### 多目标与 DoT 归属（用户 2026-11-03 的战场观测）

用户给的运行环境事实：**队伍里可能有 ≥2 个诗人**、**同时可能有多个目标**、"通常第 3 个开始的目标都是临时小怪、一般用 AoE 甚至可忽略 DoT"，要求"为减少计算量最多考虑 8 个目标，按最大血量值排序，多余的直接忽略"。三条落盘改动：

1. **DoT 归属从"有就行"改成"必须是我的"**。`BardPlannerBridge.ProjectEnemyStatuses` 原来的判据是 `if (status.SourceObjectId is { } source && source != playerId) continue;`——**来源读不到时收下**。单诗人队里这只是保守，双诗人队里是错的：另一个诗人的 DoT 状态 id 与本职业完全相同（`1200`/`1201`），收下它会让规划器以为"我的 DoT 还在"而不去刷新，而快照倍率与跳伤都不是我的。现在改成 `if (status.SourceObjectId != playerId) { _foreignEnemyStatuses++; continue; }`。代价是"观测层读不到来源"时退化为"看不见"（有 `BardProjectionMatrix.EnemyDots` 缺口可报），换回来的是不会把别人的 DoT 算成自己的。`ForeignEnemyStatuses` 与 `DroppedEnemyStatuses` **分开两个读数**：后者是容量不足，前者是归属不符，混在一起会让"我的 DoT 被别人挤掉"表现成"容量不够"。契约用例 `ADotFromSomeoneElseIsNotCountedAsTheBardsOwn` 也一并改写（原本断言"来源 null 必须收下"，那正是被推翻的裁决）。

2. **容量 4 → 8 个目标，每目标 4 条状态**。尺寸是硬约束：`PlanEnemySlot` 624 字节（其中状态表 576 = 8×72）、`PlannerState` 7568、`StateByteBudget` 8192、95 % 线 7782。8 目标 × 8 状态会 +2496（超预算），**8 目标 × 4 状态 +2688 对 2496 = 净 +192、总 7760**（线下）。取舍理由：多目标场景里决定打法的是"**哪个目标还挂着我的 DoT**"，4 条足够表达两条 DoT + 两条临时状态，比"状态槽多但目标少"更有用。槽位按 `MaxHp` 降序（同血量按 `LifecycleOrdinal` 定序，保证同帧两次投影给出相同下标），`ProjectTargets` 先投当前目标与两个焦点（槽 0/1/2 有语义，不能被打乱）再用插入排序补满。

3. **AoE 覆盖数取代坐标**。用户明确说"不能简单的记录坐标，这个没啥意义，应该是根据 AoE 技能的目标选择逻辑，来确定当前选哪个目标，可以让 AoE 技能覆盖比较多的单位（贪心算法即可，不要求精准）"。所以 `PlanEnemySlot.AoeCoverage`（一个字节）存的是**答案**"以这个目标为圆心放一发 AoE 会打到几个"，由投影层用 `FrameQuery.CountHostileHits` + `AoeCircle(origin, 5f)` 一次算好。真正的联合最优是"选哪个中心 + 用哪个形状"的枚举，要过一遍实体表还要读朝向，收益远小于复杂度——用户自己说"高难环境几乎很少需要使用 AoE 技能"。它进特征行（`PlanFeatures` 目标槽 `+11`）但**不进合法性**：不该让单体循环因为"覆盖数不够"拒掉某个 GCD。同一个 byte 落在结构体原有填充里，`PlanEnemySlot` 仍 336 字节、`PlannerState` 仍 7760。

**读数**：`Planner` **818/0**、`CombatRoutine` **1617/0**、十一项门禁全绿。端到端 `gain` 从 106 314.4 涨到 **113 051.8**（93.1 %）、`gcd` 210 → **227**、`dot` 1 950 → 2 690——这三项主要来自逐动作表暴露的 `refulgent-arrow` 缺口（`+10`/`+11` 两列把目标身份与覆盖数补全）。随后第 87 条的 DoT 预铺把它推到 **115 274.6（95.0 %）**。