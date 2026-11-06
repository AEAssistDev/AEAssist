> 回答什么问题 / 读者 / 不回答什么：回答 R0.4「任务边界」——共享源码编进哪些程序集、跨程序集公开面今天暴露了哪些链接类型、每个旧符号在重构里是保留/改造/删除/仅测试、每个必测项的证据来源与负责阶段、以及还没定的事由谁在哪一阶段定。读者是 R1–R4 的实施者与 R5/R6 的认证者。不回答机制怎么算（见 `docs/contracts/mechanics.md`、`planner-v1.md`），不回答计分怎么算（见 [brd-top20-score-v1.md](brd-top20-score-v1.md)），不回答清单字段（见 [brd-top20-manifest-v1.md](brd-top20-manifest-v1.md)）。

# Top20 重构的任务边界（`brd-top20-boundary-v1`）

> 状态：**v1，2026-10-30**。本文件是 R0.4 的产物：它把「谁拥有哪份状态」「哪个符号留到哪一阶段」「哪条必测项由谁出证据」写成机读表格，并由 `Top20BoundaryTests` 钉住——表格与工程文件对不上时构建门就红。**它不是完成声明**：只有已交付阶段（R0.1–R0.4、R1.1）的必测项是 `PASS`，其余见最后一节的表。

## 边界

- 本文件只描述**落点与归属**，不改任何行为。改动它不需要动代码；改**代码的链接关系**必须同时改它，否则 `Top20BoundaryTests` 会红。
- 「删除」是**计划删除**，执行在 R4.3（§10.1 的删除纪律：逐符号、按价值迁移测试、不以 grep 一个类名当唯一链证明）。本文件记录的引用数是**2026-10-30 删掉 D3/D4 之后重测的实测值**（同一天早先那一版数字已作废）。已经删掉的符号在证据格里写 **「已删（阶段）」**，`Top20BoundaryTests` 会反过来断言它在 `src` 下再也找不到声明——"只改文档说删了"与"删了但没改文档"都会红。
- 不做：新增 csproj、把 `AEAssist.ACR.Shared` 变成工程引用、为跨程序集复用链接类型而加 `InternalsVisibleTo` 或类型别名。这三件事都会破坏"包内跑的那份内核与测试跑的那份没有第二个副本"。

## 源码 owner 矩阵

单 DLL 包与离线世界编同一份源码，**没有第二个程序集**。矩阵如下（`Top20BoundaryTests` 从各 `.csproj` 的 `<Compile Include>` 反解这四行，再从本表反解一次，两边必须逐项相等）：

| 工程 | 编入的共享源码 | 由哪一侧引用 |
|---|---|---|
| `src/AEAssist.ACR.BardAI` | `Planning/**`, `BardJobFacts.cs`, `Generated/Facts.g.cs`, `BardOpeners.cs`, `PlanSequence.cs`, `SequenceStep.cs` | 生产包（单 DLL）。`Planning/**` 在两层架构 T4 切换后剩 115 个文件（原 119 个，删掉的 62 个只服务旧搜索链） |
| `test/AEAssist4.Simulation` | `BardJobFacts.cs`, `Generated/Facts.g.cs` | 世界（纯库，无 `OutputPath`）。**不链 `Planning/**`**——世界的权威状态不是规划器状态 |
| `src/AEAssist4` | 无 | 宿主只引用 `AEAssist4.CombatRoutine.Contracts`，**不引用任何 ACR 包、不链任何共享源码** |

三条推论（写进测试）：

1. `src/AEAssist.ACR.Shared` 目录里**不存在任何 `.csproj`**。它一旦有工程文件，"链接源码"就会退化成"引用工程"，包里那份类型身份随之改变。
2. 含 `<Compile Include>` 指向 `AEAssist.ACR.Shared` 的工程**恰好是上表两个**。第三个消费者必须同时改本表与测试，而不是悄悄多一份副本。
3. `src/AEAssist4` 的 `<ProjectReference>` 里**不出现** `AEAssist.ACR`。

## 公共接口与类型身份

链接源码的代价是**类型身份分叉**：同名的 `PlannerState` 在包 DLL 里只有一份，`test/AEAssist4.CombatRoutine.Tests` 不再链共享源码（T4 起它引用包 DLL，语义测试跑在包内那份类型上）。T4 切换前 `Planner.Tests`/`Planner.Cli` 各有一份，随两个工程下线。因此：

- **跨程序集公开签名不得暴露链接类型**，除非调用方就是包的消费者（它看到的是包 DLL 里那份）。今天已经暴露、且属于"消费者直接驱动规划器"这一类的，只有这些：

| 公开成员 | 暴露的链接类型 | 消费者 |
|---|---|---|
| `BardControl.Constraints` | `PlanConstraintSet` | 包内 + Trainer |
| `BardPolicyOptions.Constraints` | `PlanConstraintSet` | 包内 + Trainer |
| `BardTwoLayerResolver(…, PlanConstraintSet?, …)` | `PlanConstraintSet` | 包内 + Trainer |
| `BardTwoLayerResolver.CurrentState` | `PlannerState` | 包内 + Trainer |
| `BardConstraintSource.Contribute(long, PlanConstraintSet, out int)` | `PlanConstraintSet` | 包内 |

- **`Contracts` 的扩展只放纯值/接口**（§4.1）。R2.2 要求的新增跨程序集类型（首动作 token、lane 路由结果、attempt 状态枚举）必须是 `readonly record struct` / 纯枚举 / 接口，不得引用任何 `AEAssist.ACR.Shared.Planning` 类型。同一次提交要更新所有宿主适配器、mock 与 `test/AEAssist4.CombatRoutine.Tests/ContractsSurface.txt` 快照（快照 2254 行，条目按全限定名排序）。
- `test/AEAssist4.BardAI.Fidelity` 给包加了 `<Aliases>bardai</Aliases>`：世界与包都编同一份 `BardJobFacts`，不加别名会在同一个编译里撞出同名类型。**新测试工程若同时引用世界与包，照抄这条别名**。
- 纯机制（`Planning/**` 与 `Planning/Jobs/Bard/**`）不得 `using` `AEAssist4.*`（Core）、`Dalamud*`、`System.IO`、任何时钟实现。**没有写成反射门**：`BardMechanics.cs` 今天确实 `using AEAssist4.CombatRoutine.Contracts`（它读 `ActionKind` 的别名），而那条 `using` 在编进包时指向的是合同程序集、不是 Core。这条边界因此靠**编译面**保证——哪些程序集可见由 `.csproj` 决定，`DataBoundaryTests` 的那套反射只在"工程只引用 BCL"时才有判据力。
- 类型身份由 `test/AEAssist4.BardAI.Fidelity/Top20BoundaryTests.cs` 的 `TheOwnerMatrixMatchesEveryProjectFile` 与 `TheSharedSourceTreeIsNotAProject` 钉住：含 `<Compile Include>` 指向 `AEAssist.ACR.Shared` 的工程恰好是矩阵里那两个（T4 之后 `CombatRoutine.Tests` 改引用包 DLL，不再自己链一份），且共享目录里不得出现工程文件——链接式复用的真实事故就是 CS0436。原 `PlanSharedTypeIdentityTests` 随 `Planner.Tests` 下线。

## 逐符号删除清单

类别只有四个值：`保留`（不删，可能搬家）、`改造`（同一职责换成新契约）、`删除`（R4.3 执行）、`仅测试`（只给门禁/oracle 用，不进生产）。引用数是 2026-10-30 在 `src`/`tools`/`test` 下去掉本文件自身后的实测计数。

| 符号 | 类别 | 阶段 | 依据 |
|---|---|---|---|
| `PlanSequence` | 保留 | R4.3 | 宿主通用 Plan 能力的纯值类型，删掉诗人自动起手不等于删宿主 Plan（§10.1） |
| `SequenceStep` | 保留 | R4.3 | 同上 |
| `PlanDefinition` | 保留 | R4.3 | 契约层宿主 Plan 定义，与诗人策略无关 |
| `BardOpeners` | 删除 | R4.3 | 固定自动起手的数据源；21 处引用（含 `HandwrittenBardRotation`、`PolicyRotationHost` 与 6 个 Bard 行为测试）按价值迁移，只锁旧策略输出的快照才删 |
| `BardJobFacts` | 改造 | R1.2 | 职业事实唯一源**保留单源**，但 proc 从 4/5 固定节拍改成概率分布（§4.3） |
| `BardMechanics` | 改造 | R1.1 | 机制内核：推进切片发事件（DoT 跳、充能、状态到期、诗心判定），收益仍由同一份模型算 |
| `BardPlanningKernel` | 改造 | R1.1 | `ApplyAction`/`AdvanceTo` 双入口共用同一结算规则，事件身份只按世代号 + 序号入账一次（§4.2） |
| `BardRewardModel` | 改造 | R1.1 | 跳伤窗口算术抽成 `TryResolveTickWindow`/`TickAtMs`，事件与收益共用一份（§6） |
| `BardActionTable` | 保留 | R1.1 | 动作事实表，机制与投影共用 |
| `BardEventSchedule` | 保留 | R1.1 | 事件顺序事实源 |
|  `BardExactValue` | 仅测试 | R1.1 | 已删（T4）：随旧搜索链下线 |
| `BardModelHash` | 保留 | R4.2 | 模型/机制版本哈希，进入拒载判据 |
| `PlanDeadlineSearch` | 改造 | R3.1 | 推进边补被动收益、候选不得丢截断位、展开前必须过 `IsLegal`、叶值进比较（§6） |
| `PlanIndependentReplay` | 改造 | R3.1 | 与上面同一份结算口径，否则"重放自己的轨迹"对不上 |
|  `PlanLinearValue` | 改造 | R4.2 | 已删（T4）：随旧价值模型下线 |
|  `PlanReplanCache` | 改造 | R2.2 | 已删（T4）：随旧搜索链下线 |
|  `PlanTeacher` | 改造 | R4.1 | 已删（T4）：随旧搜索链下线 |
|  `PlanOracle` | 保留 | R3.1 | 已删（T4）：随旧搜索链下线 |
|  `BardSequenceSearch` | 删除 | R4.3 | 已删（T4）：两层架构的 L1 贪心取代束搜索 |
|  `BardRollout` | 删除 | R4.3 | 已删（T4）：两层架构的 L1 贪心取代 rollout |
|  `BardRolloutRules` | 删除 | R4.3 | 已删（T4）：随 rollout 下线 |
|  `BardOgcdOptions` | 删除 | R4.3 | 已删（T4）：随束搜索下线 |
|  `BardSearchRequest` | 删除 | R4.3 | 已删（T4）：随束搜索下线 |
|  `BardWindowPlanner` | 删除 | R4.3 | 已删（T4）：开窗时机归 L2 位表 |
| `BardWindowSchedule` | 删除 | R4.3 | 同上（26 处引用） |
| `BardSongSchedule` | 删除 | R4.3 | Song 计划层（37 处引用），§10.1 点名 |
| `BardSongCoverage` | 删除 | R4.3 | 同上（22 处引用） |
| `BardPrices` | 删除 | R4.3 | 价格层（29 处引用），§10.1 点名；新链不再有影子价格。**已删（R4.3）**：D3 未过门（留出 −1.98 %，见 `docs/ai-acr/negative-results.md` §15），连同训练器 `Prices/` 与 `eval prices` 一起移除 |
| `BardUtility` | 删除 | R4.3 | 效用模型（56 处引用），§10.1 点名。**已删（R4.3）**：D4 两轮都掉分（−6.9 % / −6.6 %，见 §16），连同 `Utility/` 与 `eval utility` 一起移除 |
| `BardUtilityModel` | 删除 | R4.3 | 效用模型枚举。**已删（R4.3）** |
| `BardUtilityFeatures` | 删除 | R4.3 | 44 维状态特征。**已删（R4.3）** |
| `BardUtilityActionFeatures` | 删除 | R4.3 | 21 维动作特征。**已删（R4.3）** |
| `BardValuation` | 删除 | R4.3 | 旧估值口径（37 处引用），由 `BardRewardModel` 取代 |
| `BardDotValuation` | 删除 | R4.3 | 旧 DoT 定价（124 处引用），快照口径进机制层 |
| `BardDamageModel` | 删除 | R4.3 | 伤害公式搬进共享机制层（136 处引用；R1.1 先在新位置建等价实现，再删这处） |
| `BardTuning` | 删除 | R4.3 | 10 维可训参数（234 处引用）。§10.1 点名；新参数形状由 R4.2 导出契约定 |
|  `BardDecisionLoop` | 删除 | R4.3 | 已删（T4）：两层架构里决策由 L1 贪心 + L2 位直接给出 |
| `BardPolicy` | 删除 | R4.3 | 旧策略（190 处引用） |
|  `BardWindowPlan` | 删除 | R4.3 | 已删（T4）：开窗时机归 L2 位表；歌只保留恢复期续歌 |
| `BardSongPlan` | 删除 | R4.3 | 同上（22 处引用） |
| `BardPolicyOptions` | 删除 | R4.3 | 旧选项袋（32 处引用） |
| `BardControl` | 保留 | R2.2 | 玩家控制面（热键/临时禁用/约束发布），按白名单式迁移语义，未知 key 报错 |
| `BardAiCommands` | 保留 | R2.2 | 热键命令面，`frame.Header.SampledAtMs` 时基口径不变 |
| `BardAiSettings` | 改造 | R2.2 | 去掉起手序列选择，保留爆发/DoT/禁用/临时禁用时长；i18n 键同步删改 |
| `BardCandidateGate` | 改造 | R2.2 | 候选资格检查迁到唯一链的 recheck 步 |
| `BardSafetyPolicy` | 改造 | R2.2 | 安全语义保留并转向新链；§8 要求分别报"自动候选违规/被宿主拦截/实际非法请求" |
|  `BardTargetArbiter` | 改造 | R2.1 | 已删（T4）：目标由每敌一发候选逐个计价 |
| `BardObservation` | 改造 | R2.1 | 五列字段矩阵（来源/单位/已知性/失效/消费者）；`Submitted` 计数必须与 `Confirmed` 折叠（§5.5） |
|  `BardResolver` | 改造 | R2.2 | 已删（T4）：由 `BardTwoLayerResolver` 取代 |
|  `BardPlannerBridge` | 改造 | R2.1 | 已删（T4）：由 `BardStateProjector` 直接投影 |
| `BardDiagnostics` | 改造 | R2.1 | 读数改为从投影取，不再读旧策略内部字段 |
| `PlannerTargetLifecycles` | 改造 | R2.1 | 目标生命周期必须是投影结果，不是观测后回填 |
| `TargetLifeEstimator` | 改造 | R2.1 | 目标存活估计进投影；14 处引用里 12 处是它自己的测试 |
| `BardRecoveryController` | 改造 | R2.2 | 死亡/复活恢复按 §8 的"失败恢复"价值迁移到新链 |
| `BardSessionMemory` | 改造 | R2.2 | 会话记忆按回调 epoch 与 publication generation 重做 |
| `BardTimeline` | 改造 | R2.1 | 时间轴证据与"策略可见的预测"分开（§3.4） |
| `BardBurstPhase` | 保留 | R2.1 | 爆发相位是职业事实，投影消费 |
| `BardState` | 改造 | R2.1 | 状态袋改成带已知性的投影状态 |
| `BardTarget` | 改造 | R2.1 | 目标键含 session/epoch + ObjectId + 重生代次 |
| `BardDeathSnapshot` | 保留 | R2.2 | 死亡快照是恢复链的输入 |
| `BardStatusIds` | 保留 | R1.1 | 状态 id 事实 |
| `BardAction` | 保留 | R1.1 | 动作枚举，机制与投影共用 |
| `BardActionDef` | 保留 | R1.1 | 动作定义 |
| `BardActions` | 保留 | R1.1 | 动作目录 |
| `BardConstraintSource` | 保留 | R2.2 | 约束发布口，`Contribute` 语义不变 |
| `BardAiPlans` | 删除 | R4.3 | 固定起手序列的 plan 构造（18 处引用），随自动起手退出；宿主 Plan 能力本身保留 |

## R4.3 删除记录

本次执行只覆盖**叶子层两条 opt-in 研究臂**，主链一行未动。记下来的不只是删了什么，还有"为什么这批能删、那批不能"。

**已删**（全部在 2026-10-30 一次完成，`git status` 全部是 ` D`）：

| 位置 | 内容 |
|---|---|
| `src/AEAssist.ACR.BardAI/Ai/Valuation/` | `BardPrices.cs`、`BardUtility.cs`、`BardUtilityFeatures.cs`、`BardUtilityActionFeatures.cs` |
| `tools/AEAssist4.BardAI.Trainer/Prices/` | `Nnls.cs`、`PriceDocument.cs`、`PriceEpisodePlan.cs`、`PriceFit.cs`（整夹移除，无空壳） |
| `tools/AEAssist4.BardAI.Trainer/Utility/` | `UtilityAdvantageFit.cs`、`UtilityDocument.cs`、`UtilityFit.cs`、`UtilityGateArithmetic.cs`、`UtilityRound.cs`、`UtilitySampler.cs`（整夹移除） |
| `tools/AEAssist4.BardAI.Trainer/Commands/` | `PriceCommand.cs`、`UtilityCommand.cs` |
| `test/AEAssist4.CombatRoutine.Tests/Bard/` | `PriceFitTests.cs`、`UtilityTests.cs` |
| CLI | `--prices*` / `--utility*` 全部开关、`eval prices` / `eval utility` 两个子命令、`KnownEvalSubcommands` 两项、`UsageText` 两行与两段 help |

**为什么是这两条**：生产默认 `null`（`BardPolicyOptions` 原本就是 `Prices = null` / `Utility = null`）、CI 从不运行、负结果早已落盘（D3 Selection −0.73 % / 留出 −1.98 %，门槛 ≤ 0.5 %；D4 两轮 −6.912 % / −6.608 %，门槛 +0.4968 %）。删完叶子表达式是字面量 `BardSequenceValuation.LeafScore(in roll, _horizonEndMs)`，与原 `Prices == null && Utility == null` 分支**逐位相同**——所以这一步不改任何生产读数。

**为什么主链不能跟着删**：约 1500 处引用跨 `src`/`test`/`tools` 三层，且 §10.1 明写"不能删红测试来宣布旧链退出""新旧策略不得同时可选"。主链删除要独立成轮，逐符号重测引用数、逐个测试按价值迁移。

**这一步的验收纪律（值得单独记）**：删掉一个重载会让原调用点**静默绑到另一个重载**。`BardSequenceSearch` 里私有 `LeafScore(in BardRollout, int usedGcdSlots)` 删掉后，`LeafScore(in rootNode.Rollout, 0)` 与 `LeafScore(in node.Rollout, node.Decided)` 照样编译通过——它们会绑到 `public static LeafScore(in BardRollout, long horizonEndMs)`，把 GCD 槽数当成毫秒视界传进去，读数当场变成另一套而不报错。所以删除的验收不是"能编译"，是**逐个调用点看清楚它现在绑到谁**；三处已改成显式 `BardSequenceValuation.LeafScore(in ..., _horizonEndMs)`。

## 必测项证据

每条必测项在**本阶段**就要有证据来源与被指派的阶段（§9 的 R0.4 退出条件：不靠"后补"关闭）。状态只有 `PASS`/`FAIL`/`UNTESTED`/`NOT-APPLICABLE` 四态；未来阶段的必测项一律先写 `UNTESTED` 并点名"已有多少、还缺什么"，**不许**因为"以后会测"就写成 `PASS`。

| 必测项 | 证据来源 | 阶段 | 状态 | 备注 |
|---|---|---|---|---|
| 清单 `unknown` 不补零、必须带 reason | `test/AEAssist4.BardAI.Fidelity/Top20AuditTests.cs` 的 `MissingEventsFileIsExcludedInsteadOfBecomingAZeroRow`、`SparseCombatantInfoLeavesSubstatsUnknownWithReason` | R0.2 | PASS | 缺文件进排除表，不造零行 |
| 同 report 多 actor 不算独立报告 | `Top20AuditTests.cs` 的 `SameReportDifferentFightsShareOneClusterAndOneSplit` | R0.1 | PASS | 60 行 → 60 report cluster / 53 player cluster |
| 重复缓存按动作序列身份选择 | `Top20AuditTests.cs` 的 `DuplicateCachesSelectTheCopyThatReproducesTheSequence` | R0.1 | PASS | 目录名不作判据 |
| 跨 split 复用拒绝 | `Top20AuditTests.cs` 的 `SameReportDifferentFightsShareOneClusterAndOneSplit` | R0.2 | PASS | `leakage` 必须为空 |
| 完全相等样本不判优效、重复 seed 不增有效 n | `test/AEAssist4.BardAI.Fidelity/Top20ScoreTests.cs` 的 `ExactlyEqualSamplesAreNotSuperiorAndStayAtOne`、`DuplicatedSeedsDoNotIncreaseTheEffectiveSampleCount` | R0.3 | PASS | 32 个 seed 仍是 1 个 cluster |
| 未取整阈值（0.979999 不通过） | `Top20ScoreTests.cs` 的 `UnroundedThresholdRejectsAValueJustUnderTheGate` | R0.3 | PASS | |
| 主门看聚类下界而不是点估计 | `Top20ScoreTests.cs` 的 `TheGatewayIsJudgedOnTheClusteredLowerBoundNotThePointEstimate` | R0.3 | PASS | |
| 单侧 5% 分位不是双侧下端改名 | `Top20ScoreTests.cs` 的 `TheOneSidedBoundIsNotTheRenamedTwoSidedLowerEnd` | R0.3 | PASS | |
| 模型误差证书下的保守下界 | `Top20ScoreTests.cs` 的 `WithoutAModelErrorCertificateOnlyInModelResultsArePublished` | R0.3 | PASS | 无证书只发 in-model |
| 源码 owner 矩阵与本契约表格一致 | `test/AEAssist4.BardAI.Fidelity/Top20BoundaryTests.cs` | R0.4 | PASS | 本文件 |
| 转移结果覆盖动作与推进、时间推进也计收益、事件只入账一次 | `test/AEAssist4.CombatRoutine.Tests/Planning/BardKernelSemanticsTests.cs` 的 `AdvanceToNextEventEmitsEveryKindInOrder` + `test/AEAssist4.CombatRoutine.Tests/Planning/BardRewardSemanticsTests.cs` 的 `RewardIncludesDotTicksInTheInterval`、`TransitionRewardPricesTheDeclaredPotencyTier` | R1.1 | PASS | 原 `Planner.Tests` 的转移事件测试随 T4 工程下线，同等语义由搬进 `CombatRoutine.Tests/Planning/` 的 81 条内核语义测试接住：事件按序发出、推进边结算跨过的收益、分账三段之和等于总额 |
| 类型身份无冲突（§9 的 R1.1 退出证据） | `test/AEAssist4.BardAI.Fidelity/Top20BoundaryTests.cs` 的 `TheOwnerMatrixMatchesEveryProjectFile` 与 `TheSharedSourceTreeIsNotAProject` | R1.1 | PASS | 原 `PlanSharedTypeIdentityTests` 随 T4 离线；类型身份分叉现在由 owner 矩阵逐项钉住——共享源码只链进 ACR 包与 `CombatRoutine.Tests` 两处，多一处就红 |
| DoT 刷新不重置相位、逐目标实例快照 | `test/AEAssist4.CombatRoutine.Tests/Planning/DotSnapshotSemanticsTests.cs`（9 条）+ `test/AEAssist4.CombatRoutine.Tests/Planning/BardRewardSemanticsTests.cs` 的 `PerTargetSnapshotsAreIndependentAndTheTickPhaseIsGlobal` | R1.1 | PASS | 三条同时钉住：逐目标独立（1.25 与 1.0 ⇒ 45，不是 40/50；只刷第二个 ⇒ 53）、未知不补 1.0（解锁第二个目标 ⇒ 整段 `NaN`，不是 45；锁定了但倍率读不到同样 `NaN`，不是 20）、相位全局（500 ms 挂上仍在 3000 跳第一跳；1000 ms 刷新后 `(0,9000]` 仍是 3 跳 ⇒ 66，不是 46）。两处变异验证：只扫第一个敌人生效、相位改从锁定时刻起算，都会让这条转红 |
| 概率采样替代 4/5 与 EveryNthUse | `src/AEAssist.ACR.Shared/Planning/PlanRandomSampler.cs` | R1.2 | FAIL | 世界采样已替换；原 `BardProcSamplingTests` 随 `Planner.Tests` 下线，本条现在没有同口径证据。规划 Quadrature 仍只生成 floor(n*p) 的单条确定轨迹，并非机会分支加权或随机 MPC。14 次 80% 的期望为 11.2，单轨迹命中 11 不能证明非线性回报无偏 |
| 改世界未来 seed 不改当前首动作 | `BardRandomBoundaryTests.cs` 的 `TwoDifferentWorldsShareTheSameCurrentDecision`、`AFutureAnswerIsInvisibleToTheCurrentJudgement` | R1.2 | PASS | 同一可观测历史下两个世界交出同一键；换未来答案，逐候选收益逐位相同 |
| 给未来 outcome 不得提高得分 | `BardRandomBoundaryTests.cs` 的 `AFutureAnswerIsInvisibleToTheCurrentJudgement`（第三段：对每个候选塞不塞未来答案收益逐位相同）与 `APastJudgementStopsInsteadOfGuessing`（错键不接受） | R1.2 | PASS | 负控：未来键不解锁当前推进，交回的仍是当前边界键 |
| 逐 parse `EnvironmentSpec`（不可变、时间轴证据与可见预测分开） | `test/AEAssist4.BardAI.Fidelity/Top20EnvironmentTests.cs` 13 条；清单 `environment.worldFacts` 逐维给证据、`policyForecast` 单列已揭示与被扣留 | R1.3 | PASS | 缺 `potion-conditions`（药级按 guid 可分，库存与初始 CD 的 v2 缓存没有）与 `target-lifecycles`（`targetabilityupdate` 全语料仅 901 条、多数 parse 为 0，只能记"确实变过"的窗口）；`target-geometry` 由 `cast` 的 `*Resources` 覆盖（350043/350049 条带坐标）、`party-buff-windows` 由队友 `applybuff/refreshbuff/removebuff` 覆盖（只收打在诗人身上那一路）、`prepull-state` 由 `combatantinfo.auras` 覆盖（语料无任何 `timestamp < startTime` 事件） |
| 短命 add / 药 / 团辅不丢 | 同上 `ShortLivedBuffsSurviveIntoTheWindowTable`（1 秒窗保留）、`ItemUsesAreRecordedWithTheirGuidSoGradesStayDistinguishable`（预拉药记负时刻）、`OnlyTeammateBuffsBoundForTheBardCountAsExogenousInput`（诗人自己的 buff 不计入外生输入） | R1.3 | PASS | 窗口长度实测中位 14 977 ms、最小 44 ms、无零长或负长 |
| 不白送 proc、不重置 CD | `tools/AEAssist4.BardAI.Trainer/Benchmark/ProcScriptDeriver.cs`；`test/AEAssist4.Simulation/SimulatedCombatWorld.Effects.cs` | R1.3 | FAIL | EnvironmentSpec 本身不注入 proc，但现行 fidelity 重放仍 OR cast-only 回看；41 缓存审计至少 650 个推测 grant 无 apply/refresh 证据。范围不能只看清单构造器 |
| 外部保真 cast 一对一匹配与 precision/recall | `tools/AEAssist4.BardAI.Trainer/Facts/FidelityStrictMatcher.cs` + `test/AEAssist4.BardAI.Fidelity/FidelityStrictMatcherTests.cs`（10 条）；报告 `casts.strict` 与 `certification` 的 `cast-recall` / `cast-precision` 两项 | R1.4 | FAIL | 匹配器本身已交付：按 `(动作, 车道, 目标)` 一对一、容差 ±100 ms 锚在 **cast start**、双向报遗漏、偏移只许一个全局值。**认证未达标**：三副本 recall 86.9 / 88.8 / 82.0 %（判据 99 %），precision 93.2 / 99.3 / 97.9 %（m1s 唯一达标） |
| critical mapping 100% 的分母 | `FidelityCertificationBuilder` 的 `critical-mapping` 项 | R1.4 | UNTESTED | 分母须含药/自动攻击/关键伤害/资源与状态事件；目前只对账 cast，该项恒定 UNTESTED 且写清分母为 0 的原因 |
| 投影字段矩阵的五列 | `docs/contracts/brd-projection-v1.md` 的五张表；机读三列在 `src/AEAssist.ACR.BardAI/Ai/Runtime/BardProjectionMatrix.cs` 的 `Rows`；`test/AEAssist4.CombatRoutine.Tests/Bard/BardProjectionTests.cs` 17 条 | R2.1 | PASS | 起点换成 `EmptyUnknown`（0 层 + `Unknown` 戳、量谱一个槽不写、`CombatEndMs` 留未知）；29 个字段逐行给来源档（`Observed`/`Derived`/`Absent`）与用途档；`Absent` 7 行 = `MuseEthos`/`GlobalProcTicks`/`EnemyHitbox`/`Obligations`/`PartyBuffs`/`TimelineEvents`/`Phase`，都是"缺能力"不是"这一帧没读到"；缺口清单只记会改变决策的 5 项 |
| 唯一链：首动作 token 与 lane 路由 | `src/AEAssist.ACR.BardAI/Ai/Runtime/BardTwoLayerResolver.cs`；`test/AEAssist4.CombatRoutine.Tests/Bard/TwoLayerResolverTests.cs` | R2.2 / R4.3 | NOT-APPLICABLE | 旧链的 token/lane 路由随 `BardResolver` 整文件删除：两层没有 plan token、没有首动作让路，每帧只由 L1 贪心直接交一发，因此"选择时消费≠宿主提交"这条缺陷面消失。取代它的契约是"每帧至多一次提交 + 回执对账"，由新 resolver 的 `SubmissionHandedOut`/`SubmissionConsumed` 读数与 `ReconcilePendingSubmission` 覆盖 |
| 宿主两个回归：null-target 通配、双重 terminal | 已修：`src/AEAssist4/Modules/CombatRoutine/Scheduling/AttemptLedger.cs` 的 `FindMatchingAttempt`（精确目标优先 + 唯一缺目标才通配）与 `RecordTerminal`（从同一 attempt 已有终态继承 `EffectiveAtMs`）；测试 `test/AEAssist4.CombatRoutine.Tests/Scheduling/AttemptLedgerTests.cs` 3 条 | R2.2 | PASS | 双目标同技能混合成败不串单（`ARejectionForOneTargetDoesNotSettleTheAttemptOnAnotherTarget`）；一个 attempt 的多条终态事实全部保留生效时刻（`EveryTerminalFactOfOneAttemptKeepsItsEffectiveInstant`）；缺目标在唯一候选时仍被确认（`AMissingTargetStillMatchesWhenItIsTheOnlyCandidate`）。**`DetachedSettlementClockTests`/`PriorityRequestTests` 那两条既存红仍红，是 P5 的数，不属本条** |
| 旧观察/控制/缓存四类缺陷 | `src/AEAssist.ACR.BardAI/Ai/Runtime/BardTwoLayerResolver.cs`；`test/AEAssist4.CombatRoutine.Tests/Bard/DecisionObservationTests.cs`；`test/AEAssist4.CombatRoutine.Tests/Bard/TwoLayerSafetyTests.cs` | R2.2 | NOT-APPLICABLE | 四类缺陷（先记 GCD 再补账、`ReplaceAll([])` 补写、按前缀删来源、观测折叠）都长在已删的 `BardResolver`/旧约束路径上；新链只保留 `BardConstraintSource.ContributeMerged` 的四步合并（自有来源整体替换、其余追加），`TwoLayerSafetyTests` 钉住来源精确匹配、恢复期爆发过滤与织入预算 |
| 内核视界不得当在线终止界 | `src/AEAssist.ACR.BardAI/Ai/Runtime/BardTwoLayerResolver.cs`；`test/AEAssist4.CombatRoutine.Tests/Bard/TwoLayerResolverTests.cs` | R2.2 | PASS | 内核仍以 `new BardPlanningKernel(long.MaxValue)` 构造，在线终止只由死亡 / `CombatEndMs` / 投影出的空未知状态决定；`TwoLayerResolverTests` 的死亡帧与无目标帧两条钉住"不在视界上判死"。原 `PlanFirstIntentTests` 的三条签发/让路测试随 T4 下线（token 机制本身已删） |
| 搜索：被动收益、合法性、截断、叶值 | `test/AEAssist4.CombatRoutine.Tests/Planning/BardKernelSemanticsTests.cs`（10 条）；`src/AEAssist.ACR.Shared/Planning/PlanSearchTruncation.cs` | R3.1 | NOT-APPLICABLE | 旧搜索（`PlanDeadlineSearch` 与 `ScriptedKernel` 那套注入缺陷的夹具）随 T4 整链下线，四类反例没有生产载体；内核的合法性/推进/收益语义改由搬进 `CombatRoutine.Tests/Planning/` 的测试钉住（充能共享、吟游领域缩减、事件顺序、快照定价） |
| 结果结构：三态互斥与停止原因 | `PlanFeasibility`（`Feasible`/`ProvenInfeasible`/`Unknown`）+ `PlanSearchTruncation`（`None`/`Candidates`/`Depth`/`Information`）+ `PlanSearchStopReason` 新增 `Capacity`/`InformationGap`；测试 `PlanSearchCorrectnessTests.cs` 的 `ATuncatedCandidateDomainIsReportedAsCapacityNotAsExhaustion`、`HittingTheDepthLimitIsNotReportedAsExhaustion`、`AnUnreadableRewardEndsAsInformationGapAndKeepsFeasibilityUnknown`、`InfeasibilityIsOnlyProvenWhenTheDomainIsComplete`、`PlanDeadlineTests.EveryStopReasonHasItsOwnName`、既有 `PlanResultTests.cs` | R3.1 | PASS | `Result.IsComplete => StopReason.IsComplete() && DomainComplete`（两个条件都要）；`Feasibility` 只在域收全时才允许给出 `Feasible`/`ProvenInfeasible`；前沿空的归因按截断位分档（`Information`→`InformationGap`、`Candidates`→`Capacity`、否则 `Depth`），不再无条件报 `Exhausted`；两个只差 `TruncateDomain` 的夹具对照证明"域收全才叫已证不可行" |
| 静止虚拟时钟仍能截止 | `test/AEAssist4.CombatRoutine.Tests/ClockPrecisionTests.cs`；`src/AEAssist4/Framework/Services/IComputeClock.cs` | R3.2 | NOT-APPLICABLE | 规划器循环随 T4 下线（`PlannerLoopEnabled` 与 `ComputeClockTests` 一并删除），"预算在静止世界里到点"的机制没有消费者了。`IClock`/`IComputeClock` 两个服务仍由宿主使用，`ClockPrecisionTests.TheProviderIsBuiltOnTheComputeClockAndNotOnTheEnvironmentClock` 继续用反射钉住 provider 的构造参数类型 |
| 高压帧 p99 与 max、无方案率 | `test/AEAssist4.CombatRoutine.Benchmarks/Program.cs` 的 `two-layer decisions` 档（`TwoLayerDecisionScenario`）；报告见 `artifacts/CombatRoutineBenchmarks/benchmark-results.md` | R3.2 | PASS | 真 `BardObservation` + `BardTwoLayerResolver` + 60fps 帧，跑 100 000 帧。高压帧（GCD 真转好的帧）= 641 帧 / 0.64%，heavy p99 **340 µs**、heavy max **578 µs**，都在 1 ms 线内；无方案率 0.00%（全体帧的 98% 空闲由 oGCD 车道"最优 ≤ 0"贡献，已改为只统计高压帧）；每帧分配 **4333 B** 进分配门禁——两层每步都是确定量，不再有速度相关档 |
| 教师 truncated 标签不冒充 terminal | `src/AEAssist.ACR.Shared/Planning/PlanModelBundleLoader.cs` | R4.1 | NOT-APPLICABLE | 教师/rollout 与 `PlanEpisodeTermination` 随 T4 下线，没有 truncated 标签可辨；`PlanModelBundleLoader` 仍在（拒载判据的语义测试保留），但 ACR 包已不装载 plan-model bundle |
| 模型 bundle 拒载 NaN/hash/shape | `src/AEAssist.ACR.Shared/Planning/PlanModelBundleLoader.cs` | R4.2 | NOT-APPLICABLE | 拒绝 NaN / hash / shape 的判据仍在加载器里，但"拒载则 ACR 不启动"的装配点在 T4 被删——包现在只装载 `Resources/directive-policy.txt`（`DirectivePolicyResource.Load` 解析失败即装配失败）。原 24 条 bundle 测试随 `Planner.Tests` 下线 |
| 旧决策零生产构造 | `src/AEAssist.ACR.BardAI/Ai/Runtime/BardTwoLayerResolver.cs`；`test/AEAssist4.CombatRoutine.Tests/Bard/TwoLayerResolverTests.cs` | R4.3 | PASS | T4 把旧决策主链整链删除：`BardResolver`、`BardDecisionLoop`、`BardPlannerBridge`、`BardFirstIntentPort`、`BardValueEstimator`、`Ai/Search/` 整目录、`BardSequenceValuation`、`BardWindowPlanner` 与 62 个只服务搜索的共享内核文件全部下线；生产装配只剩 `BardTwoLayerResolver`（`BardPolicy` 是唯一持有者），"零构造"由编译闭包机械保证 |
| 三副本完整认证 | 无 | R5 | UNTESTED | 需 sealed 域与新采集 |
| 受控实机 | 无 | R6 | UNTESTED | 需显式授权，先只读观测 |

## 未决决策

`当前状态` 只有 `已定`/`进行中`/`未决` 三值。标 `已定` 的必须给出机读契约文件；标 `未决` 的**不许**在实施中被默认值静默填充。

| 决策 | 负责阶段 | 证据来源 | 当前状态 |
|---|---|---|---|
| 人参考序列的计分语义：观测轨迹重计分（A）与策略反事实（C）分开，B 只作机制保真 | R1.4 / R5 | `docs/contracts/brd-top20-score-v1.md` 已冻结 A 侧算式；C 侧参考值未实现 | 进行中 |
| 团辅增量 `w_party` 是否进主门、以及它的认证子门 | R5 | `data score` 的 `--party-weight` 已在设置回执里，但**未认证**；改它会改 settingsHash | 未决 |
| 最小有效样本数（report/cluster floor） | R0.3 / R5 | 清单 `cluster-count-floor` 门为 `UNTESTED`；旧 `n >= 10` 不可替代 | 未决 |
| sealed 域采集（当前 60 份全是 dev 可见） | R5 / R6 | 清单 `sealedAvailable = false`；`sealed-domain` 门为 `NOT-APPLICABLE` | 未决 |
| 阈值锁定：`0.98` / `1.00` / `2pp` / `0.05次` / `10%` / `95%` | R5 | 计分报告 `thresholds-frozen` 门恒为 `UNTESTED` | 未决 |
| 排名维度与 Top20 入选统计量（站点/地区/补丁/副本/难度/分线/指标/截断时刻/过滤） | R0.1 / R5 | 清单只声明 encounter/zone/patch（且后两份 `patch` 为 `unknown`）；`encounter-identity` 门为 `UNTESTED` | 未决 |
| 唯一链的所有者、首动作 token 形状、lane 路由结果类型 | R2.2 | `docs/plans/2026-10-30-bard-top20-unblock.md` 的 WP-MPC 已定：复用 Rotation.OnUpdate/Events，真实帧唯一 owner，本帧 Action/Wait，两 lane 只读，真实 Submitted 关联 AttemptId；生产不调用模拟执行游标。尚未实施 | 已定 |
| 投影字段矩阵的五列归类与 `EmptyUnknown` 构造 | R2.1 | 已定，见 `docs/contracts/brd-projection-v1.md` | 已定 |
| 计算预算口径：`1ms`/`2ms` 计到哪一步（观测/复核/推理/重规划/两车道合计） | R3.2 | R3.2 结论：**`2ms` 是"同帧两车道合计"的端到端上界，不是每条 lane 各 2ms**；`800µs` 是**单次重规划搜索**的预算（`BardPlannerBridge.ReplanBudgetMicros`），观测与投影不计入其中、计入帧总时长。高压帧实测 p99 0.89ms/max 2.20ms 是这条口径的直接读数 | 已定 |
| 教师预算与标签截断口径（多 rollout、方差、teacher 版本） | R4.1 | `PlanEpisodeTermination`（七档）+ `PlanTeacherLabel.Termination/RolloutCount/ReturnToGoVariance` + `PlanTeacher.Aggregate`（样本方差，n−1）；`teacher-labels` 每格报 `terminal=/truncated=/term=` | 已定 |
| 模型 bundle 的拒载边界与"ACR 不启动"的呈现 | R4.2 | 判据收敛到**一处**：`PlanModelBundleLoader.Inspect/Load` 是唯一判定者，`PlanModelBundle` 构造器只保存（第一版把校验写进构造器，于是装载器里那些分支永远执行不到——"看起来在检查、实际是装饰"，已返工）。九档 `PlanBundleRejection` 每档对应一种处置（版本/形状/非有限/环境/黄金缺失/黄金不符/归一/超界/哈希）；生产路径只走 `Load`，它**抛**而不返回可忽略的值。**仍未定**的只有包启动接线（谁来调 `Load` 并把拒绝变成"包不启动"），归 R4.3 | 已定 |
| 旧 schema 显式拒绝名单（配置键、权重长度、报告版本） | R4.3 | 只落了**已删两层的部分**：`--prices` / `--utility` / `eval prices` / `eval utility` 现在按未知参数退出码 2（`Program.cs` 的 `KnownEvalSubcommands` 与 `CliOptions` 的 `case` 表里都已没有它们），这就是 D3/D4 的拒绝名单。但**配置键与权重长度**那两类还要等主链删除：`BardTuning` 10 维与 `BardPolicyOptions` 的旧字段都还在用，现在写"拒绝名单"只能凭空许诺。主链没删，这份名单就无从定 | 未决 |

## 验证

```powershell
dotnet build test/AEAssist4.BardAI.Fidelity -c Debug -p:Platform=x64
test/AEAssist4.BardAI.Fidelity/bin/x64/Debug/AEAssist4.BardAI.Fidelity.exe -noColor -class AEAssist4.BardAI.Fidelity.Top20BoundaryTests
```

`Top20BoundaryTests` 做四件事：从各 `.csproj` 的 `<Compile Include>` 反解 owner 矩阵并与本文件那张表逐项比对；断言 `AEAssist.ACR.Shared` 下没有 `.csproj`、`src/AEAssist4` 不引用任何 `AEAssist.ACR` 工程；断言删除清单里每个符号在 `src/**` 里真的有声明、类别与阶段都在冻结集合内；断言必测项表的证据路径真的存在、四态取值合法。

## 已知未完成项

1. **删除清单的引用数是时间点快照**，R4.3 执行时必须重测并写进删除记录；本文件不构成"已经删干净"的证据。
2. **表中 PASS 只代表该行已有证据，不代表整个阶段关闭。** 2026-10-30 复核撤回唯一链、生产控制接线、高压帧 max、规划随机性和重放不补 proc 的 PASS。`Top20BoundaryTests.CompletedStages` 是允许局部证据的白名单，不是完成证明。R4.1 的标签类型/聚合已完成，**完整终局 teacher 的完整回报语义已在 `WP-Teacher-dev` 落地**（`ComputeIsValueEstimate` 改判 `Termination` 而非尾项；滚动教师不再把 `CombatEndMs` 钉在段视界）；R4.2 的 bundle/loader 已有证据，**训练器与导出已由 `PlanMlpTrainer` + CLI `train-model` 补上，但生产加载（包启动接线）仍缺**；R4.3 仅删 D3/D4，旧决策链仍在。后续顺序与可执行验收以 `docs/plans/2026-10-30-bard-top20-unblock.md` 为准；不为维持旧完成数掩盖失败。
3. **`WP-Teacher-dev` 的训练产物不构成认证证据。** `PlanMlpTrainer` 导出的 bundle 恒为 `source=dev-uncertified` + `dirtySnapshot=true`，`PlanTrainingReport.IsCertified` 是恒假的类型事实。它证明的是"完整回报标签 → 优化器 → 可重载 bundle"这条链可执行，**不是**外部保真或 Top20 收益。另：开发冒烟的样本只来自 `MinimalVerifiable` 与 `BasicMechanics` 两格（视界 600/1800）；后四格（12 000–20 000）在 50 000 节点预算内产不出完整回报，如实登记为未覆盖，见该计划 §4.3。

4. **`w_party`、最小样本数、sealed 域、阈值锁定、排名维度**这五项没定之前，`data score` 只能发 `in-model-only` 读数，不能发伤害认证。
5. 公共接口那一节记录的是**今天**的暴露面；R2.1 逐条决定去留时，`ContractsSurface.txt` 快照与所有宿主适配器必须同一次更新。
