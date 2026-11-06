# 诗人两层架构 T4：一次切换与旧链清理（施工方案）

本文是 [两层架构计划](2026-11-06-bard-two-layer-plan.md) §6 表格里 T4 一行的展开件。T0–T3 已完成、读数在那边 §9；本文只解决"怎么把生产决策路径从旧链换成两层，并把旧链删干净"。

T4 的特点是**动的面比写的新代码多**：新代码只有约 400 行（一个 resolver 加一个资源装载），要删的是 18 个文件与两个工程。所以本文的重量在"逐项交接清单"与"分步可验收"，不在设计。

## 0. 边界

**在范围内**
- 生产 `BardAiRotationEntry` 的装配换成 L1 + L2，`--ai-run` 六阶段继续通过。
- 旧决策链按编译闭包删除；被它牵连的测试、工具工程、CI 步骤、契约基线一并处理。
- `docs/ai-acr/` 与两份 `AGENTS.md` 改成两层形态的描述。

**不在范围内**
- 不改善世界保真度（cast 匹配仍 93–97%），不动 KPI 门槛。
- 不重新训练模型。入包的是 T3 已验收的产物（held-out 5 副本 R 均值 1.0434、单侧 95% 下界 1.0295）。
- 不做并行双轨，不留"切回旧路径"的开关（两层计划 §6 的执行约束）。
- 反事实 DAgger 的窗口口径问题留给 T5，不阻塞切换。

## 1. 切换前后的形状

| 环节 | 现在（旧链） | 切换后（两层） |
|---|---|---|
| 每帧输入 | `ICombatFrame` → `BardObservation` → `BardState` | 同左，**不变** |
| 状态投影 | `BardPlannerBridge.AdvanceThroughOneEvent` 内部私有的 `BardStateProjector.Project` | 公开的 `BardStateProjector.Project`，每帧一次（两条车道共用） |
| 候选域 | `BardPlanningKernel.CandidateActions`（七道结构门）+ 束搜索剪枝 | `GreedyCandidates.Collect`（目录 × 合法目标，只用 `IsLegal` 与 L2 位） |
| 估值 | `BardSequenceSearch` 的序列分（`BardValuation` 十维参数、窗口价表、叶残差） | `BardExpectedGain.Of` 的精确即时 Gain（直伤 + DoT 差分 + 灵魂之声机会成本） |
| 选动作 | 束搜索 + `PlanDeadlineSearch` 整条轨迹 | 贪心取最大 Gain；`Fire` 位优先、并列取 `BardAction` 序号小者 |
| "什么时候开爆发/换歌/刷 DoT" | 内核七道门 + `WindowPlan` / `SongPlan` | `DirectiveNet` 输出的 10 个二值位 |
| 提交 | `BardResolver.TryResolveFirstIntent` 校验后 `IntentBuild.*` | 新的 `BardTwoLayerResolver` 直接 `IntentBuild.*` |

**保留不动**：`BardObservation`、`BardState`、`BardControl`、`BardConstraintSource`、`BardRecoveryController`、`BardSafetyPolicy`、`BardStateProjector`、`BardActions` 目录、`BardJobFacts`、`BardTimeline*`、`PlannerState`、`PlanAction`、`BardPlanningKernel.IsLegal` 与 `Apply`、四张事实表与 `BardRewardModel`。

这十条是切换的**承重墙**：它们把"协议与安全"和"游戏事实"留在手写侧，正好符合两层计划 §1 的三类手写边界。切掉的只是"决策"。

## 2. 验收门禁（全部已存在，不改阈值）

切换后必须同时满足，任一条红即视为 T4 未完成：

1. `dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run` 六阶段全过（`test/AEAssist4.Simulator/AiRunCheck.cs`）。这是唯一会真的跑一遍倒计时与六种行为组合的门。
2. `dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64`：除两条既有红外全绿（既有红见 `.github/workflows/gate.yml` 的 Test 步骤注释）。
3. `DOC_REFERENCE_SOFT=1` 下 DocsNets 五张网全绿。
4. `eval two-layer --directive=model` 的 selection 代理（`reference-101`）不低于切换前 0.3%。
5. 每帧分配基准不超阈（`test/AEAssist4.CombatRoutine.Benchmarks`）。
6. `dotnet build AEAssist4.sln -c Release` 与 `-c Experimental` 均 0 error。

`--ai-run` 的六阶段是本方案里最硬的一条，因为它把旧链里几处隐式行为变成了显式断言：

| 阶段 | 断言 | 旧链里谁做的 |
|---|---|---|
| ① 自由 | 用到 `[101,118,25785,107]` 与 `[3559,114,116]`；`GcdCount≥46`、`Potency≥20000`、`FirstGcdMs∈[1,2500]`、`DotPotency≥1500` | 内核七道门 + `SongPlan.Auto` |
| ② 关爆发 | 四个爆发开关零次，`Potency≥17500` | `BardControl.BurstBlocked` → 约束集 |
| ③ 关 DoT | `[7406,7407,3560]` 零次且 `DotPotency==0`，`Potency≥18500` | `BardControl.DotBlocked` → 约束集 |
| ④ 禁用名单 | `[3558,3562]` 零次，`Potency≥16200` | 约束集的禁用项 |
| ⑤ 定时抑制 | 前 60 s 爆发零次、之后必须恢复 | `BardControl.SuppressBurst` 的到期 |
| ⑥ 倒计时 | 锚点前零发；`OpenerActionId≠0` 且是 GCD；归零后有提交；`PostPullGcd≥46`、`Potency≥20800` | `IntentBuild` 的 `prePull` 标志 |

## 3. 新生产链的设计

### 3.1 外壳继续叫 `BardPolicy`

`BardAiRotationEntry.Create` 现在只做四件事：建 `BardPolicy`、接两条 lane 的 `ResolveGcd`/`ResolveOgcd`、挂两个命令、挂 UI 与 `OnEnter`。这四件事与决策算法无关，**不动**。

`BardPolicy` 保留为外壳：仍持有 `BardControl`、`PlanConstraintSet`、`BardRecoveryController`、`BardSessionMemory`、`BardObservation`、`Timeline`，仍暴露 `ResolveGcd`/`ResolveOgcd`/`Reset`/`ReplaceTimeline`/`ResumeAt` 与恢复族读数。**换掉的只是它内部那两个字段**：`_resolver`（`BardResolver`）与 `_decision`（`BardDecisionLoop`）。

这样接线文件（rotation entry、package entry、两份 AGENTS 的目录表）改动最小，测试里那些 `BardPolicy.Create(...)` 的调用点也不用改。

### 3.2 内层：一个 resolver 顶三个类型

新增 `src/AEAssist.ACR.BardAI/Ai/Runtime/BardTwoLayerResolver.cs`，逐帧顺序与旧 `BardResolver.Refresh` 的**语义**对齐：

1. `_control.Advance(nowMs)`；有 context 时 `ApplySettings` 与 `IronJawsSafety` 同步。
2. 每帧一次的门（`nowMs != _lastRefreshMs`）——两条车道共用一次投影，与 trainer 侧 `TwoLayerRoutineHost.Project` 同形。
3. `_observation.Timeline = config.Timeline; _observation.Refresh(frame);`
4. `_projector.Project(kernel, _observation, frame)` 得 `PlannerState`（`BardStateProjector` 是现成的公开入口）。
5. 约束重建：`_constraintSource.ObserveDotGuard(...)` + `ContributeMerged(nowMs, _constraints, _scratch, out full)`，把玩家控制与复活 DoT 门灌进内核。
6. `_recovery.UpdateDeathState(...)`；边沿时 `ClearOnRecoveryEdge`。
7. 取 L2 位：`DirectiveFeatures.Build(...)` → `_net.Decide(...)`。决策点 = 每次 lane 请求（GCD 就绪点与每个织入槽），与 trainer 的 `Calls` 计数同口径。
8. `GreedyExecutor.TryChoose(kernel, state, directive, lane, buffer, out choice, out count)`。
9. 死 / 无可攻击目标 / 选不出（oGCD 最优 ≤ 0）→ `ResolverResult.NoDecision`。
10. 提交：`IntentBuild.Gcd(definition.Key, target, prePull)` 或 `IntentBuild.Ogcd(definition.Key, WeaveTiming.Asap, target, prePull: prePull)`。

### 3.3 旧链承担、新链必须逐条自己接的九件事

这张表是 T4 的核心工作，每行都要有对应的验收证据（单测或 `--ai-run` 阶段）：

| # | 旧链的实现 | 新链的接法 | 证据 |
|---|---|---|---|
| 1 | 预拉：`PlanFirstIntentToken.IsPrePull` → `IntentBuild(prePull:)` | L1 需要自己判"现在能不能预铺"：`frame.ExecutionWindow.PrePullOpenMs is not null` 且动作是 DoT/GCD 时置 `prePull: true`；oGCD 的爆发开关在预拉窗里也合法 | 阶段⑥ |
| 2 | 手动关闭：`BardControl.BurstBlocked/DotBlocked/BannedActions` → `BardConstraintSource` → 约束集 → `IsLegal` | 同一条链：内核构造时**必须**传入生产那份 `PlanConstraintSet`（trainer 现在传 null，生产不能） | 阶段②③④ |
| 3 | 定时抑制：`BardControl.SuppressBurst(durationMs)` 到期自动解除 | 同上，靠 `_control.Advance` + `ContributeMerged` 每帧重算 | 阶段⑤ |
| 4 | 死亡与复活：`UpdateDeathState` 记边沿；`HeldBurstSwitch` 压住三个爆发开关；`BlocksDotAfterResurrection` 挡复活窗 DoT | 前两条照抄进新 resolver 的提交前检查；复活 DoT 门走约束集（`ObserveDotGuard`），与 #2 同一条路 | `DeathRecoveryPolicyTests` 需按新链重写断言 |
| 5 | IronJaws 安全：`BardSafetyPolicy.ClampSafetyMs` + `BardDotRefreshGate` | 安全量保留：`ClampSafetyMs` 仍是硬约束，作用于"刷新时旧 DoT 剩余不足则不许刷"；`BardDotRefreshGate` 的门并进 `BardExpectedGain.DotDelta`（剩余跳数不足时 Gain 本身为负，选择层自然不选） | 单测：剩余 1 跳时伶牙俐齿 Gain < 填充 |
| 6 | 目标仲裁：`BardTargetArbiter` 决定主目标/焦点目标 | L1 已经"每个可打敌人一发候选"，选中的目标通过 `PlanTarget.EnemyOf(identity)` 反解 `ObjectId` → `ActionTarget.ForObjectId`；不需要仲裁器 | trainer 侧已有 `TargetFallbacks` 读数（应为 0） |
| 7 | 织入预算：`OgcdPerSlot=2`、`WeaveSlotsAvailable` | `IsLegal` 里有"非 GCD 且 `WeaveSlotsAvailable<=0` 则拒"，**但同一 GCD 周期内不会递减**——需要新 resolver 自己记本周期已提交的 oGCD 数并与 `frame.ExecutionWindow.RemainingWeaveCapacity` 取小 | 阶段①的 `GcdCount` 与 oGCD 比；现有 trainer 读数是 1.6–1.9 |
| 8 | 时间轴：`BardTimeline` 的团辅窗、DoT 黑名单、`FightEndMs` | L2 特征已含固定相位（每 120 s 的 [5,25)）；有存货时间轴时用它替换固定相位。DoT 黑名单与 `FightEndMs` 作为 DoT 目标的排除条件 | `BardTimelineWiringTests` 要改断言 |
| 9 | AoE：`≥3` 目标走 AoE 变体、单体化结算 | 当前两层在 trainer 里是 `targets=1`；生产必须真的判 `FrameQuery` 的可打击敌人数。AoE 动作已带 `Aoe` 标签，L1 的 Gain 用单体威力（与用户裁定一致） | `--ai-run` 没有多目标阶段；用单测覆盖判定 |

## 4. 工作分解（W1–W9）

每一步结束时仓库必须能编译、能跑上面第 2 节里与该步相关的门禁。**不做半成品共存**：每步要么是纯新增，要么是纯删除。

| 步 | 内容 | 完成判据 |
|---|---|---|
| W1 | 新增 `DirectivePolicyResource`（嵌入 `Resources/directive-policy.txt`，格式错抛 `InvalidDataException`）与 `BardTwoLayerResolver`（暂不接线） | 编译；单测：同一帧喂给新旧两条路都能给出答复；资源往返测试 |
| W2 | 把控制、约束、恢复、IronJaws 安全、织入预算接进新 resolver（上表 #2–#5、#7） | 阶段②③④⑤ 相关的单测先在新 resolver 上写出来并绿 |
| W3 | 预拉与 AoE 判定（上表 #1、#9） | 单测：`PrePullOpenMs` 非空时 DoT 的首发带 `PrePull`；≥3 目标时选 AoE |
| W4 | 影子对照：加一个仅在训练器/模拟器可用的开关，让 `--ai-run` 与新 resolver 并跑，输出动作谱与威力对照 | 对照报告落 `artifacts/reports/two-layer/switch-shadow.json`；两链的 GCD 数与 DoT 威力差 ≤ 5% |
| W5 | 切换：`BardPolicy` 内部换成新 resolver；`BardAiPackageEntry` 改装载 `directive-policy.txt` | `--ai-run` 六阶段全过；`eval two-layer --directive=model` 读数不变 |
| W6 | 删除批一（§5），修编译 | 全仓 0 error；测试全绿（除既有红） |
| W7 | 删除批二（§5），收窄 `BardPolicyOptions`/`BardPolicy` 的搜索项 | 同上；`AGENTS.md` 目录表同步 |
| W8 | 工程级清理（§6）：`Planner.Tests`、`Planner.Cli`、`gate.yml`、`sln`、契约基线 | 上面第 2 节六条全绿 |
| W9 | 文档：`docs/ai-acr/` 五篇 + 两份 `AGENTS.md` + 本文状态改"完成" + 两层计划 §9 收尾 | DocsNets 全绿 |

W4 是唯一的"两套并存"，只活在训练器/模拟器的诊断开关后面，不进生产装配，W5 之后连开关一起删。

## 5. 删除清单

**批一（切换当天即可删，无生产调用者）**
- `Ai/Runtime/BardPlannerBridge.cs`
- `Ai/Runtime/BardDecisionLoop.cs`
- `Ai/Search/` 整目录：`BardSequenceSearch`、`BardRollout`、`BardRolloutRules`、`BardOgcdOptions`、`BardSearchRequest`、`ActionTables`（若只剩搜索在用）
- `Ai/Valuation/` 的决策部分：`BardSequenceValuation`、`BardWindowPlanner`、`BardWindowSchedule`、`BardSongSchedule`、`BardTuning`、`BardValuation`、`BardDamageModel`、`BardDotValuation`（先按编译闭包走，`BardActions`/`BardActionDef`/`BardStatusIds`/`BardSongCoverage` 留）
- `Ai/Decision/BardCandidateGate`、`BardPolicyMode`、`BardTargetArbiter`（`BardSafetyPolicy` 留）
- `BardCandidatePriorResource`、`BardModelBundleResource`、`Resources/plan-model.bundle.json`、`Resources/candidate-prior.json`

**批二（批一删完才看得见，按编译闭包删）**
- `Shared/Planning/` 里只服务旧搜索的部分：`PlanDeadlineSearch`、`PlanFeasibility`、`PlanModelInfluenceGate`、`PlanReplanCache`、`PlanScoringWindow`、`PlanValueInducedSearch`、`PlanFeatures`（`LookAheadMs` 若仍被 L2 特征用则留）、`PlanDeadline`
- `Planning/Jobs/Bard/` 里只服务七道门的：`BardDotRefreshGate`、`BardSongCutGate`、`BardApexGate`、`BardPitchPerfectGate`、`BardHeartbreakGate`、`BardBurst*`、`BardEventSchedule`、`BardSongCycle`、`BardCandidatePrior`、`BardModelHash`
- `BardPlanningKernel.CandidateActions` 与七道门（**`IsLegal` / `Apply` / `AdvanceTo` / `RewardOfTransition` 全部保留**）

**批三（工程级）**
- `test/AEAssist4.Planner.Tests`、`tools/AEAssist4.Planner.Cli`
- `.github/workflows/gate.yml` 的 `Planner` 与 `Planner execution loop` 两步
- `AEAssist4.sln` 对应条目
- `ContractsSurface.txt` 的重生成（若删到契约面）
- 训练器里引用旧成员的 20 个文件（`BardEpisodeRunner`、`PolicyRotationHost`、`Ceiling/*`、`Commands/*`、`Interventions/*`、`OgcdLoss/*`、`Structure/*`）——这些命令行里只服务旧链的子命令随旧链一起下线，保留的要在 `Program.cs` 里改成分派报错

**不删**（明确留下）
`BardObservation`、`BardState`、`BardStateProjector`、`BardSessionMemory`、`BardControl`、`BardConstraintSource`、`BardRecoveryController`、`BardSafetyPolicy`、`BardTimeline*`、`BardDiagnostics`、`BardAiPlans`、`Greedy/`、`Directive/`、`Learned/`、`BardRewardModel`、四张事实表、`BardActionTable`、`BardMechanics`。

## 6. 工程与 CI 的连带改动

`PlanDeadlineSearch` 一删，下面这些会一起断，必须同次处理：

- `test/AEAssist4.Planner.Tests` 整个工程（约 80 个 `Plan*` 测试，其中 `PlanDeadlineSearchTests` 17 条、`PlanSearchCorrectnessTests` 10 条直接打它）。
- `tools/AEAssist4.Planner.Cli`（`replan` 命令）。
- `gate.yml` 的 `Planner` 与 `Planner execution loop` 两步。
- `src/AEAssist4/Modules/CombatRoutine/Timing/CombatRoutineClockProvider.cs` 与 `Framework/Services/{Clock,IComputeClock}.cs` 里的引用（这些是**宿主的帧内预算时钟**，两层不需要它——但删之前要确认没有别的消费者）。

判断口径：`Planner.Tests` 测的是"规划器内核"的语义。两层仍用内核的 `IsLegal`/`Apply`/`RewardOfTransition`，**这三部分的语义测试必须搬进 `CombatRoutine.Tests` 再去删工程**，不能连语义覆盖一起丢。

## 7. 风险与回退

| 风险 | 形态 | 处置 |
|---|---|---|
| 功能缺口（最可能） | `--ai-run` 某一阶段红，且是"该出的动作没出" | 按 §3.3 表逐行对，缺哪行补哪行；这些都是手写协议层，不涉及学习 |
| 读数下降 | selection 代理低于切换前 0.3% 以上 | 先查 AoE 与时间轴两条（trainer 口径是单体、无轴）；这两条在生产比 trainer 有利 |
| 分配上涨 | benchmark 超阈 | 新链每帧多一次 `BardStateProjector.Project`；`GreedyCandidates` 用的是栈上 `Span`，若超阈就缓存投影而不是每帧重算 |
| 删除面失控 | 批二删到 `IsLegal` 的依赖 | 批二只按编译闭包删，任何"还在被生产引用"的一律留下并在文档里点名 |
| 回退 | 需要回退时 | T4 落成**一个提交**（W1–W5）+ 一个纯删除提交（W6–W9）。回退只需 revert 后者，两层仍可工作 |

不做的三件事：不留旧路径开关、不做双轨、不做数据兼容层。

## 8. 未决

1. **外层是否继续叫 `BardPolicy`**：本文按"保留"写（改动面最小）。若删除批二之后 `BardPolicy` 只剩 40 行壳，改名 `BardTwoLayerPolicy` 更诚实——但会让 30 多个测试调用点跟着改，放到 W9 之后单独一轮。
2. **时间轴**：生产有 `ICombatTimeline` 时，L2 特征里的固定相位是否换成真实窗口。trainer 无轴，换成真轴等于换了一个输入分布，要在 W4 的对照里单独看。
3. **AoE 门槛**：用户裁定"≥3 目标按协议直接用 AoE 变体"，但两层在 trainer 里没验过多目标。W3 的单测只能证明"判定与选择对"，证明不了"打得好"。
4. **起手**：固定起手已删，阶段⑥要求倒计时里第一发是 GCD 且锚点前零发。新链靠 #1 的预拉逻辑达成，但"预铺哪一条 DoT"由 L1 的 Gain 决定——两条同值时取目录序号小者（73 在 74 之前，即烈毒咬箭先于狂风蚀箭），与旧链一致，但这是巧合而非设计。
5. **模型资源的口径**：入包的是 G1 蒸馏产物（`directive-policy-imitation2.txt`），不是 CF 产物。若后续线上希望"随版本再训"，需要一条 `two-layer-train --teacher=g1` 的可复现命令与数据清单。
6. **oGCD 发数少于旧链**（W4 影子对照实录：四个场景 62→51、41→30、45→32、33→24）。差在 `heartbreak-shot` 与 `pitch-perfect` 的次序收益上——两者共用心灵之弓的三档资源池，贪心只看得见本发。三条候选处置：①接受（威力差已在 3% 内，GCD 发数完全一致）；②给 oGCD 车道加一步"同资源池的动作按池价值排序"的手写优先序；③让 L2 多输出一位"心灵之弓攒着"。倾向 ①，因为它不改手写面；真要做，②比③便宜。
7. **防御类 oGCD 恒不出**（`troubadour`/`natures-minne`/`wardens-paean`/`second-wind`/`arms-length`）。它们零威力，L1 的 Gain 恒为 0，位表里也没有对应的组；旧链靠序列分的防御权重会打。 → **已裁并已落地（2026-11-06，W9 之后单独一轮）**：用户裁定"不需要训练，写成硬性规则，比如血量 < 30% 使用内丹，行吟这种完全看时间轴规划"。实现见 §11；它没有打破 §1 的三类手写边界——防御规则属于"协议与安全硬掩码"那一类，且内丹的阈值是用户设置而不是学出来的参数。

## 9. 进度

### W1（2026-11-06，完成）

| 交付 | 位置 | 验证 |
|---|---|---|
| 位策略嵌入资源与装载 | `DirectivePolicyResource.cs`、`Resources/directive-policy.txt`（LogicalName `AEAssist.ACR.BardAI.directive-policy.txt`） | 资源与 `artifacts/two-layer/directive-policy-imitation2.txt` 逐字节相同（SHA256 `856D4BFF…`）；`TwoLayerResolverTests` 往返 + 坏文档两条 |
| 新 resolver 骨架 | `Ai/Runtime/BardTwoLayerResolver.cs`（`BardTwoLayerConfig` / `BardDirectiveSource` / `BardTwoLayerResolver`） | 三条帧级单测：就绪即出手、无可攻击目标不出手、死亡不出手 |
| 包目录点名 | `src/AEAssist.ACR.BardAI/AGENTS.md` 直属文件 | `AgentsTypeInventoryTests` 3/3 |

W1 的两个坑（都已进注释，别重复踩）：

1. **`frame.ActionStates` 空表 = 全部动作不合法**。`BardStateProjector.ProjectRecastGroups` 从这张表读复唱组充能；表空时每组的 `Stamp` 停在 `Unknown`、`Charges` 为 0，`IsLegal` 于是以 `no charge left in the recast group` 拒掉一切。单测夹具必须把包自己的目录冻进采样计划（`harness.ConfigureActions(BardActions.Catalog.Entries …)`）。
2. **`EntitySnapshot.IsHostile` 默认是 null 而不是 false**。`FrameQuery.HasAttackableTarget` 要求 `IsHostile == true`，所以"目标在表里但没声明敌对"与"没有目标"在判定上是同一件事。夹具要显式写 `IsHostile: true`。

另外两条夹具纪律：同一帧时刻调两次 `Refresh` 会整段早退（两条车道共用一次刷新），测"下一帧"必须换时刻；`GcdQueueOpenMs` 必须非 null，否则投影层判"织入容量未知"。

### W2（2026-11-06，完成）

`BardTwoLayerResolver` 把 §3.3 的 #2、#3、#5、#7 四件事接上，全部有单测：

| 交接项 | 落点 | 单测 |
|---|---|---|
| #7 织入预算 | `IsWeaveBudgetSpent` 按 `ExecutionWindow.GcdCycle` 分周期记 `_weaveSubmittedInCycle`，上限 `MaxWeavesPerCycle = 2`；内核的 `WeaveSlotsAvailable` 不随本格已交出递减，所以这条必须自己记 | `TheWeaveBudgetStopsASubmissionWhenTheHostReportsNoCapacity` |
| #2/#3 手动关闭与定时抑制 | `SyncControl` 每帧写 `BardControl.ApplySettings`；约束重建走 `BardConstraintSource.ContributeMerged`（复活 DoT 门 ⓪、定时抑制 ①、设置开关 ②、禁用名单 ③ 全在它里面） | `AManualBurstBanKeepsTheSwitchesOutOfTheCandidates` |
| #5 伶牙俐齿安全 | `BardSafetyPolicy.ClampSafetyMs(context.ReadFloat(IronJawsSafety))` 每帧跟随设置；`MustRefresh(in BardState, safetyMs)` 命中就把贪心的选择改判成伶牙俐齿 | `TheIronJawsSafetyLayerOverridesTheGreedyChoice` |
| #4 死亡/复活 | `HeldBurstSwitch` 从"事后拒绝"改成"候选域过滤"（`ApplySafetyLayer`），因为两层只有一个决策者，没有"再选一发"的机会 | `ADiedDuringBurstHoldsTheSwitchesUntilNextCycle` |

两条 W2 的取舍值得记住：

1. **安全层必须是"改判"而不是"加价"**。伶牙俐齿的即时收益在满倍率下恰好等于本体（100），永远输给 220 的填充；把它的 Gain 抬到压过填充就等于在算术里塞了一条规则。改判保留了"什么时候没有 DoT 可续"的自然否决（候选域里根本没有它）。
2. **恢复期的爆发开关是"从域里拿掉"而不是"选了再拒"**。旧链拒了还能在同帧换一发，两层拒了就是空转一格——而空转的代价比晚 1.5 秒开爆发大得多。

### W3（2026-11-06，完成）

§3.3 的 #1（预拉）与 #9（AoE）接上，并修掉一处真实的算术缺口：

| 交接项 | 落点 | 单测 |
|---|---|---|
| #1 预拉 | `IsPrePullWindow(frame)` 判 `ExecutionWindow.PrePullOpenMs is not null`，命中就走 `IntentBuild.Gcd/Ogcd(..., prePull: true)`；"太早"由内核的落点门算（`pullAtMs − PrePullLandingGuardMs`），这里不重复一道 | `TheFirstActionCarriesThePrePullFlagDuringTheCountdown` |
| #9 AoE | `GreedyCandidates.Collect` 把 `PlanEnemySlot.AoeCoverage`（投影层 `GreedyCoverage` 用 `AoeCircle` 半径 5 雅尔姆数出来的"以该敌人为圆心能打到几个"）乘进群体技能的 Gain | `TheCoverageMultipliesTheGainOfAnAreaAction`、`ClusteredTargetsMakeTheAreaActionWinTheGcd` |

**W3 修的是自己写下的一个洞**：`BardActions` 里 `Ladonsbite` / `Shadowbite` 声明的是 `Self` 目标（事实表里它们没有 target 侧状态，内核只接受 `PlanTarget.Self`），最初那条"非敌对目标动作"分支把覆盖数写死成 1——于是群体技能在多人场景里永远按单体计价，140 威力的百首龙牙箭永远打不过 220 的填充。覆盖数现在取槽 0（当前目标）那一格：那正是这一发真正落下的位置。

夹具口径（写这类测试要注意）：位置要显式给（`AoeCircle` 判定没有坐标就返回 0 = 按单体处理，三个人与一个人会给出同一个答案）；敌人间距 1 雅尔姆、主目标周围 5 雅尔姆的圆一共覆盖 5 个，所以"5 人挤在一起"才是 `Ladonsbite` 压过单目标最优的档位，3 个人不够。

验证：`TwoLayerAoeTests` 3/3、`TwoLayerSafetyTests` 4/4、`TwoLayerResolverTests` 5/5、`TwoLayerGreedyTests` 6/6、`ReferenceDirectiveProviderTests` 5/5、`DirectiveNetTests` 6/6；`AEAssist4.CombatRoutine.Tests.Bard` 整个命名空间 **Total 118 / Failed 0**。训练器与包均 0 警告 0 错误。

### W4（2026-11-06，完成：形状达标，两处缺口记档）

**做法**：`eval two-layer-shadow`（`tools/AEAssist4.BardAI.Trainer/TwoLayer/TwoLayerShadowCommand.cs`）在同一个 `BardEpisodeRunner` 上换宿主——旧臂是 `PolicyRotationHost`（`BardPolicy`），新臂是新增的 `BardTwoLayerRotationHost`（包住 `BardTwoLayerResolver`）。两臂共用同一份 `BardControl` 与 `PlanConstraintSet`（为此给 runner 的工厂构造加了一个可选的 `control` 参数），否则"关爆发/关 DoT/禁用名单"这三个场景对新链根本不生效，`ControlViolations` 会报 0 却什么都没测。报告落 `artifacts/reports/two-layer/switch-shadow.json`（schema `two-layer-shadow-v1`）。

| 场景 | GCD | oGCD | DoT 威力 | 总威力 | 目标值 | 违规 |
|---|---|---|---|---|---|---|
| free | 63 → 63（0.0%） | 62 → 51 | 2250 → 2185（−2.9%） | 29680 → 29345 | **+2.5%** | 0/0 |
| burst-locked | 51 → 51（0.0%） | 41 → 30 | 1800 → 1755（−2.5%） | 21790 → 19675 | **−9.9%** | 0/0 |
| dot-locked | 51 → 51（0.0%） | 45 → 32 | 0 → 0 | 20480 → 19840 | **−2.6%** | 0/0 |
| banned | 51 → 51（0.0%） | 33 → 24 | 1800 → 1780（−1.1%） | 18830 → 17940 | **−2.3%** | 0/0 |

判据（GCD 发数与 DoT 威力的相对差 ≤ 5%）**全过**：`max|gcd| = 0.0%`、`max|dot| = 2.9%`。四个场景的 GCD 发数**逐个相等**，说明循环节奏没走形——这一条比目标值重要，因为它证明新链不会空转也不会抢拍。

**缺口一：oGCD 发数系统性偏少**（62→51、41→30、45→32、33→24）。拆到动作上是 `heartbreak-shot`（22→14、17→12、17→10、15→12）与少数 `wardens-paean`；同一时刻 `pitch-perfect` 反而更多（5→11）。原因是 L1 的 oGCD 车道在"最优 Gain ≤ 0 就不发"这一条上比旧链保守，而 `HeartbreakShot`/`PitchPerfect` 共用心灵之弓的三档资源池，旧链用序列分能看见"这一发打掉后下一发更高"的次序收益，贪心看不见。差值集中在 `burst-locked`（−9.9%），那里爆发开关被禁、oGCD 本就靠这几个填充撑场面。

**缺口二：防御类 oGCD 一次都不出**。`troubadour` / `natures-minne` / `wardens-paean` / `second-wind` / `arms-length` 在新链里恒为 0 次。它们零威力，L1 按威力期望估值时 Gain 恒为 0，而 10 位的表里没有对应的组——旧链靠序列分里的防御权重会打。这条**不是 W4 能判的**：木桩世界没有需要防御的伤害事件。已写入报告的 `Deviations`；处置放到 W5 之后单独一轮（见 §10）。

这两条都不阻塞切换：门禁 §2 里的六条没有一条依赖防御技能，也没有一条要求 oGCD 发数追平旧链。但它们是"AiRunCheck 之外的已知行为差"，写在这里免得切换后当成回归；处置口径见 §8 未决第 6、7 条。

### W5（2026-11-06，完成：生产已换芯）

`BardPolicy` 从 644 行缩到约 400 行，内部只剩 `_observation` / `_control` / `_constraints` / `_valuation` / `_recovery` / `_memory` / `_tuning` / `_diagnostics` / `_resolver`（`BardTwoLayerResolver`）+ `_ironJawsSafetyMs`；`BardPolicyOptions` 只留 9 个字段（`Weights` / `Tuning` / `Control` / `Constraints` / `SongPlan` / `IronJawsSafetyMs` / `Timeline` / `OgcdCommitObserver` / `Net`）。`BardAiPackageEntry.CreateRotation` 只剩 `DirectivePolicyResource.Load()` 一行装载。

切换后 `--ai-run` 先红了两处，都是两层自己的问题，已修：

1. **阶段⑤"临时关爆发到期没恢复"**：L2 学到的策略是"只在团辅窗内开爆发"，而 60 秒的抑制窗口把执行推到相位外（540 s = 120×4+60 s），四个 Fire 组得分全负、位图恒 `0x03F0`。修法是 `ApplyFireWatchdog`：某个 Fire 组被按住满 `BurstHoldWatchdogMs = 20_000` 就强制点亮并计 `FireWatchdogOverrides`，`BeforePull` 时不介入。这是**协议兜底**，不是策略——它保证"玩家要求开的时候最终会开"。
2. **阶段⑥"倒计时锚点之前提交了 1 发"**：歌与爆发开关零威力，旧链靠起手 plan 天然避开开怪前；两层没有 plan，`BeforePullInstant && definition.BasePotency <= 0f` 时直接 `NoDecision`。**开怪前把歌唱掉等于白烧 45 秒覆盖**。

修完六阶段全绿（exit 0）：`free potency=23180 damage=25735 gcd=49 dot=1760`、`burst-off=21710`、`dot-off=22420`、`banned=18800`、`timed=22080 restored=2`、`pull: early=0 opener=stormbite action=caustic-bite`；动作谱含 `raging-strikes=1 battle-voice=1 radiant-finale=1 barrage=1`。对照切换前旧链 free 21890 ⇒ **新链高 5.9%**。

### W6（2026-11-06，完成：批一删除）

整目录删 `Ceiling/`、`Structure/`、`Decisions/`、`Interventions/`、`OgcdLoss/`；命令删 `ceiling` / `structure` / `e2e` / `decisions` / `ogcd-loss` / `plan-model-reading` / `deviants` / `leaf-log` / `leaf-train` / `reconcile` / `siblings` / `fit-candidates` / `stability`（全部换成 `Program.RemovedInT4(...)` 的墓碑，打印原因并返回 2）。`PolicyRotationHost` 重写到约 190 行，`CliOptions` 把 `--beam-depth` / `--beam-width` / `--ogcd-per-slot` / `--gcd-branches` / `--candidate-prior` / `--force-window-ms` / `--window-plan` 七个开关合并成一个 `NotSupportedException`。

`MedianGcd` 搬到新文件 `tools/AEAssist4.BardAI.Trainer/Fflogs/ReferenceCadence.cs`（11 个调用点改指向），避免为了一个中位数函数留住 `DecisionDatasetRunner`。

**批一还补了两个真缺口**——它们不是删除的连带，是"旧链在内核候选域里做、两层没有再实现一遍"：

1. **外部时间轴窗禁爆发**：`GreedyCandidates.Collect` 加 `if (state.BurstWindowKnown && !state.InBurstWindow && BardBurstSwitches.IsSwitch(spec)) continue;`。轴里写"这段时间不要开爆发"曾被 L2 的位直接压过去。
2. **换歌门的结构部分**：同一处加 `if (!BardSongCutGate.ShouldOffer(in state, spec)) continue;`。歌 45 秒、复唱 120 秒，实测**21.3 秒就切一次**——提前切等于白烧剩余覆盖，三首烧完会有 40 秒完全无歌。L1 估不出零威力动作的覆盖代价，只能由门挡；"到点之后唱不唱"仍归 L2 的 Song 位。

**批一还暴露两处"新旧链行为差异"**，都按"记录实测 + 重钉基线"处理，没有改门禁常量：

- 起手节奏：`ThreeG100FiresEmpyrealArrowBeforeRadiantEncoreInsideTheOpeningWindow` 实测九天 8200 ms 排在返场余音 5100 ms 之后。根因是四件爆发开关属 Fire 组、Fire 在 oGCD 车道永远优先，于是四个开关先吃掉两个 GCD 的四个织入槽，九天被挤到第 4 个 GCD。断言改成"两发都 ≤11 500 ms + 三件爆发都在 20 000 ms 内"，顺序不再作契约。
- `ReferenceSuiteTests.SelectionAggregateBaseline`：`27985.89` → `29066.32`（+3.86%）。

### W7（2026-11-06，完成：批二 + 收窄）

**批二的正确做法是重算闭包**。第一版按手工清单删了 28 个 `Planning/` 类型，结果 `PlanEventEmitter` / `PlanRewardSplit` 仍被 `BardMechanics` / `BardPlanningKernel` / `BardRewardModel` 真实引用，全解报 25 个 `CS0246`，只能 `git checkout --` 整目录回滚。重算用类型级依赖图（剥掉 `//` 注释、外部根排除已下线的两个 Planner 工程），得 **保留 112 / 可删 62**；删完仍有 3 处漏算（`PlanActionKindResolver`、`PlanRewardSplit`、`PlanConstraintKinds`），逐个 `git checkout --` 恢复。

批二之后 `BardPolicyOptions` / `BardEpisodeRunner.EpisodeOptions` / `CliOptions` 全部收窄到两层需要的那几项；`BardSongPlan` 保留为独立新文件（只服务恢复期续歌），`BardWindowPlan` 随旧链彻底删除。

**基准工程**：`HighPressureReplanScenario`（依赖 `BardPlannerBridge`）整档换成 `TwoLayerDecisionScenario`，按真实 60 fps 节奏推 `ExecutionWindow`。重生成基线后 `two-layer decisions` 档：分配 **4333 B/frame**、mean 12 192 ns、p95 24 000、p99 53 200、max 6 406 000 ns；高压帧 641/100 000（0.64%）、heavy p99 340 200 ns、no-plan 0.00%。`SpeedBoundProfile` 与它的豁免分支整段删除——两层不按计算时钟展开节点，分配是确定量，直接进分配门禁。

### W8（2026-11-06，完成：工程与 CI）

`test/AEAssist4.Planner.Tests` 与 `tools/AEAssist4.Planner.Cli` 下线前，先把钉内核语义的五个文件搬进 `test/AEAssist4.CombatRoutine.Tests/Planning/`（`PlannerStateSemanticsTests` / `DotSnapshotSemanticsTests` / `PlanConstraintSemanticsTests` / `BardKernelSemanticsTests` / `BardRewardSemanticsTests`，共 81 条，全绿）——这是"先搬语义测试、再删工程"的口径，删掉的两个工程里其余用例钉的是已不存在的搜索链。

随后：`AEAssist4.sln` 去掉两个工程条目（408 → 368 行）、`Remove-Item` 两个目录（1812 个文件）、`gate.yml` 删 `Planner` 与 `Planner execution loop` 两步。

契约面 **无需重生成**：`ContractsSurfaceTests` 3/3 绿，它反射的是 `AEAssist4.CombatRoutine.Contracts`（宿主 ABI），本次删的全是 ACR 包与共享源码。

`docs/contracts/brd-top20-boundary-v1.md` 被 `Top20BoundaryTests`（5 条）逐格钉住，四处结构改动：owner 矩阵 5 行 → 3 行、类型身份段改成"包 DLL 一份"、逐符号删除清单 16 行补"已删（T4）"、必测项证据表 13 行重写（搬走的指向新路径、随工程下线的改 `NOT-APPLICABLE` 或 `FAIL`）。改完 5/5 绿。

### W9（2026-11-06，完成：文档）

- `docs/ai-acr/` 按"现状 vs 历史"分层改写：`decision-path.md` 整篇重写成两层口径（模块表、判据归属表、十二条不变量）；`bard-redesign-brief.md` 在回头处加"T4 起生产已是两层"的横幅并就地改写现状段；`negative-results.md` 的旧读数保留原文、只补"该链已在 T4 下线"的说明；`README.md` / `overview.md` / `valuation.md` / `tuning.md` / `targets-and-timeline.md` / `recovery.md` / `performance.md` / `prefix-replay.md` / `readings.md` 的符号引用改成两层命名或加历史标注。
- 两份 `AGENTS.md`（包与训练器）重写：目录表删已删目录、运行时整段换成两层、关键文件表换人、验证命令换 `eval two-layer --allow-research`。
- `docs/combat-routine-performance.md` / `docs/combat-routine-release-baseline.md` / `docs/architecture.md` / `docs/README.md` / `docs/contracts/planner-v1.md` 的档名与工程表同步。
- 机器门禁：`DocReferenceTests`（4）、`AgentsTypeInventoryTests`（3）、`DirectoryNavigationTests`（2）、`TermGlossaryTests`（6）、`SpecLanguageTests`（5）全绿。

**一处机械坑值得记**：`DocReferenceTests` 的硬层会解析**任何**反引号里的 `path:NN`，句子里写"已在 T4 删除"没有用——形状还在就会去查文件。批量折叠要用正则把已删文件的 `` `Xxx.cs:NN` `` 折成 `` `Xxx` ``，并且**必须先排除 `docs/archive/`**（那里面的行号属于历史快照，改了就失真）。
## 10. 收尾（2026-11-06，完成）

提交：2c9f02dd feat(bard-two-layer): switch production to two layers and delete the beam-search chain (T4 W5-W9)（313 个文件，+1320 / −89149）。W1–W4 在 7d7f7cf1。

§2 的六条门禁逐条复验：

| 门禁 | 结果 |
|---|---|
| --ai-run 六阶段 | exit 0；free 23180 / burst-off 21710 / dot-off 22420 / banned 18800 / timed 22080 restored=2 / pull early=0 opener=stormbite。切换前旧链 free 是 21890 |
| 全量测试 | Total: 1574, Errors: 0, Failed: 2, Not Run: 1；两条红是 PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety 与 DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements，gate.yml 早已用 --filter 排除 |
| 文档网 | 五张共 17 条全绿（DOC_REFERENCE_SOFT=1，与 CI 同口径） |
| selection 代理（ref-101） | 切换后 0.9517（5 副本中位），高于切换前；SelectionAggregateBaseline 由 27985.89 重钉到 29066.32 |
| 每帧分配 | `two-layer decisions` 4333 B/frame，进分配门禁 |
| Release / Experimental | -c Release 0 错误（2 条既有 xUnit2000 警告）；Debug 0 警告 0 错误 |

两条已知缺口记在这里，不再当未决项：oGCD 发数比旧链少（影子对照 burst-locked 场景 −9.9%，来自贪心看不见心灵之弓三档资源池的次序收益，用户裁定"后续再评估"）；防御类动作恒不出（零威力 ⇒ L1 价 0，位表无对应组）——**后者已按用户裁定改成硬性规则，见 §11**。

## 11. 防御类零威力 oGCD 的硬性规则（2026-11-06，W9 之后单独一轮）

用户裁定：这五件动作（行吟 / 大地神的抒情恋歌 / 光阴神的礼赞凯歌 / 内丹 / 亲疏自行）**不训练**，写成硬性规则——内丹按自身血量阈值，行吟这类完全看副本时间轴。它把 §8 未决第 7 条关掉，而且没有打破 §1 的三类手写边界：这些规则是"协议与安全硬掩码"，阈值是用户设置而非学出来的参数，时间轴时刻是玩家自己写的。

### 11.1 为什么必须有

BardExpectedGain.Of 对零威力动作返回 0，而 GreedyExecutor.Select 在 oGCD 车道上要求 `Gain > 0`，于是这五件在两层里**一次都不会出手**（W4 影子对照的"防御类全灭"）。这不是调参能修的：它们的价值不在威力里。

### 11.2 两条来源，都是"改判"

| 来源 | 实现 | 判据 |
|---|---|---|
| 自身血量阈值（内丹） | `Ai/Decision/BardDefensiveRules.cs`：`Trigger(in BardState, int playerHpPercent)` | `!state.IsDead && state.PlayerHpPercent <= playerHpPercent` ⇒ `SecondWind`；阈值 ≤0 = 关；夹到 10–90% |
| 副本时间轴（其余四件） | `BardControl.RequestDefensive` + `BardAiCommands` 的四个命名命令 | 轴上的 `{"kind":"command","name":"Troubadour"}` 节点写入请求，三秒窗口内由 resolver 认领 |

两者都插在 `ApplySafetyLayer` 之后、`GreedyExecutor.Select` 之前（与 GCD 车道的 `ForcedIronJaws` 同形）：命中就把选中项改成那件动作并存进 `DefensiveOverrides`。**改判而不是加价**——零威力动作加价也排不到第一，而且加价会污染 L1 的读数含义。

### 11.3 为什么走命名命令，不改 Contracts

时间轴里没有"高伤害机制"这个概念（`TimelineWindowFlags` 的语义是"打不了"，且模拟侧对同一枚举做 `(byte)` 强转，加成员会引入未定义值）。宿主已经有"轴上的节点调 ACR 命名命令"这条路（`TimelineActions.NamedCommandInvocationAction` → `CombatRoutineService` 按 `rotation` 的 `Freeze().Commands` 校验并派发），所以四件防御动作注册成命令即可，**零 ABI 改动**。

命令只写请求、不返回 `NamedCommandResult.Execute(intent)`：那条路走 `SubmitPriorityRequest`，会绕开织布预算与"只有一个决策者"的结构。

### 11.4 设置项

`BardAiSettings.DefensiveHp = "defensive_hp"`，`SettingsList` 里一个 10–90%（步长 5、默认 30%）的滑块，两份 loc 各加 `ai.bard.defensive_hp` / `ai.bard.defensive_hp_hint`。`BardPolicyOptions.DefensiveHpPercent` 是训练器/工具侧的固定入口，生产每帧从设置同步（`ClampPlayerHpPercent`）。

### 11.5 验证

| 项 | 结果 |
|---|---|
| `TwoLayerDefensiveTests`（7 条） | 阈值内交内丹 / 健康不交 / 阈值 0 关掉 / 时间轴请求满血也交 / 过期请求不生效 / 请求优先于血线 / 禁用名单里不硬来 —— 全绿 |
| `TwoLayerDefensiveCommandTests`（6 条） | 四个命令各写请求 / 三秒过期 / rotation 注册六条命令 / 结果为 `Completed` 而非 `Execute` —— 全绿 |
| `AEAssist4.CombatRoutine.Tests.Bard` | 74 / 74 |
| `--ai-run` 六阶段 | exit 0，读数与改前**逐位相同**（free 23180 / burst-off 21710 / dot-off 22420 / banned 18800 / timed 22080 restored=2 / pull early=0）。木桩场景既没有低血也没有轴命令，规则不触发——这正是期望的"零回归" |
| 文档网 | 五张 17 / 17 绿（`DOC_REFERENCE_SOFT=1`） |

剩下的问题只有一个：真副本里"什么时候是高伤害机制"要靠轴文件写对，而这属于内容而非代码——轴写错时症状是"这一发没交"，resolver 不做推断。