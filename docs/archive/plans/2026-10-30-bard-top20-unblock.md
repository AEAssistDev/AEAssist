# Bard Top20 解阻：真实帧 MPC、完整回报教师与因果重放

> **归档（非现行）**：本轮机制纠错与实测已完成并交付，后续工作由现行交付计划接管，已移入归档。
日期：2026-10-30。静态审查起点：`HEAD 43b794f`（审查开始时工作区 clean）。本页是纠错决定与后续任务卡，配合[原始审查计划](<2026-10-30-bard-top20-refactor-review.md>)使用；代码行号指审查时的实现，后续修改可能使行号移动。

> **交付边界：本轮已修正三项机制，并完成构建、回归与真实缓存重放对照，详见 §7。运行 MPC 接管、完整 teacher 与因果 replay 仍未实施。** 本文及旧计划/边界表已纠正错误完成声明；不得把计划文字、类型容器、helper 测试通过写成生产链已经闭合。没有新下载 FFLogs、读取凭据或运行实机。

## 1. 先作出的设计决定

1. **生产采用每帧重新从真实状态出发的 MPC，只提交首个真实动作。** 保留真实帧投影；模拟 `Advance`、`Apply` 仅属于搜索、离线推演与重放，不作为线上执行事实。
2. **返回意图不是提交成功。** lane 只读 owner 的决策；只有宿主接受请求后的 `Submitted` 才建立已提交事实与 `AttemptId` 关联。`Submitted` 也不是生效或确认。
3. **等待是决策，不是旧搜索入口。** 当前首步是等待、token 无效、无可行 incumbent 或另一 lane 不拥有首动作时，都不能用旧 beam、恢复策略或伪动作填空。
4. **开发训练与外部认证解耦。** 可以在明确标注“未认证”的冻结世界上先完成完整 rollout、优化器与训练 smoke；外部认证约束正式成绩、模型发布与 Top20 结论，不应无限阻塞开发启动。
5. **重放按因果事件复现，不用补运气、扩时间宽限换 recall。** packet 关联、proc 证据来源、快照与生效时刻分清后再更新认证读数；保留双目标与一对一计数。
6. **不设计安全降级系统。** 不新增自动回退、健康分级、复杂事务层或备用策略。缺方案显式等待并计数；现有模型校验失败走已有启动错误面，不自动换旧模型/旧求解器。等待频繁造成的活性失败不得算通过。

## 2. 发现与证据

### 2.1 反复投影与绝对推进冲突的真正原因

[生产桥:583–628](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L583-L628>)先从真实帧投影，再调用回路，并另行推进模拟状态。[RunPlannerLoop:1166–1228](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L1166-L1228>)调用 `loop.Step(_state, declared, out _, in observation)`，还以 250 ms 间隔限制重规划。

[StepAdvance:338–366](<../../../src/AEAssist.ACR.Shared/Planning/PlanExecutionLoop.cs#L338-L366>)从本帧真实投影重新推导下一事件，再要求 `atMs.DueAtMs == wantedAtMs`。但缓存路径包含此前搜索假定已经发生的动作、效果与事件，真实投影不保证包含这些假设。[负结果 §20](<../../ai-acr/negative-results.md#L337-L357>)记录了 `now=5650`、缓存 `advance=5900`、重新推导 `kernelNext=7650`，于是 `LateArrival/StalePlan`；尝试采用 `next` 后仍是 `attempts=20 / adopted=20 / steps=0`。

这不是“所有绝对时间缓存都不可能”，而是把**假想轨迹的下一事件**当成**真实环境必须出现的下一事件**。冻结投影会失去权威事实；同帧追时会虚构真实时间；放宽相等判断没有补齐缺失因果。

更严重的是，[StepAction:414–422](<../../../src/AEAssist.ACR.Shared/Planning/PlanExecutionLoop.cs#L414-L422>)在真实宿主提交前执行 `IsLegal → _kernel.Apply → StepsExecuted++ → AdvanceCursor`。即使丢弃 `next`，缓存游标仍已改变。仅修好 advance，可能开始跳过从未真实提交的动作。

**裁决：生产 bridge 停止调用 `PlanExecutionLoop.Step`；保留搜索内部模拟推进。** 不以 `LoopStepsExecuted > 0` 验收线上接管，不再执行[旧计划:528](<2026-10-30-bard-top20-refactor-review.md#L528>)“同帧追时或暂停投影”的错误二选一。

### 2.2 等待被擦除，token 又被提前消费

- [TryReadFirstIntent:502–542](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L502-L542>)先对齐过去的推进步，随后又跳过全部推进步，包括未来的等待，并给动作写 `NotBefore=now`。这会把“等到未来再打”改成“现在合法就打”。
- [GCD lane:287–307](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L287-L307>)在返回意图前 `ConsumeFirstIntent`、`RecordGcd`；[oGCD lane:376–394](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L376-L394>)同样提前消费并记提交诊断。
- [现有首意图测试:449–476](<../../../test/AEAssist4.CombatRoutine.Tests/Bard/PlanFirstIntentTests.cs#L449-L476>)使用 `ResolveGcd + Use(world)`，没有经过宿主窗口、`ValidateLive`、`Request` 拒绝路径，不能证明消费时机正确。

**裁决：MPC 首版没有生产轨迹游标可消费。** lane 返回候选只写候选诊断；执行记忆只读真实提交/结算历史。首个尚未发生的推进步意味着 `Wait`，不得跳过它去拿后面的动作。

### 2.3 “唯一链”与约束接线仍未闭合

[GCD 恢复 DoT:260–274](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L260-L274>)、[oGCD 恢复歌:356–369](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L356-L369>)仍在 token 之前自动择优；[GCD 旧 Select:313](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L313>)、[oGCD 旧 Select:397](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L397>)仍可在 token 不提供动作时接管。`Free/Weave` 也不能成为第二套策略选招的许可。

[生产约束合并:469–485](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L469-L485>)仍按 `ai.bard:` 前缀过滤并 `ReplaceAll([])` 后重添；已有的 [ContributeMerged:93](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardConstraintSource.cs#L93>)尚未接入该路径。[RecordGcd helper:719–720](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L719-L720>)也仍存在。因此[原计划:281](<2026-10-30-bard-top20-refactor-review.md#L281>)关于这些已删除/已接线的表述不能作为当前完成证据。

**裁决：先断生产调用，再另包清理遗留类型。** 不把一次 MPC 接管扩大成全仓旧目录删除。恢复的禁止条件进入同一约束/合法性来源；恢复要选哪招也交同一求解器。

### 2.4 “尾项非零才是价值标签”是错误验收

[ComputeIsValueEstimate:145–148](<../../../src/AEAssist.ACR.Shared/Planning/PlanTeacherLabel.cs#L145-L148>)用 `Math.Abs(horizonScore) + Math.Abs(terminalValue) > 0f` 判定标签是不是价值估计；[对应测试:592–617](<../../../test/AEAssist4.Planner.Tests/PlanTeacherTests.cs#L592-L617>)明确断言两尾项为零就必须为 false。[滚动教师测试:356–398](<../../../test/AEAssist4.Planner.Tests/PlanRollingTeacherTests.cs#L356-L398>)也把 `ReturnToGo == cumulative reward` 当成否定理由。

正确关系是：从被标注状态开始，完整执行到**真实终局**的未来累计奖励，就是有效的 Monte Carlo return。真终局 `V=0` 正确；因此 `return == 累计未来奖励` 不构成缺陷。非法的是把短搜索窗口冒充战斗终点、混入 root 之前的历史收益，或没有来源地补尾值，不是“尾值恰好为零”。非终局 bootstrap 的预测也可能合法地等于零，不能凭数值识别来源。

[PlanRollingTeacher:105](<../../../src/AEAssist.ACR.Shared/Planning/PlanRollingTeacher.cs#L105>)每段写 `state.CombatEndMs = horizon`，不能直接称完整终局教师。[CLI:175–181](<../../../tools/AEAssist4.Planner.Cli/Program.cs#L175-L181>)单次 `LabelAll` 也不是多次独立 rollout；[Aggregate:327–395](<../../../src/AEAssist.ACR.Shared/Planning/PlanTeacher.cs#L327-L395>)只是可复用的聚合原语。

**裁决：根据 root、真实终止原因、信息来源判定标签可训练性；不得为了让标志为 true 伪造非零 tail。** 证据等级与终止原因仍正交：窗口内最优可以是 `Proven`，但不因此变成完整终局回报。

## 3. WP-MPC：真实帧唯一 owner 与真实提交反馈

**状态：未实施。目标：最小闭合运行协议，不顺便做训练、arena 优化、全目录清理或安全降级。**

### 3.1 实施顺序与固定接口选择

1. 在现成的 [Rotation.OnUpdate / Events:93–95](<../../../src/AEAssist4.CombatRoutine.Contracts/Rotation/Rotation.cs#L93-L95>)接 owner 与反馈；[当前 rotation 装配:77–103](<../../../src/AEAssist.ACR.BardAI/BardAiRotationEntry.cs#L77-L103>)尚未接这两条。不要新造 ABI。
2. owner 每个启用且发布的决策帧只运行一次：同步控制和约束、读已结算执行历史、投影真实帧、做一次有预算搜索，输出本帧 `Action` 或 `Wait(reason,nextReviewAt)`。不持有借用的帧对象；跨调用只留纯值。
3. 生产 bridge 不调用模拟执行回路，也不把自身权威状态推进到未来。搜索内部仍可用 `_kernel.Apply/AdvanceToNextEvent` 展开候选；结果只提取**当前首步**。若首步是未来推进，输出等待，不穿过推进找动作。
4. 两 lane 只读同一份本帧决策：只有归属 lane、已到期且真实复检合法的动作可返回意图；另一 lane、等待、失效、无 incumbent 都不选替代招。移除生产旧 `Select`、恢复自动择优、选择时 `ConsumeFirstIntent/RecordGcd` 与伪提交统计。
5. 暂不跨帧重用轨迹游标/搜索树。250 ms 不能延迟控制、目标变化后的撤销；首版每个决策帧重新从真实状态搜索。预算到期只有本次求解器已找到的可行 incumbent 可以使用，无则显式等待并计数。
6. 使用已有 `ContributeMerged`，按确切来源所有权替换本来源约束，保留外部来源；内容没变时版本不变。

### 3.2 反馈接缝，不加事务系统

[调度器:402–428](<../../../src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs#L402-L428>)已有 `Settle → OnUpdate → Select → Commit`；[提交路径:630–663](<../../../src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs#L630-L663>)在真实 `Request` 成功后才产生 `AttemptId`、记录 `Submitted` 并投递事件。[Deliver:873–878](<../../../src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs#L873-L878>)刷新包视图；[ExecutionHistory:39–61](<../../../src/AEAssist4.CombatRoutine.Contracts/CombatFrame/ExecutionHistory.cs#L39-L61>)包含 attempt、动作、施法者、目标、时间和状态。

实现仅需：lane 返回时暂存本帧候选的 frame/action/target；`Submitted` 事件凭 `AttemptId` 查历史，匹配本帧候选后才建立提交关联。现有帧内同步、至多一次请求顺序足够，无需新增 token 传输协议。高优先级抢占、窗口拒绝、`ValidateLive` 失败或 `Request=false` 没有匹配的成功提交，因此不消费、不记成已执行；下一帧重新规划。

终态按 `AttemptId` 去重并结算。保留已有在途防重/预留，不把“等待一个 attempt 确认”扩成全局冻结所有无关 oGCD。

**完成判据：下文验收 1–4 全过，且生产不再调用旧择优入口。模拟步数、仅直接调用 resolver 的测试、仅 helper 测试，都不替代这一判据。**

### 3.3 2026-10-30 实施记录（WP-MPC 第一遍：验收 4 已闭合，1–3 未做）

本遍只做了验收 4（约束接线），其余三条**未动**。把已经闭合的那一条单列出来，是为了让下一位执行者不必重做它，也避免把"约束接线好了"读成"MPC 接管好了"。

**验收 4 已闭合：`ContributeMerged` 接入生产路径。**

- [BardResolver.Refresh:493–536](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L493-L536>) 原来自己拼这份合并：按 `Source.StartsWith("ai.bard:")` 数出"外部的"、`ReplaceAll([])`、再逐条 `TryAdd` 回来、最后 `Contribute` 一遍。那是计划 §3.1 第 6 条点名的两处错——按前缀误删同前缀的第二个生产者，以及清空那一瞬间版本"非空 → 空 → 非空"跳两次。现在改走 [ContributeMerged:93](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardConstraintSource.cs#L93>)：贡献先落暂存集 → 按**精确来源**保留别人的 → 一次原子替换。
- 读数三层转发：`BardResolver` / `BardPolicy` 各加 `LastConstraintCount`、`LastConstraintVersion`、`ConstraintVersionChanges`、`ConstraintRebuilds`。
- **同时修掉一个自己发现的真缺陷**：约束重建原本在 `BardDecisionLoop.TryBeginRefresh` 那道"每帧一次"的门**之前**，于是同一帧被 GCD 与 oGCD 两条 lane 各重建一次。内容不变时版本不动，所以这个"重建两次"在版本读数上完全看不出来（实测 100 帧里 `ConstraintRebuilds` 比版本变化多 1，`Expected: 103 / Actual: 104`）；代价是每帧多一次 256 格合并数组分配。已把整段移到门之后——门之后与"投影 → 搜索"同属本帧唯一一次刷新，"约束必须在搜索之前是最新的"这条仍然成立。
- 回归 `TheProductionResolverKeepsTheConstraintVersionStableAcrossHundredFrames`（`test/AEAssist4.CombatRoutine.Tests/BardConstraintWiringTests.cs`）：走**生产 resolver**（`BardPolicy.ResolveGcd`）连续 100 帧，判据四句——① `ConstraintVersionChanges` 一次都不涨；② 中途塞进来的同前缀外部约束（`ai.bard: timeline window (planner constraint)`，`ExternalHeld`）100 帧后仍在；③ 玩家真的按下停爆发后版本必须涨一次；④ 同帧两条 lane 只重建一次（`ConstraintRebuilds + 1`）。
- **变异验证**：把 `Owns` 改成 `source.StartsWith("ai.bard:")` ⇒ 单条红（`Assert.Contains() Failure: Filter not matched in collection`，外部约束被当自己人丢了），已恢复。
- **一个绕过的坑**：第一版把 `ConstraintVersionChanges` 的基线取成"上一帧重建后的版本"，于是任何**外部**来源在帧间写集合都会被算到重建头上（`Expected: 0 / Actual: 1`）。改成"重建前后各读一次版本"，版本差分就只描述这次重建自己。

**未做（验收 1–3）**：`Rotation.OnUpdate/Events` 未接、生产 bridge 仍调 `PlanExecutionLoop.Step`、两条 lane 仍在返回意图前 `ConsumeFirstIntent`/`RecordGcd`、旧 `Select` 仍可接管。这三条按 §3.1 是一个整体，不能只做一半。

### 3.4 2026-10-30 实施记录（WP-MPC 第二遍：验收 1–3 已闭合）

第一遍只闭合验收 4；这一遍把剩下三条做完，§3.3 末段那段"未做"由此作废。**四条验收的证据都是生产路径上的行为测试**，不是 helper 测试、不是模拟步数。

**验收 2 已闭合：生产 bridge 不再调用模拟执行回路。**

- 删掉 `PlanExecutionLoop` 的持有与调用（`BardPlannerBridge` 里 `_loop` 字段、`Reset()` 里的重建、`AdvanceThroughOneEvent` 里的 `loop.Step`）。原来 `StepAction` 在真实宿主提交**之前**就 `Apply` 并推进游标 —— 那是"模拟执行冒充真实执行"。
- `AdvanceThroughOneEvent` 现在只做"投影到本帧 → 算一次 → 记下下一个机制边界"，`AdvanceToNextEvent` 交出的 `next` **只进读数不进状态**：`LastEventKind` / `LastEventAtMs` 报告下一个边界，`State` 与 `ProjectedState` 逐位相等、都停在当帧。
- `RunPlannerLoop` 重写成"每个决策帧算一次"：`PlanReplanTrigger.Evaluate` 只回答"为什么"（`LastLoopReplanReason`），**不再决定"要不要算"**；节流只由 `MinReplanIntervalMs` 管（`DeferredReplans`）。原实现的 `if (!decision.ShouldReplan) return;` 会让版本没变的帧永远不算，短战斗里 `PlanAttempts` 恒 0 —— 读起来像"回路没开"，实际是判据把搜索锁死了。
- 新增 `CurrentPlannerState` 转发（`BardPolicy` → `BardResolver` → `_planning.ProjectedState`），验收 2 的"真实状态 `NowMs` 等于 frame"因此可测。
- 回归 `TheOwnerSearchesOncePerFrameOnTheRealProjectedState`（`test/AEAssist4.CombatRoutine.Tests/Bard/PlanFirstIntentTests.cs`）：20 帧 × 250 ms，**每帧两条 lane 都调**之后断言 `CurrentPlannerState.NowMs == frame`，收尾 `PlanAttempts == 20`（不是 40 —— 双 lane 同帧只算一次）。

**验收 3 已闭合：首步是未来推进时等待，不穿过它找动作。**

- `TryReadFirstIntent` 的 `for (...) { if (step.IsAdvance) continue; ... }` 换成单步判据：`if (step.IsAdvance) return false;`。穿过去等于替玩家决定"先做后面那个动作"，而推进步代表的时间点还没到。
- 回归 `AFutureAdvanceMakesTheLaneWaitInsteadOfSkippingAhead`：方案 `[Advance(now+900), IronJaws]`，首帧断言不签意图，`Advance(1_000)` 后再观察则签名且动作正确。
- 变异验证：把跳过逻辑加回去 ⇒ 该条单条红。
- **2026-11-01 补记：lane 层拒绝的五档原因码补齐了，但四档在今天的流水线上够不到。**
  `TryResolveFirstIntent` 原来只有前三档写 `LastIntentRejectReason`（`unknown-action` / `wrong-lane-kind` /
  `burst-switch-held`），后两道——方案点名的目标当帧不在观测的三个槽里、以及复活后十秒的 DoT 保护——是裸
  `return false`，读数上分不出是哪一个拦的（处置完全相反：前者要等重规划，后者是安全门的正常动作）。
  已补成 `target-gone` / `dot-guard`。
  **补完之后才看清的一件事**：token 由 `BardPlannerBridge.TryReadFirstIntent` 签发，它在签之前已经问过
  `_kernel.IsLegal`（包不认识的 id 在那一层就被拒）、`PlanFirstIntentGate.Route` 保证 lane 种类一致、目标身份
  来自同一帧同一份投影 ⇒ **后四档都是纵深防御，不是可达路径**。所以本轮没有为它们编造"打红"的夹具，而是
  在 `AnActionIdThePackageDoesNotKnowFallsBackToTheSearch` 里加了一行 `Assert.Null(planned.LastIntentRejectReason)`，
  钉住"方案被拒时读数是根本没签出 token、不是签了又被 lane 拒"这个顺序。
  变异验证：摘掉 `TryReadFirstIntent` 的 `_kernel.IsLegal` 门 ⇒ 该行红，报文 `Expected: null / Actual: "unknown-action"`
  ——正是分层被打破的形状。

**验收 1 已闭合：返回意图 ≠ 提交成功。**

- 两条 lane 不再"交出即消费"。`ResolveGcd`/`ResolveOgcd` 的归属分支只登记 `PendingSubmission(Action, Key, FrameMs, IsGcd)` 并累加 `SubmissionHandedOut`；`ConsumeFirstIntent()`（GCD 的 `RecordGcd`、oGCD 的 `NoteOgcdCommit`）全部移到 `ReconcilePendingSubmission`，由 `ICombatFrame.ExecutionHistory` 里同键、`OccurredAtMs >= FrameMs` 且 `State == Submitted` 的那一条触发。
- **为什么不能用 `AttemptId` 关联**：lane 返回时还没有 `AttemptId`（`CombatScheduler.Submit` 在 `Request` 成功之后才分配），而 §3.2 又要求"匹配本帧候选后才建立关联"。首版因此用 `(ActionCatalogKey, 帧时刻)` 这对**纯值**做匹配：同帧最多一次提交（`_submittedThisFrame`），同键同帧不可能有二义。等哪天需要区分同键重发，再把 `AttemptId` 从事件里捞回来。
- **当帧看不到当帧的提交**：`PackageView` 在 `Resolve` 之前构造（`CombatScheduler.ExecuteFrame` 的 `:406` vs `:551`）⇒ 回执最早下一帧可见，而调度器在 GCD 转好前不调 resolver ⇒ 实际在 2 600 ms 后那一帧消化。测试因此必须跨过一格 GCD 再断言 `SubmissionConsumed == 1`。
- 回归两条：`AConsumedStepIsNotSignedAgainOnTheNextFrame` 改成走真实调度器（原来绕过宿主直接调 resolver，那次改造正是验收 1 点名的"旧测试"）；新增 `ARejectedSubmissionDoesNotConsumeThePlanStep`，`[Theory]` 覆盖 `ValidateLive` 拒绝与 `Request=false` 两支，判据成对——交出数涨、消费数**不**涨，且下一帧把**同一发**再交一次（后者才是"游标没动"的直接证据）。
- `WorldFramePump` 加可选 `IActionExecutionHost? executionHost = null`：世界自己的宿主放行一切能放的动作，**造不出拒绝**，拒绝路径只能由替身产生。
- **第五句「成功恰好关联一次 `AttemptId`，终态重复不重记」是后来补的**（这一遍当时只有前四句的落点，第五句一直挂在验收表里没有测试）。`AttemptLedgerTests.ASuccessfulSubmissionIsLinkedToOneAttemptExactlyOnce` 钉 ledger：提交边恰好一条 `Submitted` 且 `SubmittedCount == 1`；终态重复到达（**新 sequence** 的确认事件 + `Expire` + `CancelSubmitted` 三条边各来一次）不许再写、不许抬高计数。用新 sequence 而不是重发同一 batch，是因为 `Correlate` 自己有一层 `_consumedEvents` 去重，重发会被那一层挡掉、`Transition` 的"只结算一次"守卫根本没被走到——那样的测试在守卫坏掉时仍然绿。`CombatSchedulerTests.ASubmissionLinksItsResultToTheOneAttemptItCreated` 钉签发处：`LastResult.AttemptId` 必须等于 `Attempts[0].Id`，重复确认后仍只有一条 attempt、`SubmittedCount` 仍是 1。**两条变异**：摘 `Transition` 的 `State != Submitted` 守卫、摘 `FindMatchingAttempt` 的同名过滤——**单改一条不红**（另一层挡住了），两条一起改才红，这本身说明"只结算一次"有两层且缺一层不露馅；把 `ContractExecutionResult.Submitted(id)` 改成 `Submitted(new AttemptId(_epoch, _attempts.NextSequence()))` ⇒ 调度器那条单条红。

**门禁（这一遍结束）**：0 警告 0 错误；`PlanFirstIntentTests` 21/0；`BardPlannerBridgeTests` 16/0；Bard 命名空间 60/0；全量 `CombatRoutine.Tests` 1563 / Failed 2 / Not Run 1（仍是既存 P5 两条）；`Planner.Tests` 762/0；`BardAI.Fidelity` 157/0；`Top20BoundaryTests` 5/0；五条 DocsNets 全绿；基准 exit 0；fidelity 三场 `gate=pass` 且读数**逐位未变**（cast 95.8 / 97.0 / 93.8 %，dot 84.4 / 91.3 / 74.2 %，buff141 96.1 / 95.0 / 89.8 %）。验收 1–3 只改"何时算数"，不改"选哪一招"，所以认证读数不动是预期，不是没生效。

**§3.1 第 1 条（`Rotation.OnUpdate/Events` 接线）：仍未做，且验收 1 没有用到它。** 回执走 `ICombatFrame.ExecutionHistory`，那是 resolver 每帧本来就拿到的字段；`OnUpdate` 与 `Events` 是另一条投递路径，接上不会让验收 1 更成立。这一条继续挂着，等真正需要"帧外反馈"时再动。

### 3.5 2026-10-30 实施记录（WP-MPC 第三遍：为"摘掉旧 `Select`"扫清三个前置缺陷）

计划 `:77` 的最后一条完成判据是「生产不再调用旧择优入口」。直接摘 `Select` 之前先量了一件事：
**接上真实时钟后，方案到底能覆盖多少发 GCD？** 答案当初是 **0**，而读数是**静默的**——`PlanAttempts=122`、
`PlansAdopted=0`、`EmptyPlanAttempts=122`，看起来像"回路正常在跑、只是暂时没方案"。三个真缺陷叠在一起造成它：

**缺陷 A（最隐蔽）：planner 投影把敌人 DoT 槽位的快照写成未锁定。**
`BardPlannerBridge.ProjectEnemyStatuses` 里 `DotSnapshot = PlanDotSnapshot.Unlocked`，注释还写着
"DoT 快照今天没有生产者（观测层不报面板数）"——**那句注释早已过时**：`BardSessionMemory.ProjectDotSnapshots`
从 W1 起就在每次 DoT 刷新时把倍率拍进 `BardTarget.CausticSnapshotMultiplier` / `StormSnapshotMultiplier`。
失效链是 `未锁定 ⇒ BardRewardModel.TryResolveTickWindow 返回 false ⇒ DotSlotValueOver = NaN ⇒ 任何跨
DoT 区间的边读不出分 ⇒ ScoreOfSteps = NaN ⇒ 播种 incumbent 被 PlanDeadlineSearch 静默丢弃 ⇒ HasPlan 恒假`。
修法：新增 `LockDotSnapshot(statusId, nowMs, in target)`，只对 1200/1201 锁、锁定时刻用**观测时刻**、
暴击/直击三项填 `UnknownMilli`（填 0 会被读成"永远不暴击"）、倍率非有限正数时保持未锁定。
回归 `BardPlannerBridgeTests.TheProjectedDotSlotsCarryTheObservedSnapshotMultiplier`（含"非 DoT 状态不锁"
与"倍率 0 时不编 1.0"两条反向断言）；变异验证：换回 `Unlocked` ⇒ 单条红。

**缺陷 B：奖励模型不认识"命中段数"，纷乱箭 3 段在搜索眼里不值钱。**
`BardRewardModel.DirectRewardOf` 只读 `spec.Potency`。世界侧 `SimulatedActionSpecs.BardHitScalings`
明确声明 `98` 与 `7409` 在持有 128 时打 3 段，而内核**根本没有"段数"这个概念**（全 `Planning/` 搜不到）。
新增 `BardHitScalings.HitsOf(in PlannerState, int actionId)`，`DirectRewardOf` 改成
`spec.Potency * hits * PartyProfile.PlayerDamageFactorAt(...)`。探针读数：修前
`withBarrage=280 / withoutBarrage=280 delta=0`，修后 `delta=560`。
回归 `BardHitScalingParityTests`（2 条：与世界侧 `BardHitScalings` 逐条对账 + 钉住"没有声明档位的动作
恒 1 段"，防止族判据把 AoE 也算 3 段）。

**缺陷 C（影响最大）：搜索视界比一个 GCD 还短。**
`BardPlannerBridge.EventHorizonMs = 2_000`，注释还写着"2 秒覆盖一个 GCD 周期"——而
`BardJobFacts.GcdSlotMs = 2_500`。视界短于一格 GCD ⇒ 搜索结构上算不出"动作 → 转好 → 再动作"，
只能退化成"直接推进到视界"，方案首步几乎总是推进步 ⇒ 按验收 3 的判据（首步在未来推进 ⇒ 本帧不签）
**每帧都在等待**。改为 `3 * BardJobFacts.GcdSlotMs`（7 500 ms），并新增 `EventHorizonMilliseconds` 读数
让测试读它而不是复述数字。

**还有一个让路缺陷（已修，见 §3.4 之后）**：GCD lane 原来给 oGCD token **无条件**让路。实测 64 条 token
里 `canOgcd=False` **全部**（`canGcd=True` 全部为真）⇒ 白让路。`PlanFirstIntentGate.Route` / `MustYield`
新增 `otherLaneCanSubmit`，让路以"对方现在真的接得住"为前提；拿不到读数必须传 `false`（让错的方向是
不出手，比少插一发 oGCD 严重得多）。效果：`SimulatorBardScenarioTests` 的 GCD 从 24 发涨到 **49 发**、
整格空转 0 次。

**决定性对照（`CombatRunCheck` 的提交序列）**：
- DoT 锁关（旧基线）：`700 107` → `7500 7409`（落在 128 的 10 秒窗口内，绿）
- DoT 锁开 + A/B 已修、视界仍 2000：`700 107` → `35000 7409`（远超出窗口，红）
- 三处全修好：`700 107` → `10000 7409` → `20000 / 27500 / 42500 / 62500 / 75000 / 102100 7409`

**判据修复暴露出的真实差距（已按冻结规则记录）**：`BardMechanics` 的 `owns-any-status` 只读第一个
状态 id（世界侧 `SimulatedCombatWorld.Effects` 判"任意一条在身"），7409 的前提
`owns-any-status(3861, 128)` 被读成"必须有鹰眼"⇒"纷乱箭 → 辉煌箭"这一对**从未被枚举过**。修好后
oracle 在同一道 1800 ms 题上多走一条 3 段分支：`1040 → 1240`，教师差距 `160 → 360`。
**这是正确性修复暴露的真实差距，不是域放宽**（两侧仍自证最优/未触顶，840 就是世界侧 3×280）。
冻结值已按四栏记录修订（`planner-acceptance-v1.md` 第七节最后一行，200 → 360，"是否已看过 sealed
结果"一栏如实填**是**，并注明那次运行的两格不含本夹具、故不构成改值依据）。

**门禁（第三遍结束）**：0 警告 0 错误；`CombatRoutine.Tests` **1564 / Failed 2 / Not Run 1**（仅既存
P5 两条）；`Planner.Tests` **764/0**；`BardAI.Fidelity` **157/0**；`Top20BoundaryTests` **5/0**；
五条 DocsNets 全绿；基准 exit 0（`all 14 profiles within the gate`）；fidelity 三场 `gate=pass` 且读数
**逐位未变**（95.8/97.0/93.8 %、84.4/91.3/74.2 %、96.1/95.0/89.8 %）。

**仍未做**：旧 `Select`（`BardResolver.cs` 的 GCD/oGCD 两处）与恢复期自动择优仍在。三个缺陷修好让
覆盖从 0 变成"每帧都有方案"，但**摘 `Select` 需要先证明方案覆盖率足够高**——`BardResolver` 每帧
仍拿不到足够多的"GCD 窗口开着且方案给的是 GCD"的帧。这条判据本轮**不勾**，理由与下一步见 §8。

## 4. WP-Teacher：先跑开发训练，认证后重跑正式结果

**状态：未实施。与 WP-MPC 分包；无需先完成生产运行接管才开发纯离线训练。**

### 4.1 拆分依赖，禁止无期限等待

将[原依赖表:431–437](<2026-10-30-bard-top20-refactor-review.md#L431-L437>)中的工作分为两层：

| 层 | 必需输入 | 可以交付 | 不得声称 |
|---|---|---|---|
| `WP-Teacher-dev` | 冻结世界/事实表/求解器版本；相关机制一致性与确定性测试；真实终止语义；完整回报标签 | 合成手算标签、完整 rollout 小数据、优化器、训练 smoke、可重载 bundle | 已通过外部保真认证、正式 Top20 收益、可部署模型 |
| `WP-Teacher-cert` | 外部 R1.4 认证通过的冻结世界与数据身份 | 重采标签、重训/重评、正式报告和后续发布候选 | 用未认证开发结果替代正式分数 |

外部 R1.4 尚未通过，不阻止第一层启动；但已知局部机制错误要先修到该开发夹具内自洽，不能以“开发”名义把错误标签当真值。两层都写明 world/teacher/solver/数据版本。认证改变世界后必须重新生成正式标签与读数。

### 4.2 最小教师与训练算法

1. 固定真实 `CombatEndMs`，滚动搜索只改变搜索 horizon，不改真实战斗终点。teacher 每次从当前模拟状态选首动作，在模拟世界中实际执行并推进，重复到真实终局。这里的推进属于离线 teacher，不是生产运行桥。
2. 标签 root 是被标注状态；累计 root 之后的未来收益，不能带入过去 ledger。真实终局尾值为零。预算/步数/时间截止必须记录 `truncated`，终点未知也不冒充终局；首版不做 bootstrap。
3. 同一 root 用独立 seed 续跑，记录均值、样本方差、有效 rollout 数及总尝试数；`n=1` 方差不可估，保留 `NaN` 而非假零。截断样本首版不进训练，但报告数量、覆盖率和失败原因，不能把幸存样本均值包装成全样本估计。确定性 toy 不为凑次数重复同一条轨迹。
4. 改掉“非零 tail 才有效”的标志和测试；保留截断不得冒充终局、真终局不携带非零未来尾值的约束。
5. 先复用现有[单隐层 PlanMlp:4–46](<../../../src/AEAssist.ACR.Shared/Planning/PlanMlp.cs#L4-L46>)：固定开发配置 `68 → 64 ReLU → 1`，MSE、Adam `lr=1e-3`、batch `128`、最多 `100` epochs、验证 patience `10`、梯度 clip `1`、seed `7`。这只是可复现的开发起点，不是已调优配置，不为 smoke 扩成两隐层。
6. 按 episode 分组划分，不能同轨迹相邻状态泄漏到验证集；归一化和标签尺度只拟合训练集。tiny complete-return 数据证明能拟合，固定 seed 复现；导出/重载预测一致、黄金向量一致，复用既有 bundle 唯一 loader 判据。

**完成判据：下文验收 5–7 全过，报告显式标注未认证；不以训练 loss 下降代替外部保真或游戏效果结论。**

### 4.3 2026-10-30 实施记录（WP-Teacher-dev 第一遍）

验收 5–7 的实现与读数，以及两条**装置前提**——没有它们，这条链会安静地产出零样本。

| 项 | 落点 | 读数 |
|---|---|---|
| 验收 5：`IsValueEstimate` 判据 | [PlanTeacherLabel:145–148](<../../../src/AEAssist.ACR.Shared/Planning/PlanTeacherLabel.cs#L145-L148>) 改为 `ComputeIsValueEstimate(float returnToGo, PlanEpisodeTermination termination)` | 旧三参签名删除；真终局+零回报 ⇒ true；五档截断 ⇒ false |
| 验收 6：滚动教师不再钉终点 | [PlanRollingTeacher:104–106](<../../../src/AEAssist.ACR.Shared/Planning/PlanRollingTeacher.cs#L104-L106>) 删去 `state.CombatEndMs = horizon`；接缝截断与搜索截断分离 | `Planner.Tests` 756/0（当时） |
| 验收 7：训练器 | 新增 [PlanMlpTrainer.cs](<../../../src/AEAssist.ACR.Shared/Planning/PlanMlpTrainer.cs>) | `Planner.Tests` **762 / Failed 0**，其中 `PlanMlpTrainerTests` 6 条 |
| 验收 7：CLI 入口 | `train-model [--starts N] [--budget N] [--out PATH]` | `--starts 8 --budget 50000` ⇒ exit 0，`reloadDrift=0` |

**装置前提 1：真实战斗终点必须落在采样起点之后一个视界以内。** 完整回报标签的定义是"从被标注状态走到真实终局"，而 `PlanCurriculum` 的视界是 600–20 000。用 `BardPlanningKernel(60_000)` 当固定终点时，每个采样起点都在 60 000 之前、视界又远小于它 ⇒ `Termination` 恒为 `HorizonReached` ⇒ **一条完整回报都产不出来**，而报错只会说"样本太少"。`train-model` 因此按阶段把每个起点的 `CombatEndMs` 钉在"起点 + 本阶段视界"。这不是把搜索视界冒充终点：终点是给定并标注到的，换视界同时换终点，而"换了终点还算不算同一个问题"由标签自己的 `Termination` 回答。

**装置前提 2：节点预算要显式给小。** `PlanOracleLimits.Small` 的 500 000 节点在真实诗人域上单次标注就要数十秒，六阶段 × N 起点会跑成小时级。开发冒烟要的是"链路跑通且标签是完整回报"，不是"标签最优"；预算小只会让 `Confidence` 停在 `BudgetLimited`，**不影响** `Termination` 与 `ReturnToGo` 的可读性。

**实测读数（`--starts 8 --budget 50000`，100 s）**：

```
train-model: examples=18 truncated=165 unreadable=89 starts=8 budget=50000 stages=6
  MinimalVerifiable/s00..s07: terminal=1/1        ← 每起点 1 条，全部是完整回报
  BasicMechanics/s00: terminal=6/8 · s01: 4/8 · s02..s05: 0/1 · s06..s07: 0/8
  FullCycle / NonStandardResources / Disruption / Obligations: terminal=0/8（每起点）
train-model: uncertified hidden=64 epochs=35 best=25 train=369.96 validation=0.323498 n=8/3/7 of 18
```

⇒ **后四格（视界 12 000–20 000）在 50 000 节点预算内一条完整回报都产不出来**：那些窗口里搜索撞预算（`BudgetReached`），标签如实记成截断而不冒充终局——这正是验收 5 要的行为。生产完整回报需要更大的节点预算或更强的搜索，**未达成的部分登记在此，不用"课程有六格"掩盖**。

**2026-11-01 补充：原因量清了，不是"预算给小了"。** 后四格的 oracle 读数（`FullCycle`，视界 12 000 ms）在 200 000 与 2 000 000 两档节点预算下分别是 `expanded=200007 / 2000009`、`proven=False`（两档都 `False`），同时 `actionCap` 从 165 万涨到 2008 万、`maxDepth` 一路撞到 `MaxActions + MaxWaits` 的上限。⇒ 12–20 秒视界上做**已证最优的穷举**，节点数在 10⁶–10⁷ 量级，涨预算只会让 `expanded` 同比增长而不让 `proven` 翻真。**唯一先前的误判**是把"`steps` 恰好等于 `MaxActions + MaxWaits`"当成因果（放大 `MaxWaits` 后 `steps` 从 12 变 14、`termination` 一字未变）。要覆盖后四格得换求解器（有界近似 + 误差 ledger）或改课程定义（短视界拼接），两者都会动 §4.2 的固定配置或 §6 的验收口径，**属计划外决策，未做**。完整读数见 `docs/ai-acr/negative-results.md` §41。

**一条会撒谎的读数已经堵住**：划分按 episode 键哈希分桶，只有十几个 episode 时桶分配可以极度倾斜（实测 `--starts 6` 得到 `8/1/7`）。`ValidationCount=1` 时"验证损失"只是那一条的误差，读起来却与"验证过了"完全同形。`train-model` 因此在三桶任一少于 2 时 `FailGate`，而不是印一行软提示。

**仍未做**（属 `WP-Teacher-cert` 或不属本轮）：外部 R1.4 认证后的重采重训重评、bootstrap、同 root 独立 seed 的批量 rollout（`RolloutCount` 仍是 1）、模型发布与旧链删除。

## 5. WP-Replay：packet 因果重建与事件时序

**状态：未实施。本轮只立任务卡；不得先调宽限/回看窗口刷高 recall，再称认证通过。**

### 5.1 现有证据与必须保留的事实

- [FflogsEvent:64–66](<../../../tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsEvent.cs#L64-L66>)已有 `PacketId`。但[日志 buff 合并:248–316](<../../../tools/AEAssist4.BardAI.Trainer/Facts/FidelityLogEvents.cs#L248-L316>)只在新 `applybuff` 打开区间时生成 proc anchor；区间内 `refreshbuff` 被合并，不能恢复每一次真实 grant。[FindAnchor:352–366](<../../../tools/AEAssist4.BardAI.Trainer/Facts/FidelityLogEvents.cs#L352-L366>)还是按时间回看最近 cast。
- [v2 ReadHawksEye:327–347](<../../../tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsV2Importer.cs#L327-L347>)已经读取 apply 和 refresh；问题不是它完全没读 refresh，而是后续[按 OrdinalBefore 归因:24–64](<../../../tools/AEAssist4.BardAI.Trainer/Fflogs/FflogsV2ProcScript.cs#L24-L64>)仍丢失 packet 级原因。
- [cast-only 推断:123–165](<../../../tools/AEAssist4.BardAI.Trainer/Benchmark/ProcScriptDeriver.cs#L123-L165>)为让后面的 proc 动作可达，向前多个候选处补 grant；[世界 ProcAllows:296–323](<../../../test/AEAssist4.Simulation/SimulatedCombatWorld.Effects.cs#L296-L323>)将逐动作证据通道与全局回看通道作 OR。这不是一份严格的观测 grant 脚本。
- [世界 RefreshOnly 判定:156–223](<../../../test/AEAssist4.Simulation/SimulatedCombatWorld.Effects.cs#L156-L223>)用刚到期记录恢复可刷新性，[宽限常量:73](<../../../test/AEAssist4.Simulation/SimulatedCombatWorld.cs#L73>)为 `1_900 ms`。它把“应用晚于 cast”的时序误差变成“到期后还能复活”的机制特权。
- [严格匹配器:79–160](<../../../tools/AEAssist4.BardAI.Trainer/Facts/FidelityStrictMatcher.cs#L79-L160>)已有 used 标记、动作/lane/目标键及 unmatched 表。这是一对一计数的正确骨架，应保留，不退回按相近时间反复复用事件。

### 5.2 固定实施决定

1. **双遍 packet join，先事件后区间。** 第一遍收齐并稳定去重当前报告/战斗/施法者范围内的原始事件，建立 packet → cast/攻击原因索引；第二遍把每条 `applybuff`、`refreshbuff`（以及相关目标状态/伤害事件）关联到原因动作。source/target/事件身份不能丢。分页边界、输入顺序变化、同毫秒事件不影响关联。packet 缺失或原因歧义显式记 unmatched/ambiguous，不默默找最近 cast 伪称 exact。
2. **grant 流与持续区间是两个产物。** 每条有证据的 apply/refresh 都保留 grant 记录；持续区间仍可合并用于 uptime，但绝不能从合并后的 on 区间反推 grant。一个 packet 可有合法多段伤害、多个效果；按效果事件身份去重，不把全部压成一条，也不把同一 grant 重复计数。
3. **v2 grant-only 与 cast-only 推断分开。** 有 v2 grant 观测时，脚本只发有因果证据的 grant，不 OR 旧全局序号回看、不补最近前驱、不与随机采样混用。显式空 grant 脚本表示零次 grant，不等于“无脚本，恢复随机”。只有 cast 的输入保留独立的推断/假设证据等级与独立报告，不能通过混合脚本冒充 v2 精确复现。已知数据缺口要报覆盖不足，不能用推断填完后仍标 exact。
4. **按效果拆时刻，不给所有事件加同一个延迟。** 在动作 cast/snapshot 边界冻结所需量谱、增伤与暴击/直击等快照；对确实延迟应用的目标伤害/DoT/减益，排入带目标身份、快照和到期时刻的因果事件队列；自身即时状态、资源消耗等按对应事实在即时边处理。延迟包只使用冻结数据，不在落地时重读已经变化的 buff。具体即时/延迟分类来自事实与 packet 证据，不靠整场拟合常数。
5. **去掉 1.9 秒复活宽限必须与因果队列同包。** 不先删宽限让整场 DoT 崩掉，也不继续扩大宽限。队列区分 cast 时刷新资格/快照与目标应用时刻；到期/移除/目标消失同刻有确定顺序。只有在合法因果动作捕获了刷新资格时才按规则应用；cast 时本就不存在或已真正过期的 DoT，不得因“最近到期”而复活。改写[现有宽限测试:166–229](<../../../test/AEAssist4.CombatRoutine.Tests/Bard/B1aSemanticsTests.cs#L166-L229>)，用真实因果夹具替换“刚过期还能续”的期待，不是简单删测试。
6. **保留双 target。** packet 因果关系、延迟效果、DoT 槽、快照、到期、跳伤和计数都保留目标身份及生命周期；不能为了匹配把 add 合并为 boss。同一 cast 对两目标的合法效果各自计入，目标消失后不投递到另一目标。
7. **计数一对一，禁止 recall > 1。** cast 与效果按各自事件类型和分母匹配，不混用“一发多段”与“多发 cast”。保留 `matched + unmatchedLog == logTotal`、`matched + unmatchedWorld == worldTotal`；`matched <= min(logTotal, worldTotal)`，分母非零时 recall/precision 均在 `[0,1]`。无分母报不可测；禁止用夹紧到 1 隐藏重复计数。

### 5.3 WP-Replay 最小专属回归

- 各自有 packet 因果归属的一次 apply + 两次 refresh，即使合成一个持续区间，仍保留三条 grant；事件乱序、跨页重复不改变结果，真实不同事件不被去重吞掉。
- v2 明确无 grant，但后面存在 proc cast：必须暴露无法复现/缺证据，不得从 cast-only 回看补发；显式空脚本不采样。cast-only 单独标推断等级。
- cast 后自身增益消失、目标效果稍后落地：伤害/DoT 使用 cast 快照；即时状态不被无差别推迟。原生状态到期时刻随真实应用边确定，不靠 1.9 秒复活。
- 双目标、两条 DoT 同时到期与错开到期、目标提前消失：分别保留，绝不串目标；真正缺失的 DoT 不能被 Iron Jaws 新造。
- 多段伤害、重复输入、缺一个 log/world 事件：计数守恒，recall/precision 不超过 1，unmatched 表非空时整场汇总不能丢失。

测试落点优先复用[v2 导入测试](<../../../test/AEAssist4.CombatRoutine.Tests/Dataset/FflogsV2ImporterTests.cs>)、[保真门测试](<../../../test/AEAssist4.BardAI.Fidelity/FidelityGateTests.cs>)、[世界语义测试](<../../../test/AEAssist4.CombatRoutine.Tests/Bard/B1aSemanticsTests.cs>)。先合成夹具过因果与计数，再用冻结真实数据报告回归；不得把旧回看 OR 带来的高 recall 当作新实现必须原样保留的正确性证据。

### 5.4 2026-10-30 实施记录（WP-Replay 第一遍）

已闭合的是 §5.2 的第 1、2、3、7 条。第 4、5 条**只做了一半就被证伪，全部撤回**，如实登记。

**落地（第 1、2 条）：双遍 packet join，grant 流与持续区间分开。**

- `FidelityLogData` 用 `FidelityProcGrant(StatusId, CastAtMs, CauseActionId, Attribution)` 加四档 `FidelityProcAttribution { PacketExact, SingleEvidence, Ambiguous, Unmatched }`，替换原来的 `FidelityProcAnchor`；`FidelityProcGrantDiagnostics` 随报告输出。两条因果通道是 `packetID` 与 `extraAbility.guid`，两者一致才算 `PacketExact`，对不上记 `Ambiguous` 且**不产生** grant，只有一路记 `SingleEvidence`，都没有记 `Unmatched`。
- `FidelityLogEvents.Load` 分两遍：第一遍只建 `packetID → (时刻, 动作 id)`，第二遍才解析 buff 事件。**必须两遍**——原因 cast 晚到是常态（同毫秒排序先给 buff，实测 379 条鹰眼、80 条 BlastReady），边读边查时字典还没建全，403/946 条会被判成"没有包级证据"（`3861` 的 `anchored` 946 → 543、`matched` 655 → 373）。
- 区间锚点也改走 `castByPacket`，`unanchored` 归零。`BuffApplierActions` / `BuildBuffAppliers` / `FindAnchor`（§5.1 点名的"按时间回看最近 cast"）**整条删除**。
- `casts.procGrants` 三场读数：`total = 680 / 963 / 981`，`packetExact` 与 `causal` 同数，`singleEvidence / ambiguous / unmatched` 全 0，`unattributedShare = 0`。本语料的因果证据 100 % 精确，四档机制就位但未触发。

**落地（第 3 条）：grant-only 与 cast-only 不再 OR。**

`SimulatedProcScript` 新增一等字段 `SimulatedProcEvidence { Unscripted, CastOnlyInference, GrantObserved }`；`ProcAllows` 里 `GrantObserved` 是最高优先级，**只认逐发证据、不与序号通道取并集、不回落到概率采样**（"显式空脚本 = 零次 grant"因此可表达）。`ProcScriptDeriver.DeriveFromGrants` 走这条；有因果 grant 时 `MeasureParse` 与 `AlignProcScript` 都分叉到它。

读数（三场 `gate=pass`）：`3861` matched **649/667、918/946、876/932**（曾 280/308/308）；`key-buffs-beyond-141` **1125/1162 与 1561/1611 两场从 FAIL 转 PASS**；cast strict 5345/7589… 见 §7.3 同口径。去掉 OR 反而全面变好——旧实现把"哪个更容易给就给"当成覆盖率，实测白送 650 次假 grant、漏 50 次真的（§7.2），这正是第 3 条要禁的东西。

**落地（第 7 条）：计数守恒，两个撒谎的读数修掉。**

- `MeasureDotWindows` 的 `deltaCounts[delta] += 1` 被写了**两遍**，每一档都是真实窗口数的两倍（m2s 各档之和 852 对 `n = 426`）。删掉重复行后分布之和 = `n`。
- `dot.globalRecall` 的分子用 `log.DotTicks`（全部目标）、分母只数主目标，于是 m2s 报出 `5522/4720 = 117 %`。新增 `BossTargetTicks` 先按 `parse.BossActorId` 筛再匹配；修后 92.4 / 95.3 / 95.6 %，全部 ≤ 100 %。
- 回归：`TheDeltaHistogramCountsEveryWindowExactlyOnce`、`TheGlobalTickRecallNeverExceedsProcessedLogTicks`（后者注释写明"目标身份不在这个函数的键里，调用方必须先按目标筛"）。

**撤回（第 4、5 条）：延迟生效的**数值**不成立。**

世界侧当时写过一个因果队列（判定时刻冻结快照，到期效果排进按时刻排序的队列，`AdvanceStatuses` 按到期时刻切片结算），**但它随第 4、5 条的撤回一起被删掉了**——今天全树搜 `PendingEffects` / `ApplyDelayMs` / `StatusLandingDelay` 都是零命中，`SimulatedCombatWorld.Effects.cs:229` 的 `ApplyStatus` 仍是"施加即生效"，`SimulatedCombatWorld.Time.cs:137` 的 `AdvanceStatuses` 仍按 3 秒全局节拍结算。下面那段读数与撤回理由仍然成立，但**不要把队列当成还留着的地基**：要重做第 4 条得从零再造一次。原因是两次实测都指向同一结论：

用 `packetID` + `extraAbility` 双路 join 全 91 份缓存量到的是"`applydebuff`/`applybuff` 比 `cast` 晚多久"（`1200/1201 ← 3560` 624 ms、`← 7406/7407` 1292 ms、`141 ← 118` 1070 ms 等）。那是**日志事件到达延迟**。把它当生效延迟声明下去之后：

| | lindwurm | m1s | m2s |
|---|---|---|---|
| DoT 窗口（声明前 → 后） | 346/410 → **346/410** | 484/530 → **484/530** | 316/426 → **316/426** |
| 既有基线回归 | 6 条转红（`BardDamageModelTests.TheModelMatchesTheWorld` 报 `caustic-bite` 预言误差 −66.7 %、`BardAiSnapshotTests` 报 DoT 伤害反而下降、`ReferenceSuiteTests.SelectionKeepsItsScenariosAndAggregate` 29470.97 → 29390.11） | | |

DoT 读数一分未涨、6 条基线回归转红 ⇒ 那组数字不是可用的生效延迟。声明已整体撤回；**队列也一并删掉了，没有保留**（见上一段的更正）。等待一个能把"生效时刻"与"事件到达时刻"分开的读数再声明。

> **2026-10-31 更正（见 `docs/ai-acr/negative-results.md` §38）**：那个读数后来找到了，而且 §5.4 把它判成"到达延迟"**是错的**——它按技能各自不同、同一技能跨 90 场战斗稳定在几毫秒内、且与动画长度单调相关，是游戏内时序。结构上也分得开：`calculateddamage` 与 `cast` 时间戳 **533/533 = 100 %** 相同（快照边 = cast 边），`applydebuff` 与同包 `damage` **2597/2597 = 100 %** 相同（落地边 = 伤害边）。
>
> **但拿到它也不能让第 4 条成立**：`DotTickMs = 3000` 整除 `DotDurationMs = 45000`（15 跳），45 秒窗口在任何相位下恒含 15 个网格点（99 099 个相位×起点组合穷举，违例 0）⇒ **均匀平移落地时刻只改相位、不改跳数**，而 `PassiveValueOver` 结算的正是跳数。那 8/34 个会变的窗口全是被再次施加或战终截短的，方向对称，聚合上互相抵消。所以"读数一分未涨"不是量错了，是这个量**原理上不可观测**。第 4 条因此不再是"等读数"，而是"读数证明它不值"；第 5 条同理（宽限补的不是"落地晚"）。

同时确认第 5 条的**部分**不可单独执行：删掉 `RefreshOnlyGraceMs = 1_900` 而不同时给出生效延迟，`ProcScriptDerivationTests.OffReproducesThePreP2Summary` 的 mean potency 会从 64 741 掉到 66 245→更低的水平（宽限当初就是为这个缝打的补丁）⇒ 第 5 条必须与第 4 条同包，不能先删。宽限与 §5.2 第 5 条要求的"改写宽限测试"因此**仍未做**，回归测试改名与夹具替换也一并待命。

**顺带修掉的一个真缺陷**：`ConsumeOnlyFirstAvailableStatus`（辉煌箭/影噬箭按列表顺序只吃第一个还挂着的状态）在撤回过程中被我误删，`BarrageTakesPriorityWithoutConsumingHawksEye` 两条立刻转红。已按语义重建（新增 `IndexOfOwnedStatus`），两条回绿。教训：`git checkout --` 会连同**未提交**的正确改动一起丢掉，撤回实验前必须先确认该文件里没有别的东西。

**门禁**：`dotnet build AEAssist4.sln -p:Platform=x64` 0 警告 0 错误；`BardAI.Fidelity` **157 / Failed 0**；`Planner.Tests` **762 / Failed 0**；`CombatRoutine.Tests` **1559 / Errors 0 / Failed 2 / Not Run 1**（只剩既存 P5 两条）；五条 DocsNets 全绿；基准 14 项 exit 0；三场 `gate=pass`、`--all` exit 0。

**仍未做**：§5.2 第 4 条的非零延迟、第 5 条的宽限移除与测试改写、第 6 条（双 target 身份在重放侧仍按单目标结构）。

> **2026-10-31 更正**：第 4 条不再是"缺读数"，而是"读数证明它不值"（见上一节的更正框与 `docs/ai-acr/negative-results.md` §38）。第 5 条随之从"待做"改为"已否决"。

### 5.5 2026-10-31 实施记录（WP-Replay 第二遍：§5.3 剩下的四组回归已补）

第一遍遗留"§5.3 五组回归里有三组没有专属测试"。这一遍按计划原文的五组逐条落测试，**全部是合成夹具**（计划 §5.3 明确要求"先用合成夹具过因果与计数"），落在 `test/AEAssist4.BardAI.Fidelity/FidelityGateTests.cs`。`FidelityGateTests` 从 42 条涨到 **45 条**（另有一条既有测试被扩写）。

**先补的一处生产缺陷（§5.2 ① 的"稳定去重"此前只是口头）**：`FidelityLogEvents.Load` 的 proc 事件流没有任何去重，分页边界整行重复会让同一次发放被数成两次。现在按**完整事件身份**（`时刻:状态:类型:目标:包号:extraAbility`）去重——只按"时刻 + 状态"去重会把同一毫秒里两条真实发放吞掉一条。实测真实语料：91 份缓存、24 120 条 proc 事件里 **`exactDuplicates = 0`**，5 695 条 causal grant 落在 5 695 个键上 ⇒ **这条改动不改变任何现有读数**（三场 fidelity 逐位未变可证），它把"没实现"变成"实现了且不改变现状"。

四组回归（每条都做过变异验证或已由读数证明其必要性）：

| 组 | 测试 | 钉住的行为 |
|---|---|---|
| ① 三 grant 合并成一个区间 | `OneApplyAndTwoRefreshesStayThreeGrantsEvenWhenTheyMergeIntoOneInterval` | 一次 apply + 两次 refresh ⇒ `BuffIntervals` 只有 **1** 条，`ProcGrants` 仍是 **3** 条；从合并后的 on 区间反推发数会永远得到 1 |
| ① 跨页重复 / 乱序 | `DuplicateLinesFromAPageBoundaryNeitherAddNorRemoveAGrant` | 整行重复不增不减；**同刻不同包号**的两条是真事件，不能被压成一条；把重复行挪到文件开头结论不变 |
| ② 空 grant 不从 cast 回补 | `AnEmptyGrantStreamStaysAnExplicitZeroInsteadOfBeingBackfilledFromCasts` | `DeriveFromGrants(rows, [])` ⇒ `HawksEyeEvidence == GrantObserved`、两个通道都空、`HawksEyeGrants == 0`；同一份记录走 cast-only 推断得 `CastOnlyInference` / `1` 次 ⇒ **差距必须留在读数里** |
| ④ 双目标不串、不新造 | `TwoTargetsAreNeverCrossedAndAMissingDotIsNotInventedByIronJaws` | 主目标 3 条窗口（同时开、错开关、刷新第二段）+ 小怪 1 条（终点是小怪自己的移除时刻）；小怪身上没有任何 Stormbite；`MeasureDotWindows` 只数主目标 3 条、off-target 1 条 |
| ⑤ 计数守恒 / 率 ≤ 1 | `EveryCountStaysConservedWhenAnEventIsMissingOnOneSide` | `LogTotal == Matched + Missing`、`WorldTotal == Matched + Extra`、`Rate ∈ [0,1]`；缺的那发点名进 `MissingEvents`、重复的那条进 `Extra`，不静默丢也不互相抵 |

**两处踩坑**（都值得记）：
1. `BuffEvent` 夹具原本只能写 `packetID`。`BuildProcGrants` 的 `PacketExact` 要求**两路独立证据**（包号 join 到的 cast + `extraAbility.guid`），只给一路会降级成 `SingleEvidence` ⇒ 两条新测试首跑直接红（`Expected: 3 / Actual: 0`）。给夹具加第六个可选参数 `extraActionId` 之后才对。真实语料里两路齐备是常态（3 829 条全两路），所以夹具必须能表达两路。
2. 双目标那条第一版只写 buff 事件、不写跳伤，于是每个窗口都是"零日志跳" ⇒ 被整窗排除出分母（`dot.emptyWindows`），`Windows` 读出 0。补上 `damage` 事件才测得到"窗口怎么分组"。

**门禁**：`dotnet build AEAssist4.sln -p:Platform=x64` 0 警告 0 错误；`BardAI.Fidelity` **162 / Failed 0**；`FidelityGateTests` **45 / Failed 0**；`Planner.Tests` **764 / Failed 0**；`CombatRoutine.Tests` **1564 / Errors 0 / Failed 2 / Not Run 1**（只剩既存 P5 两条）；`Top20BoundaryTests` 5 / 0；五条 DocsNets 全绿（DocReference 4 / TermGlossary 3 / SpecLanguage 5 / AgentsTypeInventory 3 / DirectoryNavigation 2）；基准 14 项 exit 0；三场 `gate=pass`、`--all` exit 0 且读数**逐位未变**（lindwurm 95.8 / 84.4 / 96.1 / 88.9，m1s 97.0 / 91.3 / 95.0 / 95.5，m2s 93.8 / 74.2 / 89.8 / 100.0）。

**仍未做（本节写于第二遍）**：§5.2 第 4/5 条，以及当时**第 6 条也仍未做**——那时重放侧还是单目标结构，第 ④ 组测试只证明**日志侧**的窗口按目标分开，不证明重放能表达双目标。第 6 条已在第三遍做掉，见 §5.6。

### 5.6 2026-10-31 实施记录（WP-Replay 第三遍：§5.2 第 6 条「保留双 target」）

**结论先说**：第 6 条**没做成**。世界侧加第二个敌对落点这条路走通了、也量出了代价——**严格 cast 掉 17 个点**，于是整体回滚。留下来的只有三处"原本按状态比、现在按目标比"的口径修正与一条回归。

#### 做过并被回滚的（世界侧双落点）

| 位置 | 曾经的改法 |
|---|---|
| [TrainingWorld.cs](../../../tools/AEAssist4.BardAI.Trainer/TrainingWorld.cs) | `SecondaryTargetObjectId = 8`；`Create(..., bool secondTarget = false)` 在真时多放一个敌对实体 |
| [DirectWorldReplay.cs](../../../tools/AEAssist4.BardAI.Trainer/Facts/DirectWorldReplay.cs) | `Run(...)` 末尾加 `bool secondTarget = false`；`HostileTargetFor(row, secondTarget)`——日志 `Target` 写 `party` 的敌对动作落第二落点 |

读数：

| | cast | dot | 严格 cast |
|---|---|---|---|
| 单目标（基线） | 93.8 % | 74.2 % | **7121/7591 = 93.8 %** |
| 双落点（实现后） | 93.8 % | **74.6 %** | **5814/7591 = 76.6 %** |

**为什么是坏交易**：探针显示 m2s 每份 parse 的日志侧 `TargetId` 只有 `7:x, 1:y` 两种（那份探针把日志的 `target` 分类当成了目标身份 —— **这段读数后来被推翻，见 §5.5 末的更正**），世界侧却变成 `7:236, 1:31`——多出来的第二落点把成功提交数从每份约 532 拉到约 1500。也就是说，**它不是在改目标映射，是在改世界的动态本身**：`party` 这个分类把"第二个 boss"和"小怪"混在一起，凡是被归成 `party` 的敌对动作都被丢到第二个 dummy 上，而那些动作本该打主 boss。代价 17 点严格 cast，换 0.4 点、且只用于诊断的 DoT。已 `git checkout --` 回滚这两个文件，`FidelityFightRunner.cs` 里所有 `secondTarget` / `SecondBossActorId` / `SecondaryTargetObjectId` 调用一并摘除（`Select-String 'secondTarget|SecondaryTarget'` 在 `tools/` 零命中）。

#### 留下来的（三处口径修正 + 一条回归）

| 位置 | 改法 |
|---|---|
| [FidelityFightRunner.cs](../../../tools/AEAssist4.BardAI.Trainer/Facts/FidelityFightRunner.cs) | `WorldDotWindows` 找"同状态的下一个事件"时**同时比目标**：`events[next].TargetObjectId != current.TargetObjectId` 也 `continue` |
| [FidelityMeasurement.cs](../../../tools/AEAssist4.BardAI.Trainer/Facts/FidelityMeasurement.cs) | `CollectWorldTicks` 补 `tick.TargetId != window.TargetId` |
| [FidelityFightRunner.cs](../../../tools/AEAssist4.BardAI.Trainer/Facts/FidelityFightRunner.cs) | `WorldDotTicks` 加 `long bossActorId` 参数：`> 0` 时把世界的 ObjectId 换算成日志 actor id，`<= 0` 保留原值（identity 与两条平移控制臂是**世界自比自**） |

**新增回归**：`FidelityGateTests.WorldTicksOnAnotherTargetAreNeverCountedForThisWindow`（`FidelityGateTests` 45 → 46）——同一窗口里另一个目标也有 3 跳，按状态算会得到 6 跳；判据 `Windows == 1` / `Passed == 1` / `CoverageExcess == 0` / `WorldTicks == 3`。变异（去掉 `tick.TargetId != window.TargetId`）⇒ 单条红 `Expected: 1 / Actual: 0`，恢复后 163 / 0。

#### 两条"读数形状像逻辑坏了、其实是编号没对齐"的坑

1. 只补"按目标比"、没补 ObjectId→日志 actor id 的换算 ⇒ 三场 `dot` 列直接塌到 **0.0 / 2.5 / 4.0 %**，而 `cast` 列完全正常。这个形状就是"两套编号没换算"的指纹。
2. 换算之后忘了把两条平移控制臂也换回世界自己编号 ⇒ `dotShift400 windows=0`、`dotShift50=0.0 %`。两条臂是世界自比自，必须传 `bossActorId: 0`。

#### 回滚后的读数（与改动前逐位一致）

`fidelity --all --generated-on=2026-10-30` ⇒ exit 0、三行 `gate pass`：lindwurm **95.8 / 84.4 / 96.1**，m1s **97.0 / 91.3 / 95.0**，m2s **93.8 / 74.2 / 89.8**。`AEAssist4.BardAI.Fidelity` **163 / 0**。

#### 仍然不勾的理由

- 世界侧**没有**第二个落点 ⇒ "同一 cast 对两目标的合法效果各自计入"这条今天根本无从谈起。
- `MeasureDotWindows` 计入门的仍然只有主 boss 那一份：第二个 boss 的窗口只进 `dot.offTarget.otherBoss*`（m2s 383 个），`dot.offTarget.measured` 仍是 `false`。
- 严格 cast 口径与 packet 因果链仍按单目标比；`SimulateTimeline` 仍只有一个主目标。

⇒ **要真做这一条，得先解决"日志的 `party` 分不出第二 boss 与小怪"这个前置问题**（`FflogsSequenceImporter.ClassifyTarget` 只产 `boss` / `self` / `party` / `none` 四档）。在那之前给世界加落点只会让重放偏离日志更远。

#### 更正（2026-10-31）：那个"前置问题"有一半不存在

上面两段的读数**都是错的**，实测推翻：

1. **"日志 `target` 字段全是 `boss` / `self` / `none`，`party` 计数 0"不成立。**
   `artifacts/fflogs/reference-102` 20 份 parse 共 7 982 次施法：`boss=3163 (39.6 %)`、
   `party=4235 (53.1 %)`、`self=584 (7.3 %)`、`none=0`。单份 `p01.jsonl`（`reportId=jHtGCRBJZQ83MD6X`
   fight 1，`bardActorId=7`、`bossActorId=12`）`party=205/338 = 60.7 %`，样例
   `t=13276 id=7409 辉煌箭 kind=gcd target=party`。**`party` 从来不是 0**——那次探针读的不是
   `parse.Actions[].target`。
2. **"`boss2` 分不出来"不成立。** `actors.json` 里一直有 `subType`，`FidelityLogEvents.ReadBossActors`
   早就在读它。按它分 m2s 21 份 parse 的 8 303 次诗人施法：

   | 分类 | 计数 | 占全部 | 占敌对（非 self，7 879） |
   |---|---|---|---|
   | 众数 boss | 3 596 | 43.3 % | 45.6 % |
   | **另一个 boss（`subType=Boss`）** | **2 300** | **27.7 %** | **29.2 %** |
   | 负 targetID（环境 / AoE 哨兵） | 1 252 | 15.1 % | 15.9 % |
   | NPC（小怪，如 Watery Grave） | 731 | 8.8 % | 9.3 % |
   | self | 424 | 5.1 % | — |

   混在 `party` 里的"另一个 boss"是 27.7 %，不是噪声。

已落地的部分：`FflogsSequenceImporter.ClassifyTarget` 增加 `IReadOnlySet<long>? bossActors = null`
参数与 `boss2` 档（判序 `none` → `self` → `boss` → `boss2` → `party`），`FflogsV2Importer` 用
`BossActors(dataset)` 从 actor 表取；`null` 退回旧四档（不猜），空集 ≠ null。**只拆 `boss2` 不拆 `add`**：
`subType` 的 `NPC` 同时装着"Watery Grave 这类小怪"和 `id=-1 name=Environment`（负 targetID 的 AoE 落点），
没有可靠判据能分开。

**仍未做的部分**（所以 §5.2 第 6 条照旧不勾）：重放侧还是单目标结构
（`DirectWorldReplay` 按 `BardActions.Of(action).Target == ActionTargetCompatibility.Hostile` 选
`MainTargetObjectId` / `PartyMemberObjectId`），`boss2` 只影响参考序列的**标注**，
不改任何已冻结读数（三场 fidelity 逐位未变）。要真做双目标，现在缺的不再是"分不出目标"，
而是**世界侧的多落点**——而 §5.5 记的那次失败给的教训仍然成立：给世界加落点会改掉世界的动态本身，
不是改映射。
#### 补记（2026-10-31 第五遍）：世界侧多落点做出来了，读数更差，机制保留、默认关

上面那句"缺的是世界侧的多落点"这一遍补上了，4 个文件：`TrainingWorld.SecondaryTargetObjectId = 8`
与 `Create(..., bool secondTarget = false)`、`DirectWorldReplay.HostileTargetFor(row, secondTarget)`
（**只**把 `Target == "boss2"` 的施法送第二落点）、`DirectWorldReplay.NeedsSecondTarget(parse)`、
`FidelityFightRunner.WorldDotTicks(run, bossActorId, secondBossActorId)`（每个跳按自己的目标换算）、
`FidelityMeasurement.MeasureDotWindows(..., long secondBossTargetId = 0)`（第二 boss 的窗口可计入门）。

m2s 读数：单落点 74.2 % → 双落点只计主目标 **70.0 %** → 两个 boss 都计入门 **59.6 %**
（主目标 298/426、第二 boss 182/379 = 48 %）。**主目标自己也掉 4.2 个点**。

**2026-11-01 更正（含第 61 轮补量）：下面那句"代价不是多算了一个目标，而是资源要在两个落点之间分"是错的。**
同脚本两臂的 cast 逐位相同（`7121/7591`、`worldTotal 7453`），而脚本重放**从不重选 GCD**
（按日志顺序逐条提交）⇒"世界把资源分给了另一个落点"在这里结构上不可能发生。第一版探针把主目标单独量了一遍
（`secondBossTargetId: 0`）：那 426 个窗口**两臂是同一批**、日志跳 `4720` **一字不差**，
**只有世界侧的跳从 4994 掉到 4686**（`shortfall 19 → 41`、`excess 91 → 87`）。

第 61 轮再打一个只看世界侧的探针，**308 跳的去向查清了**：

| 世界侧读数（20 份 m2s） | 单落点 | 双落点 |
|---|---|---|
| 主落点 DoT 施加次数 | **815** | **444** |
| 第二落点 DoT 施加次数 | **0** | **345** |
| 主落点 DoT 总时长 | 21 156 801 ms | 20 975 042 ms（−0.86 %）|
| 主落点跳数 / 第二落点跳数 | 6 685 / 0 | 5 404 / 4 410 |

⇒ **单落点那一臂把每一发 DoT 都砸在主目标身上**（815 发，第二落点 0 发），双落点那臂按日志把其中 371 发
送到第二个 boss。两侧**总时长几乎没变**（−0.86 %）⇒ 不是"窗口变短"，是**主落点身上的施加少了 371 发**。

**所以这两个数不是"好"与"差"，是口径不同**：`SECOND_TARGET=0` 会白送主目标一批本属于另一个 boss 的施加，
`=1` 才如实照日志分派。**不能据此说双落点让保真度变差。** 要判到"哪个口径算真"得先回答
"fidelity 要不要为 DoT 认目标身份"，那是口径决定、不是实现缺陷，**本轮不解决**。
第 6 条仍不勾，但理由改成"口径未决"，不再是"更差"。详见 `docs/ai-acr/negative-results.md` §39 的更正块。
> **2026-11-01 更正（§52）**：这一行上面那两句在本轮之后都过期了——**`dot-all-targets` 已成实测项**
> （报告字段 `dot.allTargets`，读数 84.4 / 83.5 / 65.3 %），"门槛要重新定标"这个顾虑也不成立
> （门槛是 `floor(实测 − 2 pp)` 机械推导的，分母换了它自己会跟）。第 6 条现在只欠**第二 boss 那个口径开关**
> （`SECOND_TARGET` 默认关，理由是"哪一个口径算真"尚未裁定，§39）；打开它之后 m2s 的全目标残差归零。
> 见本节末的更正块与 `negative-results.md` §52。

处置：机制留着、**当时默认关**（`SECOND_TARGET=1` 才开；2026-11-01 的 §59 已翻成默认开），三场读数逐位回到改动前，`dot.offTarget` 的
reason 与 `dotOffTarget` 口径说明按实测数字重写（不留"重放永远只打主目标"这种撒谎文案），
新增回归 `test/AEAssist4.BardAI.Fidelity/SecondTargetTests.cs`（3 条，变异验证单条红）。
**第 6 条仍然不勾**：它要的是"保留双 target 并计入读数"。机制确实保住了、也能计入，
但**计入之后要先定口径**——`SECOND_TARGET=0` 会把另一个 boss 的 DoT 白送给主目标，
`=1` 才照日志分派；哪个算"真"是口径决定（fidelity 要不要为 DoT 认目标身份），不是实现缺陷。
**在口径定下来之前不勾，也不拿"更差"当理由。** 详见 `docs/ai-acr/negative-results.md` §39 的更正块。

### 5.7 2026-10-31 实施记录（WP-Replay 第四遍：§5.2 第 5 条「去 1.9 s 宽限」，**不成立**）

写了因果落地模型（cast 锁资格、`StatusLandingDelayMs` 之后才落到状态表、到期从落地起算），
量完之后**整套回退**。详细读数与判定见 `docs/ai-acr/negative-results.md` §26，这里只留结论与顺序。

#### 量到的两件事

1. **只删宽限**（`RefreshOnlyGraceMs: 1900 → 0`，别的不动）：DoT 通过窗口率 84.4 → **73.7 %**、
   91.3 → **86.0 %**、74.2 不变。闸门仍 pass，但这是 10.7 个点——按计划这一洞必须由因果队列补回。
2. **因果落地模型**（扫延迟档，宽限固定 0）：`900 / 1 100 / 1 300 / 1 500 / 1 700 ms` **全部给出
   83.9 %**；要回到 84.4 % 得给 **3 000 ms**（实测值的 2.3 倍）；`6 000 ms` 让 m1s / m2s 直接 **fail**。

#### 判定

- 1 241–1 332 ms 那个实测间隔**补不满**（83.9 < 84.4）；补满需要的 3 000 ms 与实测矛盾。
- `grace = 1900` 叠 `delay = 1300` 能到 84.4 % ⇒ **延迟与宽限在补同一个洞**，两者都在拿与真实因果
  无关的量去凑。
- 这不算计划要的"因果队列"：延迟是**全局常量**，不是每发 cast 自己的因果链；而 §30 已经证伪过
  "日志里 DoT 起边相对 cast 的间隔 = 生效时刻"（那是事件到达延迟）。
- 实现之后 `B1aSemanticsTests` 3 条转红**不是测试过时**：把"生效时刻"往后推会连带改掉
  "哪一刻开始算挂着"，而后者被 7 条测试与全部既有场景依赖。要动它得把 `AdvanceStatuses`
  按投递边界切片（重写时间推进），不是加一个队列。

⇒ **1.9 s 宽限保留，§5.2 第 5 条不勾。** 已按 `git checkout --` + 手工摘块回退
（`SimulatedCombatWorld.Effects.cs` 还有 WP-Replay 既有改动，**不能整文件回退**）；
回退后 `B1aSemanticsTests` 7/7 绿、三场 fidelity 逐位回到基线。


## 6. Runtime / Teacher 最小验收：仅七项

以下是后续工作包的必需验收，不是本轮测试结果。WP-Replay 的因果回归另见上一节，不能以这里七项全绿代替外部认证。

| # | 必须观察到的行为 | 代码/测试落点 |
|---|---|---|
| 1 | 真实 scheduler 下，窗口关、ValidateLive 拒绝、Request=false 均不产生 Submitted，也不推进执行记忆；成功恰好关联一次 AttemptId，终态重复不重记；高优先级抢占不消费候选 | [宿主提交:630–663](<../../../src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs#L630-L663>)；改造[绕过宿主的测试:449–476](<../../../test/AEAssist4.CombatRoutine.Tests/Bard/PlanFirstIntentTests.cs#L449-L476>)；「一次 AttemptId / 终态不重记」两条在 [AttemptLedgerTests](<../../../test/AEAssist4.CombatRoutine.Tests/Scheduling/AttemptLedgerTests.cs>) 与 [CombatSchedulerTests](<../../../test/AEAssist4.CombatRoutine.Tests/Scheduling/CombatSchedulerTests.cs>)（见 §3.4 末条） |
| 2 | 同帧两 lane 仅一次规划、至多一次请求；真实状态 NowMs 等于 frame；生产不模拟执行 Apply/Advance，不以 LoopStepsExecuted 增长为成功 | [桥:583–628](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L583-L628>)；替换[钉住旧缺口的测试:662–693](<../../../test/AEAssist4.CombatRoutine.Tests/Bard/PlanFirstIntentTests.cs#L662-L693>) |
| 3 | `[future advance, action]` 在未来前只等待；无 incumbent/拒绝/过期不旧 fallback；控制与目标变化当帧撤销，不被 250 ms 挡住；deadline 有/无 incumbent 两支均覆盖 | [首意图提取:502–542](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L502-L542>)；反转[旧 fallback 期待:489–503](<../../../test/AEAssist4.CombatRoutine.Tests/Bard/PlanFirstIntentTests.cs#L489-L503>) |
| 4 | 生产 resolver 连续 100 帧稳定非空约束不翻版本，双 lane 不翻版本，toggle 只变一次；同包前缀但非本来源约束不删除 | [生产合并:469–485](<../../../src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L469-L485>)；已有[helper 测试:413–509](<../../../test/AEAssist4.CombatRoutine.Tests/PlanConstraintSourceTests.cs#L413-L509>)必须补生产接线覆盖 |
| 5 | 完整真实终局 G 可以等于累计未来奖励且 tail=0；截断不能当终局，合法零 bootstrap 也不因数值零失去来源；不伪造非零尾项 | 改[错误数值判据测试:592–617](<../../../test/AEAssist4.Planner.Tests/PlanTeacherTests.cs#L592-L617>)；保留[终止语义:72–116](<../../../test/AEAssist4.Planner.Tests/PlanTeacherTerminationTests.cs#L72-L116>)与[终局尾值:327–346](<../../../test/AEAssist4.Planner.Tests/PlanTeacherTerminationTests.cs#L327-L346>) |
| 6 | 手算中途 root 到固定真实终点；root 之前收益不入标签，搜索 horizon 不改 CombatEnd；截断首版不训练且报告覆盖；同 root 独立 seed 均值/样本方差正确，n=1 方差 NaN | [滚动 teacher:105](<../../../src/AEAssist.ACR.Shared/Planning/PlanRollingTeacher.cs#L105>)；[聚合测试:182–228](<../../../test/AEAssist4.Planner.Tests/PlanTeacherTerminationTests.cs#L182-L228>) |
| 7 | tiny complete-return 数据可拟合；固定 seed 可复现；episode 分组、train-only 归一化；导出/重载同预测与黄金向量；非有限/错 hash 拒载；报告标明未认证 | [现有模型](<../../../src/AEAssist.ACR.Shared/Planning/PlanMlp.cs>)与[bundle 测试](<../../../test/AEAssist4.Planner.Tests/PlanModelBundleTests.cs>) |

### 6.1 2026-11-01 复验（逐项点名跑，不靠全量绿代替）

七项在 2026-11-01 各自**单独点名跑过**，读数如下（命令：`<proj>.exe -noColor -class "<完整命名空间>.<类>"`
或 `-method "<片段>"`；读者可用同样的命令复算）：

| # | 落点（实跑） | 结果 |
|---|---|---|
| 1 | `AEAssist4.CombatRoutine.Tests.Scheduling.AttemptLedgerTests` / `AEAssist4.CombatRoutine.Tests.CombatSchedulerTests` | **6 / 0**、**67 / 0** |
| 2 | `AEAssist4.CombatRoutine.Tests.Bard.PlanFirstIntentTests` / `AEAssist4.CombatRoutine.Tests.Bard.BardPlannerBridgeTests` | **22 / 0**、**17 / 0** |
| 3 | 同上（`AFutureAdvanceMakesTheLaneWaitInsteadOfSkippingAhead` 与 `AnActionIdThePackageDoesNotKnowFallsBackToTheSearch` 都在 `PlanFirstIntentTests` 里） | **22 / 0** |
| 4 | `AEAssist4.CombatRoutine.Tests.BardConstraintWiringTests`（生产接线）/ `AEAssist4.CombatRoutine.Tests.PlanConstraintSourceTests`（helper） | **9 / 0**、**13 / 0** |
| 5・6 | `AEAssist4.Planner.Tests -method "*PlanTeacher*"` / `"*PlanRollingTeacher*"` | **32 / 0**（71.3 s）、**12 / 0** |
| 7 | `AEAssist4.Planner.Tests -method "*PlanMlpTrainer*"` / `"*PlanModelBundle*"` | **6 / 0**、**24 / 0** |

全量同一批：`BardAI.Fidelity` **189 / 0**、`Planner.Tests` **797 / 0**、`CombatRoutine.Tests`
**1576 / Failed 2 / Not Run 1**（只剩既存 P5 两条 `PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety`
与 `DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements`，**不得顺手改**）、
五条 DocsNets 4/3/5/3/2、基准 `all 14 profiles within the gate`、`--ai-run` exit 0、
`fidelity --all` 三场 `gate pass`。

**剩下三条不勾，理由各自记在这里，不要读成"还没做完"**：

- 「生产不再调用旧择优入口」：字面判据今天**做不到而不亏**——oGCD 的旧 `Select` 是歌与爆发开关的
  唯一入口（§8.5，摘掉让歌切换 3 → 0、威力 −17 %），GCD 的 120 次"回退"是队列窗口里的提前排队
  （§31）。把判据改弱成"每个 GCD 机会都由方案交出"能变绿，但那是另一句话，不行。
- §8 第 3 条在线分支：三条实测阻塞（整帧预算的 12 倍 / 压回预算连一条可行轨迹都没有 /
  两套求解器值函数不兼容），见 §8.1 与 `negative-results.md` §40。
- 认证冻结世界后的正式发布门：需要真实 FFLogs 凭据与实机，**属于认证阻断，不报为通过**。

[DecisionObservationTests](<../../../test/AEAssist4.CombatRoutine.Tests/Bard/DecisionObservationTests.cs>)当前主要覆盖 pending/history/freshness，不包含“候选返回后宿主拒绝不得 RecordGcd”的完整回归；不能把它当作验收 1 的替代品。

## 7. 本轮机制修正、证据与实测

### 7.1 已实施的三项修正

| 机制修正 | 实现与回归 | 结果 |
|---|---|---|
| Barrage 优先消耗，不双吃鹰眼 | 通用字段 `ConsumeOnlyFirstAvailableStatus`；7409/16494 的消耗顺序 `[128,3861]`。世界与内核先查持有，再移除首个并停止。世界 `BarrageTakesPriorityWithoutConsumingHawksEye`、内核 `BarrageConsumesOnlyItsOwnStatusBeforeHawksEye` 各覆盖两个技能 | 首发只吃128，第二发才吃3861；其他技能默认仍全量消费。伤害在消费前计算 |
| 诗心满层仍增加 Soul Voice | 两侧 `GrantRepertoire` 按成功 grant 次数加5 SV，不按可见层数增量；SV上限100。世界 `CappedRepertoireStillGrantsSoulVoice`、内核 `RepertoireCapFollowsTheSongButDoesNotStopSoulVoice` | AP/WM 满层不阻止SV增长；自然判定和EA共用后果入口 |
| 贤者歌 EA 即时减少共享 CD | 世界动作 `ApplyGaugeEffect` 后立即 drain pending recast；内核当场减组CD。世界 `EmpyrealInBalladImmediatelyAdvancesTheBloodletterGroup`、内核 `EmpyrealInBalladGrantsSoulVoiceAndAdvancesRecastImmediately` | EA后CD 14400→6900，推进1ms后6899，不二次结算；SV+5、不积诗心层 |

行为回归落点：[世界测试](<../../../test/AEAssist4.CombatRoutine.Tests/SimulatedCombatWorldTests.cs>)、[内核数值测试](<../../../test/AEAssist4.Planner.Tests/Jobs/Bard/BardMechanicsNumberTests.cs>)。新字段贯通技能表→facts-export→Codegen→生成事实→内核动作表，并进入 tableHash；未手改生成物。[事实逐字段对账](<../../../test/AEAssist4.BardAI.Fidelity/FactsReconciliationTests.cs>)及[hash敏感性测试](<../../../test/AEAssist4.CombatRoutine.Tests/Bard/MechanicsProfileManifestTests.cs>)补充布尔字段与消费顺序断言。

- factsHash：`a1fba106c1c4948831179d6727c5ca4fce585d9ad6d59ab0fc4fb7fc176b23dd`。
- tableHash：`bf0e39fba5be4fe336719a21b66ee5a4d81cfc07f0bc193779d65147bd24a8fb`。profile仍是研究口径；hash一致不等于机制已获外部认证，尤其量谱算法变更不全在动作表hash覆盖内。
- 对账夹具使用同一诗心 outcome 序列，避免拿世界采样与内核单轨迹求积比较；**这不证明规划随机期望正确**。

### 7.2 官方规则与冻结 FFLogs 证据

[官方诗人职业指南](<https://na.finalfantasyxiv.com/jobguide/bard/>)给出 EA 获得诗心、每次诗心增加5 SV、Barrage增强一次RA/Shadowbite等规则；本轮用本地缓存交叉核对，不把官方文字无法区分的状态共存行为靠猜测实现。

- 41份缓存中，13次RA在128与3861共存时，13/13仅移除128（0–2ms），3861继续保留至少2496ms。例如[缓存事件](<../../../artifacts/fflogs/v2/GMVC9JRTn4Ndj2vW/f5/events.jsonl#L5850>)相对战斗时刻138226ms。
- 同歌、同gaugeID的满层状态仍SV+5：AP观察237次、WM12次；另MB在0诗心层时SV+5观察510次。`sourceID=null`不能直接等同数据无用；复用已有量谱解码，但同报告多诗人时仍须单独证明actor归属，不能拿职业层面证据冒充逐parse身份。
- proc packet审计：1142条apply与19条refresh，共1161次鹰眼grant，均能按source/packet/extraAbility关联到0–2ms内的cast；其中379条鹰眼、80条BlastReady在同毫秒排序中先于cast，故必须双遍join。[FFLogs calculateddamage说明](<https://cn.fflogs.com/scripting-api-docs/ff/interfaces/RpgLogs.CalculatedDamageEvent.html>)与[xivanalysis适配器](<https://github.com/xivanalysis/xivanalysis/blob/dawntrail/src/reportSources/legacyFflogs/eventAdapter/translate.ts>)也区分动作、伤害计算与执行事件。
- cast-only倒推得到1761次grant，packet观测为1161次；逐事件比较有650次假grant及50次真实遗漏。OR回看不是单纯换候选位置，而会白送运气。
- cast→calculateddamage观测为0ms；cast→实际damage中位延迟：IJ624ms、毒1293ms、风1292ms、RA/Burst1470ms、Apex1069ms、Blast1648ms。不能把所有效果整体平移同一个常数。
- 27条DoT状态记录满足 `cast < expiry/remove < apply`，支持cast捕获刷新资格后延迟应用，不支持到期后cast仍能复活。例[IJ cast](<../../../artifacts/fflogs/v2/16wByGTpaPXvb7WH/f1/events.jsonl#L13086-L13087>)在312642ms，[移除与应用](<../../../artifacts/fflogs/v2/16wByGTpaPXvb7WH/f1/events.jsonl#L13107-L13111>)分别为313176与313266ms。1.9秒宽限暂保留，按WP-Replay同包替换。

### 7.3 验证结果与范围

使用Release/x64，测试进程的TEMP/TMP指向可写工作区；同一输出目录的build串行执行。

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64 --no-restore
# xunit v3：运行各工程 bin/x64/Release 下的 exe -noColor
dotnet Output/Release/Simulator/AEAssist4.Simulator.dll --bard-smoke
dotnet Output/Tools/BardAI.Codegen/AEAssist4.BardAI.Codegen.dll --verify
```

- [完整Release构建](<../../../artifacts/reports/top20-unblock/release-build-final.txt>)：成功，0警告/0错误。
- [Planner完整回归](<../../../artifacts/reports/top20-unblock/planner-tests.txt>)：753，Failed0。
- [Fidelity合成门禁](<../../../artifacts/reports/top20-unblock/fidelity-tests-final.txt>)：153，Failed0。它不是60parse外部认证。
- [Combat完整回归](<../../../artifacts/reports/top20-unblock/combat-tests-final.txt>)：Total1559，Errors0，Failed2，NotRun1。两条失败为此前边界文档已承认的宿主问题：`DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements` expected117100/actual139100；`PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety` expected1/actual2。未修改它们来压绿；不能宣称全套通过。
- `--bard-smoke`退出0；[本次Simulator日志](<../../../Output/Release/Simulator/Log/Log-2026103023.log>)未见 `Framework update ... threw` 或 `OnUpdateFrame error`。这是场景启动烟测，不是长战斗策略验收。
- Codegen verify逐字节一致；新增字段对账、布尔切换与消费顺序hash断言补齐后，[最终定向回归](<../../../artifacts/reports/top20-unblock/targeted-tests-final.txt>)121条、Failed0，Fidelity全套再跑153条、Failed0。独立只读审查未发现三项修复的阻断bug。

旧固定seed快照相应迁移：Selection 29092.31→29470.97；off重放提交5208→5339、GCD2790→2866、oGCD2418→2473、mean potency64741→68346。Barrage短窗模型探针改为只量首发，避免把保留鹰眼的后续资源收益混成两段额外伤害。**这些是机制改正后的尺子迁移，不是策略提升或Top20结论。**

### 7.4 冻结真实60parse的修正前后对照（非认证）

报告位于[本轮产物目录](<../../../artifacts/reports/top20-unblock/>)，分别为 `before-reference*.json` 与 `after-reference*.json`；同一输入只改上述机制，使用report-only，没有调低阈值。

| 旧测量口径 | lindwurm | m1s | m2s |
|---|---:|---:|---:|
| cast matched 前→后/分母 | 5669→5697/5943 | 7453→7581/7813 | 7015→7122/7591 |
| BlastReady matched 前→后/分母 | 62→112/115 | 91→158/165 | 94→153/161 |
| HawksEye matched 前→后/分母 | 442→453/667 | 539→655/946 | 508→591/932 |
| DoT窗口 matched/分母（未变） | 346/410 | 484/530 | 316/426 |

当前仍有回看补proc、延迟队列未实现、目标身份丢失和计数错误。m2s现汇总5522/4720即117%，必须修守恒而不能clamp到100%。以上只用于定位机制修复影响，不是严格cast99%/buff95%/DoT95%/映射100%证书。

## 8. 给下一位执行者的顺序

1. **先开WP-Teacher-dev或WP-MPC中的一个独立工作包**，严格以§6的行为验收关闭；两者无需互相等待。不要把它扩成全仓删除、性能优化、备用策略。
2. **WP-Replay按三个小提交推进**：先packet grant流与显式空脚本；再有目标身份的cast快照/延迟队列并移除宽限；最后双目标与事件计数守恒、重出外部读数。每步先合成反例，再跑冻结真实集。
3. **正式随机搜索仍欠账**：当前 `PlanRandomSampler.Quadrature` 的 `floor(n*p)` 单轨迹不是分支概率加权。14次80%成功的期望为11.2而非11；非线性资源上限/阈值下更不能用一条确定轨迹冒充期望。开发toy可标明确定性；正式teacher/MPC须枚举小分支或独立场景采样，并验证概率和为1、手算期望与世界未来不可见。不得把本轮parity脚本当作修复了它。

   **2026-10-31 进展（见 §8.1）**：接缝与场景枚举已落地，"独立场景采样"这条路可用了——概率和为 1、手算期望、世界未来不可见三条都有专属回归。**仍未做的**：把它接进 `PlanDeadlineSearch`（在线 MPC 那条路），以及 N 的取值与预算（在线每帧只有 800 µs，跑不起多条世界线）。所以这一条**仍然算欠账**，只是从"没有接缝"变成"有了接缝、只在离线教师上用"。
4. 外部认证完成后重采标签、重训/重评；之后才做模型发布、旧链完全删除、Top20统计与实机结论。初始化权重失败直接不启动ACR，不建设复杂恢复工程。
5. **摘旧 `Select` 之前，先证明方案覆盖率**（2026-10-30 新增，第三遍的遗留）。三个前置缺陷（DoT 快照未锁、奖励模型不认段数、视界短于一格 GCD）修好后，方案从"一帧都产不出"变成"每帧都有方案"，但**真正落在"GCD 窗口开着且方案给的是 GCD"的帧仍然很少**。上一轮的实测形状（600 帧 / 60 秒 / 800 µs 生产预算）：`tokenNone=351`（多数帧没有 token，因为首步是未来推进 ⇒ 按验收 3 本帧不签）、`tokenOgcd=207`。摘 `Select` 的正确顺序是：先量清"方案给出 GCD 且窗口开着"的帧占比，再决定是调整搜索的轨迹形状（少用等待推进、动作更靠前）还是调整 `PlanFirstIntentGate` 的跨 lane 让路，**不要**直接把 `Select` 删掉——那会让诗人在方案没覆盖的帧上完全不出手。`BardResolver.cs` 的两处 `Select`（GCD / oGCD）与恢复期 DoT / 恢复歌的自动择优在判据达成前**保留**。

   > **第十遍（2026-11-01）更正：oGCD 那一半的"覆盖率缺口"是分母造出来的，不是缺口。**
   > 此前一直用 `CanSubmitOgcd` 的上升沿数"机会"（60 秒 39–41 个），与方案实际出手数（18–25）一比就得出"四成机会被浪费"。
   > 逐窗口对齐后（同一份夹具）：**39 个窗口里只有 18 个在本步开始时真的有伤害型 oGCD 可用**（失血箭 110 / 死亡箭雨 117 /
   > 九天 3558 / 侧风 3562 / 完美音调 7404 / 碎心 36975 / 共鸣 36976 / 光辉 36977），而方案恰好在 **18** 个窗口里交出了意图——
   > **39 / 39 逐窗口一致，零例外**。`CanSubmitOgcd` 只说明"机制上允许提交一发 oGCD"，不说明"这一发存在"；真实可插密度由复唱决定
   > （九天 15 秒、碎心 60 秒、失血箭族 15 秒三层充能、完美音调要诗心），60 秒凑不出 39 发。
   > 永久回归 `PlannerCoverageTests.EveryOgcdWindowWithAReadyShotGetsOne` 钉的是**对应关系**（有东西可插却没出手、
   > 或没东西可插却出手，都算违例），变异（把"可用"集合扩到非伤害型 oGCD）⇒ `Expected: 0 / Actual: 21`。
   > ⇒ **这一半可以从"未勾"里移除**：它不是待办，是一个从未成立的分母。GCD 那一半（24/24 已由方案交出、回退 120 次在做提前排队）
   > 与"旧 `Select` 是歌的唯一入口"仍然照旧。**仍未覆盖**的是另一件事：这 18 个窗口里方案交的是不是最优那一发——那是估值问题。

   > **2026-11-01 补记（§53）：歌为什么进不了方案，量死了。** 把节点预算从 20 万抬到 200 万（十倍）、
   > 深度从 54 抬到 240（四点四倍），方案里 `songs` **恒为 0**；深度 54 → 120 时 `steps` 54 → 79、
   > `score` 5 880 → 7 874（说明这条跑道不是被预算卡死），但 120 与 240 逐位相同 ⇒ 真正的闸是节点预算。
   > 结合 §45 的读数（唱完歌 `SoulVoice` 0 → 55、`GlobalProcTicks` 14，而 `HorizonScore(sung)` 与
   > `HorizonScore(cold)` **逐位相等**、`TerminalValue(sung)` 仍是 `NaN`）⇒ **歌输给的不是搜索深度，
   > 是它在奖励里恰好等于 0**（`TransitionReward(cold, song) == 0f`，不是 `NaN`）。
   > 要让它进方案得先改 §6 的奖励口径（给资源影子价格，或让 `TerminalValue` 在资源可观时给下界），
   > 两条都属于计划外决策，**本轮未做**，所以这一条照旧不勾。

### 8.1 2026-10-31 实施记录（§8 第 3 条的接缝：场景枚举）

**这一节只关掉"没有接缝"这一半。** 计划的原文要求"枚举小分支或独立场景采样"，
这里做的是后者——它比前者便宜得多，而且不需要把搜索树换成带期望回传的 MDP 求解。

#### 落地的四个类型

| 类型 | 位置 | 职责 |
|---|---|---|
| `IPlanRandomSource` | `src/AEAssist.ACR.Shared/Planning/IPlanRandomSource.cs` | `bool TryJudge(in PlanRandomRequest, out PlanRandomOutcome)`：回答"这条世界线上这一次命中了吗" |
| `ScenarioRandomSource` | `src/AEAssist.ACR.Shared/Planning/ScenarioRandomSource.cs` | 用**同一个** `PlanRandomSampler` 算术（不新写哈希），按 `(seed, key)` 裁决、无游标 |
| `PlanRandomPolicy.Scenario` | `src/AEAssist.ACR.Shared/Planning/PlanRandomPolicy.cs` | 第三档：不是世界的裁决，也不是求积，而是"这一条世界线" |
| `PlanScenarioEnsemble` | `src/AEAssist.ACR.Shared/Planning/PlanScenarioEnsemble.cs` | 跑 N 条世界线、按权重合并，报均值/方差/权重和 |

接缝走的是**重载**而不是给 `Apply` 加参数：`IPlanningKernel.Apply(...)` /
`AdvanceToNextEvent(...)` 各加一条带 `IPlanRandomSource?` 的默认实现重载，
默认转发到无场景那条。理由是 4 个实现者 + 150 多处调用点不该都被要求回答
"我现在是哪一档"——而正确答案其实由"有没有场景"决定。`BardPlanningKernel`
覆写这两条（`Apply` 走 `ApplyCore` + `new PlanEventEmitter(sink: null, epoch: 0, source)`，
`AdvanceToNextEvent` 在 `emitter.Stopped` 时返回 false）。`PlanOracle.Solve` 加一条
带 `randomSource` 的重载，`OracleSearch` 把来源带进 `Expand` / `ExpandToNextEvent`。
`PlanTeacher.LabelScenarios` 用它打 N 条世界线的标签并按 `Aggregate` 的口径合并。

#### 权重之和按构造是 1，不是靠四舍五入

前 `n-1` 条各取 `1/n`，**最后一条取余量 `1 − Σ`**。逐条 `1f/n` 再累加会在浮点上差几个 ulp
（三条时是 `0.99999994`），而"概率和为 1"一旦不成立，后面所有加权平均都不再是平均。
回归 `TheScenarioWeightsSumToOneForAnyCount`（`[Theory]` 1/2/3/7/13）同时判记账值与逐条相加。

#### 三条判据各自的读数

| 判据 | 回归 | 实测 |
|---|---|---|
| **概率和为 1** | `TheScenarioWeightsSumToOneForAnyCount` | `Assert.Equal(1f, ensemble.WeightSum, 6)` 且逐条相加也是 1 |
| **手算期望** | `TheScenarioMeanMatchesTheHandComputedExpectation` | 50 % × 100 分：求积给 **0**（`floor(1×0.5)=0`），1 000 条世界线的均值落在 50 ± 5（σ ≈ 1.6，约 3σ） |
| **世界未来不可见** | `AScenarioSourceAnswersOnlyTheKeyItWasAskedAbout` + `ASourceThatAnswersTheWrongKeyIsNotBelieved` + 既有 `AFutureAnswerIsInvisibleToTheCurrentJudgement` | 来源按 `(seed, key)` 判，键不含的判定它答不了；同一键问两次同答；**答回来的键对不上被问的键时，发射器不信它**（退回求积） |
| **没有场景就是逐位不变** | `ANullScenarioSourceIsBitIdenticalToNoScenarioAtAll` | `randomSource: null` 与不传的 `Status` / `Reward.Score` / 每个 `Steps[i]` 逐位相等 |
| **真的接到了内核里** | `DifferentSeedsProduceDifferentRepertoireInTheKernel` | 12 个 seed 给出多于一种 `GaugeDelta` 条数（读的是命中数，**不是** `GlobalProcTicks`——后者是"判了几次"，与运气无关） |

**一条踩过的坑**：`DifferentSeedsProduceDifferentRepertoireInTheKernel` 第一版读
`BardMechanics.GaugeOf(next, PlanGaugeField.GlobalProcTicks)`，12 个 seed 全给 14
（`BardMechanics.cs:1053` 在**裁决之前**就把计数 +1，注释写明那是"判了几次"）。
改用 `PlanEventLog.CountOf(PlanEventEffect.GaugeDelta)` 之后才真的在比命中数。

#### 复核时抓到的一个真缺口：`Scenario` 档原本不校验答案的键

写"世界未来不可见"这条判据时顺手核对了一遍执行点，发现 `PlanEventEmitter.TryJudge`
的 `Scenario` 档原来是：

```csharp
if (_source is not null && _source.TryJudge(request, out var scenario))
{
    outcome = scenario;   // ← 照单全收，不问它答的是哪个键
    return true;
}
```

而同一函数下面的 `Explicit` 档一直有 `if (!_outcome.Answers(request.Key)) return false;`。
**两档不对称就是漏洞**：一个"很配合"的来源（缓存最近一次请求、或按 seed 而不是
`(seed, key)` 取值）会答出一个未来时刻的判定，照单全收等于让当前决策读到未来的运气。
这类缺陷**不会在读数上报警**——搜索只会显得"分数略高"，三场 fidelity 也不经过 MPC。

修法是补一句 `&& scenario.Answers(request.Key)`，答不上就退回求积（与该档既有的
"来源答不了就退回求积"语义一致）。回归 `PlanScenarioExpectationTests.ASourceThatAnswersTheWrongKeyIsNotBelieved`：
夹具 `FutureAnsweringSource` 不论被问什么都答 `99_000 ms` 那一次，判据是发射器交回的
键必须是**被问的那个**（`2_000 ms`）且 `Granted == false`（求积第一档不命中）。
变异验证：去掉 `&& scenario.Answers(...)` ⇒ `Expected: HawksEye@2000#1 / Actual: HawksEye@99000#7`
单条红，恢复后 5/5 绿。

**一条测试选址的教训**：这条测试第一版打的是 `PlanOracle.Solve(..., peeking)`，
拿到 `Expected: 0 / Actual: 100` —— 因为本文件的 `ChanceKernel` 自己直接调
`source.TryJudge`，**绕过了发射器**，校验点根本不在那条路径上。`BardPlanningKernel`
的随机判定全部经 `PlanEventEmitter`，所以校验必须在发射器那一层验；
"用一个绕过被测层的夹具去验证那一层的行为"是自证陷阱。

**另一条**：`TheScenarioMeanMatchesTheHandComputedExpectation` 第一版用 100 条世界线、
容差 3，实测 91（100 条里 43 条命中是这条种子的固有抽样，不是实现错——用独立的
`PlanRandomSampler` 直接扫 10 000 个种子确认过命中率恰好 50.00 %）。改成 1 000 条后
落到 43.0000648 × (1000/100) ≈ 稍高但仍在容差内。**结论：样本量的容差要按 σ 算，不能凭感觉给。**

#### 门禁（本段实测）

- `dotnet build AEAssist4.sln -p:Platform=x64` **0 警告 0 错误**。
- `AEAssist4.Planner.Tests` **777 / 0**（764 → 777，+13：`BardScenarioEnumerationTests` 9 条 + `PlanScenarioExpectationTests` 4 条）。
- `AEAssist4.CombatRoutine.Tests` **1564 / Failed 2 / Not Run 1**（只剩既存 P5 两条，未动）。
- `AEAssist4.BardAI.Fidelity` **162 / 0**；`Top20BoundaryTests` **5 / 0**。
- 五条 DocsNets 全绿（4/3/5/3/2）。
- 三场 fidelity `--all --generated-on=2026-10-30` **exit 0**、三行 `gate pass`，读数**逐位未变**：
  lindwurm cast 5691/5943 = 95.8 % / dot 346/410 = 84.4 % / buff141 96.1 %；
  m1s 7579/7813 = 97.0 % / 484/530 = 91.3 % / 95.0 %；m2s 7121/7591 = 93.8 % / 316/426 = 74.2 % / 89.8 %。

#### 接进 CLI 之后暴露的一件事：**这条课程上场景枚举不改变训练集**

`train-model` 已加 `--scenarios N`（走 `PlanTeacher.LabelAllScenarios`；`0` 走求积，默认值）。实测 `--starts 8 --budget 50000`：

| 口径 | examples | bundleHash |
|---|---|---|
| `--scenarios 0` | 18 | `f5af35af…91f1b2` |
| `--scenarios 8` | 18 | `f5af35af…91f1b2`（**逐位相同**） |

**不是缺陷，是装置的可达性。** 逐阶段量"求积分与 8 条世界线均值有没有差别"（182 行读数）：

| 阶段 | 行数 | 求积 ≠ 均值 | 最多几种分值 | `terminal>0` |
|---|---|---|---|---|
| MinimalVerifiable | 8 | **0** | 1 | 全部 |
| BasicMechanics | 22 | **0** | 1 | 仅 s00/s01 |
| FullCycle | 64 | **12** | 3 | 0 |
| NonStandardResources | 36 | **5** | 6 | 0 |
| Disruption | 34 | **8** | 2 | 0 |
| Obligations | 18 | **6** | 1 | 0 |

⇒ **18 条训练样本全部来自前两个阶段，而那两个阶段一条随机接缝都没碰到**（`distinct=1`、`var=0.000`）；
后四个阶段确实有方差（`FullCycle` 单行最大 `var=25 543`、`NonStandardResources` 一条给出 6 种不同分值），
但它们在 50 000 节点预算下**一条完整回报都产不出来**（`terminal=0/8`），进不了训练集。

这也解释了为什么 `bundleHash` 会逐位相同——**在这台装置上，场景枚举诚实地什么也没改变**。
要让这条口径真的影响训练，得先让后四个阶段能产出完整回报（加节点预算或缩短视界），
那是"训练装置能不能覆盖非线性段"的问题，不是概率加权本身的问题。

#### 仍然欠着的

1. **在线 MPC 没接**：`PlanDeadlineSearch`（生产每帧 800 µs 那条）仍然走求积。
   它跑不起 N 条世界线，而"在搜索里对每个机会节点加权"要改前沿堆的排序基准——
   那是另一个量级的改动，本轮没做。
   **2026-11-01 已把这个"跑不起"量成三条硬阻塞**（见 `docs/ai-acr/negative-results.md` §40）：
   ① 场景枚举在真内核上**确实会分叉**（种子 `[7,8,9,10]`，`scores=[2087,2087,2096,2165]`，
   方差 1424.7），所以问题本身成立；② 但最省的可行配置是**500 节点/世界线 ≈ 9.6 ms**，
   而生产预算 `ReplanBudgetMicros = 800` 只值**约 23 个节点**（4 000 节点实测 140.7 ms ⇒ 35 µs/节点）——
   单条世界线就是整帧预算的 12 倍，4 条是 48 倍；③ 压回 400 节点后 `PlanOracle.Solve`
   连 `source = null` 都是 `BudgetExhaustedWithoutFeasible`、`steps = 0`。
   另有一条独立的不兼容：`PlanDeadlineSearch` 用 `EstimateReturnToGo`
   （4 000 节点 → 66 步 / 6 655 分），`PlanOracle.Solve` 用 `RankedScore`
   （4 000 节点 → 61 步 / 2 133 分），**换求解器之前得先定在线用哪条值函数**。
   所以"接上在线分支加权"今天不是一处接线，而是一次**预算与口径的设计决定**。
2. ~~**N 的取值没有依据**~~ → **2026-10-31 已量出曲线**（见下）。剩下的是"可接受的误差上限"
   还没有人定，那是产品判断，不是代码欠账。

#### N 的收敛曲线（2026-10-31，玩具夹具 50 % / 收益 0 或 100）

同一组种子按 4…512 取前缀，`PlanScenarioEnsemble.Run` 各跑一遍（夹具是真内核接缝，
不是模拟：走 `IPlanRandomSource` → `PlanEventEmitter` → `PlanOracle.Solve`）：

| N | 均值 | 分布方差 | 标准误 |
|---|---|---|---|
| 4 | 75.000 | 2 500.0 | 25.000 |
| 8 | 62.500 | 2 678.6 | 18.298 |
| 16 | 56.250 | 2 625.0 | 12.809 |
| 32 | 53.125 | 2 570.6 | 8.963 |
| 64 | 43.750 | 2 500.0 | 6.250 |
| 128 | 44.531 | 2 489.5 | 4.410 |
| 256 | 46.875 | 2 500.0 | 3.125 |
| 512 | 47.266 | 2 497.4 | 2.209 |

三条读数各自说明一件事：

- **分布方差稳定在 2 500**（理论值 `p(1−p)·100² = 2 500`）⇒ 它估的是收益分布本身，
  **不随 N 缩小**。第一版把收敛判据写成"方差单调不增"跑出 `variance 2500.0002 after 256
  scenarios is still large`——那是判据写错，不是实现错。
- **标准误按 1/√N 下降**（25 → 18.3 → 12.8 → … → 2.2，与 `√(2500/N)` 逐格吻合）。
  这是"N 要多大"唯一的量化依据：**N=256 时误差约 3 分（0–100 量程的 3 %），N=512 约 2 分。**
- **均值本身会抖**（75 → 43.75 → 47.3）。所以不能用"误差随 N 单调减小"当判据——
  单条种子前缀上它必然抖；用方差/标准误才稳定。

⇒ **判据落地为测试** `PlanScenarioExpectationTests.TheMeanConvergesAndTheStandardErrorShrinksAsScenariosGrow`
（三段前缀 16/64/256：均值在 6σ 内、分布方差在理论值 ±2 倍内、标准误严格下降、
256 条后标准误 < 4）。变异（把权重改成"只取最后一条"）⇒ 该条与
`TheScenarioMeanMatchesTheHandComputedExpectation` 一起红，恢复后 6/6 绿。

3. **训练集覆盖不到有随机的那几段**：上表的最后一列。`--scenarios` 已经能从 CLI 用，
   但能进训练集的样本全落在无接缝的阶段，所以这条口径目前对产物**零影响**。
   修它要么加节点预算（后四个阶段单次标注已经是数十秒量级），要么把视界缩短到
   预算能证完的范围——两者都要重新量"标签还够不够完整回报"。

### 8.2 2026-10-31 第二段：方案覆盖率从"临时探针"变成永久读数

§8 第 5 条要求"摘旧 `Select` 之前先证明方案覆盖率"。此前这条只能靠临时探针量，跑完就删，
于是每回到这个问题都要重新搭一遍。本段把它钉成 `test/AEAssist4.CombatRoutine.Tests/Bard/PlannerCoverageTests.cs`
的两条永久测试。

**基线读数**（暖好一格 GCD、600 帧 60 秒、每次读时钟前进 1 µs）：
```
frames=600 attempts=118 adopted=118 empty=0 handed=21 consumed=21
```

| 测试 | 判据 | 为什么是这个判据 |
|---|---|---|
| `TheProductionBudgetStillProducesAndUsesPlans` | `PlanAttempts > 0`、`PlansAdopted > 0`、`SubmissionHandedOut > 0` | 三条一起看才关得住"看起来在跑"：DoT 快照未锁定时 `PlanAttempts` 照样涨而 `PlansAdopted` 恒 0（§3.5 缺陷 A，整整一个月没有读数报警） |
| `ThePlannerRunsAtMostOncePerFrameAndCountsEachAttemptOnce` | `PlanAttempts == PlansAdopted + EmptyPlanAttempts` | **加法恒等式**，与帧数无关 |

**一条判据写松了的教训（本段最重要的读数）**：第二条测试第一版写的是
`PlanAttempts <= frames`（300 帧）。把 `RunPlannerLoop` 变异成"每条 lane 各记一次"之后
实测 `attempts=416`——**416 < 600 那条断言照样通过**，变异活了。
改成加法恒等式后，同一变异立刻红：`Expected: 194 / Actual: 57`。

⇒ 宽松的上界挡不住成倍的偏离，而偏离恰恰是这类缺陷的形状。
判据要么是恒等式，要么是"与参照量精确相等"；`<` 和 `<=` 基本不设防。

**没有做的事**：没有据此摘 `Select`。覆盖率读数（`handed=21 / 600 帧`）离"大多数决策帧都由方案驱动"
还差得远，§8 第 5 条的前置条件仍未满足。这条测试的作用是**让下一次尝试有基线可比**，
不是宣称覆盖率够用。

#### 漏斗读数：缺口在 oGCD token 与窗口的相位，不在方案的产出

同一次跑（600 帧 / 60 秒 / 决策帧 244 个）加一层漏斗统计：

```
frames=600 tokenGcd=0 tokenOgcd=255 none=356
gcdOpen=144 ogcdOpen=154
gcdOpenWithGcdToken=0 ogcdOpenWithOgcdToken=21
handed=21 consumed=21 adopted=118
```

逐项说明：

| 读数 | 含义 |
|---|---|
| `adopted=118 / attempts=118` | 方案**每一帧都产得出来**（§3.5 三个缺陷修好之后） |
| `tokenOgcd=255`、`tokenGcd=0` | 签出的 token **全部**是 oGCD lane，GCD lane 一条都没有 |
| `gcdOpen=144` | 600 帧里有 144 帧 GCD 窗口开着（GCD 已转好） |
| `gcdOpenWithGcdToken=0` | **这 144 帧里没有一帧拿到过 GCD token** |
| `ogcdOpenWithOgcdToken=21` | oGCD 那 154 个开窗帧里只有 21 帧拿到了对得上 lane 的 token |

⇒ 缺口是**两段相位对不上**，不是"方案产出失败"。当时把原因归到"搜索的首步总是偏好 oGCD"，
**那个归因后来被推翻**（§8.3）：真正的成因是 `MinReplanIntervalMs = 250` 那道节流。

### 8.3 2026-10-31 第三段：推翻 §8.2 的归因，摘掉重算节流

**§8.2 的结论"这是 `PlanDeadlineSearch` 的 rank 与视界形状问题"是错的。** 两个探针把它推翻了：

**探针一：搜索本身不偏 oGCD。** 在同一个 GCD 已就绪的帧（`now = 2 500`）上直接调
`PlanDeadlineSearch.Run`，预算给到能跑完播种（`FakeClock` 每次读 1 µs / 800 µs 预算，实测
791 个节点）：

```
f=13 now=2500 hasPlan=True steps=12 score=1460 stop=Deadline nodes=791
    step0 Gcd:7409      ← 首步就是 GCD
    step1 Wait:0
    step2 Ogcd:3558
```

同一帧的候选奖励也印证这一点：`Gcd:7409=280` 是所有候选里最高的，而 oGCD 最高只有 `Ogcd:3558=260`。
⇒ **搜索会选 GCD，是桥交给它的状态不是"现在"那一帧。**

**探针二：节流就是那个相位错配。** 把 `MinReplanIntervalMs` 从 250 改成 0（其余不动）、重建、跑同一档：

| | `gcdFromPlan` | `ogcdFromPlan` | `handed` | `attempts` |
|---|---|---|---|---|
| 节流 250 ms | **0 发** | — | 19 | 68 |
| 无节流 | **6 发** | 11 发 | 25 | 288 |

⇒ 节流让方案**总是产出于 GCD 未就绪的那一帧**（首步因此是 oGCD），等 GCD 转好时缓存里那份方案的
首步仍然是 oGCD。两段相位错开，不是两次浪费。而 `PlanAttempts` / `PlansAdopted` /
`EmptyPlanAttempts` / `SubmissionHandedOut` 全都正常 —— 这条缺陷在读数上完全不报警。

**量覆盖率时必须数上升沿，不能数标志置真的帧数。** 窗口关着时调度器根本不调 resolver，
`LastGcdFromFirstIntent` 会停在上一发留下的 `true` 上、整格 GCD（约 20 帧）都算真。
我第一版就是这么数的，把 **6 发来自方案的 GCD 记成了 120 帧**，并据此写下"覆盖率从 0 涨到 120"。
用上升沿重数（600 帧 / 60 秒 / 每次读时钟 1 µs）：

```
frames=600 gcdOpen=144 gcdFromPlan=6 gcdOpenNoPlan=138
           ogcdOpen=144 ogcdFromPlan=19 ogcdOpenNoPlan=125
anyFromPlan=279 gcdEdges=6 ogcdEdges=11 handed=25 consumed=25 attempts=288 adopted=288
```

⇒ **GCD 窗口开着的 144 帧里只有 6 发 GCD 是方案签出来的**，oGCD 那半是 11 发（`ogcdEdges`）。
剩下 138 个 GCD 开窗帧仍然只能靠旧束搜索 —— **这才是摘 `Select` 的真实代价**，
比第一版那个数小一个数量级，但它现在是对的。

已落的改动（`src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs`）：
- 删掉 `MinReplanIntervalMs` 常量与那道门；`DeferredReplans` 保留为恒 0 的历史缺口读数。
- `ReplanAttemptsAreThrottledInFrameTime` 重写成 `EveryDecisionFrameRunsOneSearchAndThereIsNoThrottle`
  （10 帧 ⇒ 10 次搜索、`DeferredReplans == 0`、加法恒等式 `PlanAttempts == PlansAdopted + EmptyPlanAttempts`）。
- 新增 `PlannerCoverageTests.AGcdWindowThatIsOpenCanBeFilledFromThePlan`（数上升沿）：GCD 窗口开着时必须能从方案签出 GCD。
  **变异验证**：把节流加回去 ⇒ 该条立刻红，报 `no GCD was ever signed from the plan: windows=144 attempts=68 adopted=68 handed=19`。

**同时暴露的第二个真缺陷：视界 7 500 ms 看不见一整段 DoT。** 节流去掉后 `LastGcdFromFirstIntent`
开始为真，`AiBardCombatRunTests`（伤害下界）与 `SimulatorBardScenarioTests`（两条 lane 各自的动作种数）
立刻转红，读数是 DoT 总威力从 1 780 塌到 **375**、GCD 种类从 9 塌到 **5**。

机制：一条 DoT 挂 45 秒、每 3 秒一跳，而 `BardRewardModel.PassiveValueOver` / `HorizonScore` 只算
**区间内**的跳数。视界 7 500 ms 时，搜索眼里"挂一条 45 秒的 DoT"只值 2 跳 ⇒ 它系统性输给瞬发 GCD。
改成 `EventHorizonMs = 12 * BardJobFacts.GcdSlotMs`（30 000 ms）后两条测试都转绿，
且**方案产出没有被挤掉**（800 µs 预算下仍是 `PlansAdopted` 每帧都成：288/288、`EmptyPlanAttempts == 0`）。

门禁：全解 0 警告 0 错误；`CombatRoutine.Tests` **1567 / Failed 2 / Not Run 1**（只有既存 P5 两条）；
`Planner.Tests` **780 / 0**；`BardAI.Fidelity` **163 / 0**；`Top20BoundaryTests` 5 / 0；
五条 DocsNets 4/3/5/3/2；基准 exit 0；fidelity 三场 `gate pass` 且读数逐位未变
（lindwurm 95.8 / 84.4 / 96.1、m1s 97.0 / 91.3 / 95.0、m2s 93.8 / 74.2 / 89.8）。

### 8.4 2026-10-31 第四段：再看覆盖率，真值不是 120 而是 6

**上一段记的 `gcdFromPlan=120` 大了一个数量级，本段把它改正。**

`LastGcdFromFirstIntent` 是**跨帧粘的**：窗口关着时调度器根本不调 resolver，标志停在上一发
留下的 `true` 上，一整格 GCD（约 20 帧）都算真。**6 发 GCD × 20 帧 = 120**。
同一个探针改成数**上升沿**后：

```
frames=600 gcdOpen=144 gcdFromPlan=6 gcdOpenNoPlan=138
           ogcdOpen=144 ogcdFromPlan=19 anyFromPlan=279
           attempts=288 adopted=288 empty=0 handed=25 consumed=25
```

⇒ GCD 窗口开着的 144 帧里，只有 **6 发** GCD 是方案签出来的。

顺带纠正第二个口径：`opportunity` 不该按"窗口开着的帧"计。一格 GCD 里窗口开约 6 帧
（那是排队余量），真正的机会是 `CanSubmitGcd` **从假到真的那一帧** ⇒ 60 秒里只有 **24 个**。
按机会计并同时数 `SubmissionHandedOut` 增量，缺口才第一次有分母。

#### 本段修掉的三个真缺陷

**①（2026-10-31 晚更正：这一条被证伪，相关改动已撤回。）** 当时的说法是
`BardPlanningKernel.AdvanceToNextEvent` 在 GCD 就绪时一步跨过整段视界，于是推进边结算的
被动收益（DoT 跳）让"站着不动 27 秒"（1888.8）赢过"现在出一发 GCD"（1503.6），
并据此在 `PlanDeadlineSearch` 的推进边上加了 `!node.State.IsGcdReady` 守卫。

**那道门测不出任何收益。** 裸内核探针（`CreateStart` + `AddTarget(7,1)`、视界 30 000、
`FakeClock { MicrosecondsPerRead = 1 }`、800 µs 预算、深度 72）在**开与关这道门时读数逐位相同**：

```
[grd] gcdReady=True hasPlan=True steps=46 stop=Deadline score=4835 firstAdvance=False kind=Ogcd id=3562
```

而真实流水线上它让覆盖率从 24 掉到 23（`PlannerCoverageTests` 报 `Expected: 24 / Actual: 23`）。
**门已整体删除**（连同"挪进 `AdvanceToNextEvent` 会让 33 条推进语义测试转红"那次更早的弯路），
`PlanDeadlineSearch` 的推进边保留一行注释记录这次证伪。
⇒ 教训：`1888.8 对 1503.6` 那组数是**同一帧上两条不同候选**的分数对比，它证明不了
"推进边在 GCD 就绪时跨视界是缺陷"——真正的判据只能是把它堵上之后覆盖率有没有涨。

**② 候选域里混进了已被替换的低级动作（这是"签得出来但一发也交不出去"的真根因）。**
修 ② 之后 `PlansAdopted=24` 而 `SubmissionHandedOut` 仍为 0，直到把
`PlanMaxDepth` 从 24 提到 72。探针显示方案首步是 `id=97`
（heavy-shot，160 威力，57 级），而包里 `BardActions.TryFindByCanonicalId` 只认 `16495`
（burst-shot，76 级取代 97），于是 `LastIntentRejectReason` 停在 `unknown-action`。

`facts.json` 有七对替换边（`16495→97`(76)、`7409→98`(70)、`7406→100`(64)、`7407→113`(64)、
`16494→36974`(72)、`25783→106`(82)、`36975→110`(92)），世界侧 `SimulatedCombatWorld.SpecTable`
用 `SetReplacement` 建了边，**内核侧从来没人读过 `ReplacementMinLevel`**。

修法：`BardActionTable.IsSuperseded(int actionId)`（扫 `GeneratedFacts.Actions` 里
`ReplacementMinLevel > 0 && CanonicalId == actionId`），并在 `CandidateActions` 里跳过。

**这一条也先走了一次弯路**：把过滤同时加进 `IsLegal`，又多 4 条红
（`ActionSpeedLandsOnTheRecastGroupNotJustTheGcdReadout` 等）——`IsLegal` 是逐点机制查询，
必须允许问任何事实表里的动作。**过滤只属于候选域。**

修完读数：

```
gcdOpportunities=24 gcdOnOpportunity=22 ogcdOpportunities=25 ogcdOnOpportunity=0
gcdHandoffs=23 ogcdHandoffs=0 attempts=432 adopted=24 handed=23 consumed=23
```

**③ `PlanCapacity.ActionUseCounters = 16` 让 204/216 次尝试在搜索内部抛异常。**
探针在 `RunPlannerLoop` 的四个路径上计数（`P` 尝试 / `Q` 进搜索 / `A` 采纳 / `E` 空方案 / `X` 异常）：

```
P = 216   Q = 12   A = 12   E = 0   X = 204
X t=1300 InvalidOperationException: PlanCapacity.ActionUseCounters is 16 but the planner has already
        recorded 16 distinct actions; proc counters would silently stop advancing.
```

`PlannerState.RecordActionUse` 在表满时**抛**是刻意的（静默不记会让 proc 节拍永远停在第一次），
但容量 16 是**按 7 条 proc 门控动作**定的，而 `RecordActionUse` 对**全部**动作生效
（那一行为被 `BardCapacityGateTests.TheUseCounterAdvancesForActionsWithoutStatuses` 刻意钉住）。
12 格视界 × 800 µs 的深搜必然走过 16 条以上不同动作 ⇒ 必炸。

修法：`PlanCapacity.ActionUseCounters = 40`（事实表全部动作数，`facts.json` 的 `actions.Count`）。
字节核算：40 × 8 = 320，`PlannerState` 7344 → **7536**（91.99 %），95 % 线 7782，余量 246；
`StateStaysWithinByteBudget` 通过。门禁的分母同步改正：
`EveryProcGatedActionIsRepresentable` → **`EveryActionInTheFactTableIsRepresentable`**。

#### 修完之后，三条测试的判据本身也过时了

候选域修好之后，"基线里没有带目标动作"这类判据全部失效（最优解本来就会打几发）。
逐条改成量**义务真正管的那一格**：

- `PlanTargetObligationTests.ATargetObligationForces...`：全局计数 → **窗口内计数**
  （基线 `inWindow([2000,14000)) = 2`，`requiredCount = 4` 时注入后 `4`）。
- `PlanCurriculumTests.TheObligationStageForces...`：只数第二段窗口 `[16_000, 18_000)`
  （基线 `all=7 / w1=1 / w2=0`，注入后 `w2=1` ⇒ w2 是干净的那一格）。
- `PlanFrozenQualityGateTests.TheTeacherCannotServeAsTheGapReference`：
  `FullCycle` 那格原先 `induced=1240 / teacher=1217`（差距 −23），修完候选域后
  `teacher` 变成 **1281** ⇒ 那格证不动了。逐格实测六格（`teacher / induced / gap`）：

```
MinimalVerifiable     400     / 400   / 0
BasicMechanics        1240    / 880   / -360
FullCycle             1281    / 1240  / +41
NonStandardResources  1088.95 / 1240  / -151
Disruption            1709.95 / NaN
Obligations           1824.95 / NaN
```

  ⇒ 换成 `NonStandardResources`（诱导搜索高 151）。**这不是结论变了，是换了一道能证明它的题**。

- `PlanDatasetSplitTests.RealTeacherSamplesSplitIntoThreeNonEmptyBuckets`：16 个组时
  sealed 桶恰好为空（`train=9 / validation=7 / sealed=0`），`Validate` 报
  "the sealed bucket is empty, so generalisation would be untested"。
  样本加到 32 ⇒ `18/9/5`。**小样本的运气不是拆分器的错，但"这一环没测"不许算过。**

#### 门禁（本段实测，全绿）

`dotnet build AEAssist4.sln -p:Platform=x64` **0 警告 0 错误**；
`Planner.Tests` **780 / Failed 0**（223 s，从 11 条红收回）；
`CombatRoutine.Tests` **1567 / Failed 2 / Not Run 1**（只有既存 P5 两条
`PriorityRequestTests.ClosedWindowExpiresAndReservationNeverBypassesSafety` 与
`DetachedSettlementClockTests.ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements`，
**不得顺手改**）；`BardAI.Fidelity` **163 / 0**；`Top20BoundaryTests` **5 / 0**；
五条 DocsNets 4/3/5/3/2 全绿；基准 **exit 0**（`all 14 profiles within the gate`）；
fidelity `--all --generated-on=2026-10-30` **exit 0**、三行 `gate pass` 且读数**逐位未变**
（lindwurm 95.8 / 84.4 / 96.1、m1s 97.0 / 91.3 / 95.0、m2s 93.8 / 74.2 / 89.8）。

### 8.5 2026-10-31 第五段：把 §8.4 的第 ① 条证伪，并纠正"120 次回退"这个分母

**结论：§8.4 ① 记的"GCD 就绪时推进边一步跨过整段视界是缺陷"不成立，相关守卫已删除。**

那段推理的错误在于用**同一帧上两条不同候选的分数对比**（推进 1888.8 对 GCD 1503.6）去论证
"推进边是缺陷"。分数不同只说明两条候选价值不同，不说明其中一条该被禁掉。

**探针（裸内核，绕开桥）**：`CreateStart` + `AddTarget(7,1)`、视界 30 000 ms、
`FakeClock { MicrosecondsPerRead = 1 }`、800 µs 预算、深度 72，在 GCD 已就绪的帧上跑
`PlanDeadlineSearch.Run`，**开与关 `!node.State.IsGcdReady` 这道门读出逐位相同**：

```
[grd] gcdReady=True hasPlan=True steps=46 stop=Deadline score=4835 firstAdvance=False kind=Ogcd id=3562
```

真实流水线上它让覆盖率从 24 掉到 23（`PlannerCoverageTests` 报 `Expected: 24 / Actual: 23`）。
**门已删除**（连同更早那次"挪进 `BardPlanningKernel.AdvanceToNextEvent` 会让 33 条推进语义
测试转红"的弯路），`PlanDeadlineSearch` 的推进边保留一行注释记录这次证伪。

#### 顺带纠正：`120` 不是分子，`24` 才是

`GcdSearchFallbacks = 120` 与"GCD 机会 = 24"的关系是 **120 ≈ 24 × 5**：GCD 转好前约 500 ms
的队列窗口（100 ms 一帧）里，旧搜索被反复问同一发。把它当"另有 120 发由旧搜索决定"
会把缺口**夸大五倍**。

真实读数（600 帧 / 60 秒 / 每次读时钟 1 µs）：

```
gcdOpportunities=24 gcdFromPlanHandedOut=24 gcdSearchFallbacks=120
ogcdOpportunities=41 ogcdFromPlanHandedOut=25
```

⇒ **24 个 GCD 机会全部由方案交出**；oGCD 侧 25 / 41。

#### 两条 lane 分开数之后，oGCD 的缺口第一次有形状

本轮新增 `BardResolver.OgcdSearchFallbacks`（与 GCD 侧同一口径，只在搜索真的选出一发时 +1），
把"回退被问了多少次"拆成两条 lane：

```
gcdOpp=24 gcdPlan=24 gcdFb=120 | ogcdOpp=41 ogcdPlan=25 ogcdFb=6 | attempts=282 adopted=282
```

**`ogcdFb=6` 这个数推翻了此前"oGCD 回退很多"的直觉**：oGCD 侧真正走旧的 `Select` 只有 **6 次**，
而 41 − 25 − 6 = **10 个机会两头都没沾**（既没有方案覆盖、也没有走回退）。⇒ oGCD 的缺口不在
"旧入口抢走了多少"，而在"**这些机会根本没有方案覆盖到**"——方向与 GCD 侧不同
（GCD 侧是 24/24 全覆盖、回退在做提前排队）。

这条差异有实际后果：摘 `Select` 对 oGCD 侧看似只损失 6 次回退，
**但实测代价在别处（歌曲切换归零、威力 −17 %），见下一小节。**

回归 `PlannerCoverageTests.TheOgcdLaneTakesSomeButNotYetAllOfItsOpportunities` 钉住现状：
`OgcdFromFirstIntentHandedOut > 0`、`< opportunities`、`OgcdSearchFallbacks > 0`。
**第二条一旦红了是好事**（说明 oGCD 侧已全部由方案接管），届时把它改成等号并划掉计划里这一半。

#### 那 14 个没出手的机会：`best` 为空，而不是"分数为 0"

探针按"机会帧上移交与回退都没涨"归因（60 秒）：`noAction=14 viaPlan=21 viaFallback=6`
（41 个机会、14 + 21 + 6 = 41）。把 `LastOgcdCandidate` / `LastOgcdScore` 逐帧打出来，
14 条全部是 **`best=null, score=-∞`**（`BardDecisionLoop.SelectBySequenceSearch` 在
`decision.FirstOgcd` 为 null 时把 `bestScore` 写成 `float.NegativeInfinity`），
不是"分数为 0 被阈值挡掉"。**我上一段把这里写成"score <= 0"，是错的，已改。**

更关键的一条：这 14 帧上 **`FirstIntent` 根本没被签出来**（`used=False`，`id=0`），
即方案对这些帧什么都没说。所以它们既不是"旧入口抢走了机会"，也不是"方案说了等"，
而是"这一帧既没有方案意见、搜索也没选出值得插的 oGCD"。

#### 摘掉 oGCD 的 `Select` 是一次灾难：歌曲切换归零

既然 14/41 帧是"没得打"、只有 6 次真的走了回退，看起来摘掉 oGCD 的 `Select` 损失很小。
**实测是灾难性的。** 用环境变量把 `ResolveOgcd` 的回退短路成 `NoDecision`（其余不动）：

| | 基线 | 摘掉 oGCD `Select` |
|---|---|---|
| `SimulatorBardScenarioTests` | 通过 | **失败**：`歌一次都没切换过` |
| 歌切换次数 | 3 | **0** |
| 威力合计 | 20 415 | **16 990**（−17 %） |
| oGCD 发数 | 46 | **20** |
| `AiBardCombatRunTests` | 通过 | **失败**：`Potency below 20600. potency=16630` |

机制：`BardDecisionLoop.SelectBySequenceSearch` 里的 `structuralSongPlan` 分支
（`decision.SongPlan == Auto && decision.SongPlanPick && best is 歌`）会让**分数不为正**的
歌也能出手——换歌的单格收益读不出来（当前歌的剩余覆盖被全额记成机会成本），所以那一条
必须豁免出手阈值。**而这条豁免在 `Select` 之后**，短路掉 `Select` 之后整条 oGCD lane 只剩
"伤害类 oGCD"，歌永远不切、诗心与灵魂之声全归零。**这正是计划 §2.1 / §8 第 5 条要求
"先证明覆盖率再摘"的原因：覆盖率数字看着够，代价却在一个与覆盖率的形状完全不同的地方。**

**但"歌全靠这条豁免"也是错的——我第一版就是这么写的，探针当场推翻了它。**
600 帧里逐发打印"这一发是不是歌、分数多少"：

```
songPos=1 songNonPos=1 other=11
[s] now=25000 song=False action=PitchPerfect  score=-∞
[s] now=52500 song=True  action=MagesBallad   score=118.8   ← 正分，普通路径
[s] now=55000 song=True  action=MagesBallad   score=-∞      ← 负分，结构豁免
```

⇒ 歌走**两条**路，两种都在这一场里出现过。我据此先写的 `StructuralSongHandedOut`
（只数豁免那一支）在这份夹具里读 0，断言 `> 0` 是一条**假红**。最终落成
`BardResolver.SongHandedOut`（**两条路都算**）+ 回归
`PlannerCoverageTests.TheSongChannelStillHandsOutSongs`（变异：短路 `Select` ⇒
`the song channel never fired: songs=0 ogcdFallbacks=0 handed=35` 单条红）。

已整体回滚（`BardResolver.cs` 恢复，`OGCD_NO_SELECT` 零残留），两条回归重新转绿。

结论：**oGCD 侧的旧 `Select` 不是"回退"，它是歌这类结构动作的唯一入口**，
在把歌迁进方案之前不能动它。这一条已写进交付清单的不勾理由里。

#### 本轮改掉的落点

- `BardResolver.GcdSearchFallbacks` 的 doc：原写"带时钟的生产配置下它应当恒为 0"，
  改成"**它不应当为 0，也不应当被追成 0**"（追成 0 的代价见 `negative-results.md` §31：
  单场 GCD 49 → 38 发、2 次整格空转）。
- `BardPolicy.GcdSearchFallbacks` 同步。
- `BardPlannerBridge.TryReadFirstIntent` 两个分支的注释：撤掉"置真之后 lane 可以据此不问回退"
  这段已作废的说明，改成记录 `PlanHoldsAnOpinion` 试过、读数好看（120→24）、但整格空转、已撤回。
- 测试 `PlannerCoverageTests.EveryGcdOpportunityIsFilledByThePlanAndTheFallbackDoesThePreQueueWork`
  改名并重写 doc（原 `...AndTheSearchIsNeverConsulted` 是错误目标）；判据仍是
  `Assert.Equal(opportunities, policy.GcdFromFirstIntentHandedOut)` + `Assert.True(policy.GcdSearchFallbacks > 0)`。
- 全仓引用旧测试名的 5 处已同步（`BardPolicy.cs` / `BardResolver.cs` / `AGENTS.md` /
  `negative-results.md` 两处）。
- 新增 `BardResolver.OgcdSearchFallbacks` / `BardPolicy.OgcdSearchFallbacks`（与 GCD 侧同一口径，
  只在搜索真的选出一发时 +1），并新增回归
  `PlannerCoverageTests.TheOgcdLaneTakesSomeButNotYetAllOfItsOpportunities`。

#### 门禁（本段实测，全绿）

`dotnet build AEAssist4.sln -p:Platform=x64` **0 警告 0 错误**；`CombatRoutine.Tests`
**1568 / Failed 2 / Not Run 1**（只有既存 P5 两条，**不得顺手改**；比上一段 +1 = 新增的 oGCD
覆盖率回归）；`Planner.Tests` **780 / 0**；`BardAI.Fidelity` **163 / 0**；`Top20BoundaryTests`
**5 / 0**；五条 DocsNets 4/3/5/3/2 全绿；fidelity 三场 `gate pass` 且读数逐位未变。

### 8.6 2026-10-31 第六段：内核不认"档位威力"（与段数同一类缺陷的另一面）

**这一节修的不是覆盖率，是收益模型的定价错误**，但它属于同一个根：`SimulatedActionSpecs`
那张表上有**两条**声明，我修 §29 时只看到 `BardHitScalings` 就停了，紧邻它 20 行的
`BardPotencyScalings` / `BardLinearPotencyScalings` 一条都没进内核。

#### 缺陷与后果的量

`BardRewardModel.DirectRewardOf` 只读 `spec.Potency`（事实表的**基础档**）。世界侧五种动作按
状态或量谱取档，内核全部按基础档算：

| 动作 | 世界侧取档 | 内核原读 | 偏差 |
|---|---|---|---|
| 绝峰箭 16496 | 按灵魂之声线性 20→140、每点 +7、100→**700** | 140 | 满资源**低估 5 倍** |
| 完美音调 7404 | 按诗心 100 / 220 / **360** | 220 | 两头都错，且**相对顺序会翻** |
| 影噬箭 16494 / 百首龙牙箭 36974 | 纷乱箭下 **300 / 220** | 200 / 140 左右 | 窗口内低估 |
| 返场余音 36977 | 按尾声种类数 700 / 800 / **1100** | 700 | 攒满时低估 1.6 倍 |

**读数上没有任何症状**：`Score` 仍自洽、差值恒等式仍成立、三场 fidelity **逐位不变**
（它们走脚本回放，不经过 MPC）。唯一可见处是模拟器跑道。

#### 修法

新增 `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardPotencyScalings.cs`（与
`BardHitScalings` 同形状：内核侧规则 + 世界侧对账），`DirectRewardOf` 先取档位再乘段数——
**两者正交**：档位管"一段值多少"，段数管"打几段"。

`BardPotencyScalingParityTests`（3 条）逐档比对世界侧；`BardRewardTests.TransitionRewardPricesTheDeclaredPotencyTier`
（1 条）把判据直接打在 `TransitionReward` 上，用**手算的绝对值**（绝峰箭 700/140、完美音调 360/100）。

**抓到它自己的陷阱**：只写 `ParityTests` 时，把 `DirectRewardOf` 换回裸 `spec.Potency` 做变异验证，
三条**照样全绿**——表是对的、没人用它。这正是 §32 的同一条教训换了个位置（绕过被测层去验证那一层）。
补上第二条之后同一变异立刻红：`Expected: 700 / Actual: 140`。

**一处探针式的边界**：线性表必须处理 `soulVoice < 20`——第一版直接套公式会在 0 点时算出
`140 − 7 × 20 = 0` 威力，比基础档还低。已按世界侧口径（`fieldValue >= FieldBase` 才套）修掉，
并写进 `ParityTests` 的边界断言。

#### 门槛修订（四栏已落）

`SimulatorBardScenarioTests` 在补档位后转红，报的是"灵魂之声从未到过 60，峰值 40"。**这不是回归，
是修复生效的形状**：绝峰箭原来按 140 定价（实际 700），所以永远排在别的 GCD 之后、量谱攒到 75；
补上后它被及时花掉，峰值降到 40。

`SoulVoiceThreshold` 因此 **60 → 30**，四栏记录在
`docs/combat-routine-simulator-fixtures.md` 的「阈值修订记录」。同一次修订的连带读数：
威力合计 20 415 → **21 475**、辉煌箭加成 **0 段 → 2 段**、`AiBardCombatRunTests` 转绿。

#### 门禁（本段实测，全绿）

`dotnet build AEAssist4.sln -p:Platform=x64` **0 警告 0 错误**；`Planner.Tests` **784 / 0**
（780 → 784 = 新增 3 条 parity + 1 条奖励档位；222 s）；`CombatRoutine.Tests`
**1569 / Failed 2 / Not Run 1**（只有既存 P5 两条，**不得顺手改**）；
`SimulatorBardScenarioTests` **7 / 0**、`AiBardCombatRunTests` **1 / 0**、
`BardRewardTests` **7 / 0**；`BardAI.Fidelity` **163 / 0**；`Top20BoundaryTests` **5 / 0**；
五条 DocsNets 4/3/5/3/2；基准 **exit 0**（`all 14 profiles within the gate`）；
fidelity `--all --generated-on=2026-10-30` **exit 0**、三行 `gate pass` 且读数**逐位未变**
（lindwurm 95.8 / 84.4 / 96.1、m1s 97.0 / 91.3 / 95.0、m2s 93.8 / 74.2 / 89.8）——
这正是"这个缺陷在 fidelity 上不可见"的实证。

### 8.7 2026-10-31 第七段：模拟器跑道的"偶发红"是墙钟预算，且不能用确定时钟去修

`SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow` 偶发转红
（空载 150 连 1 次、8 个忙等进程 30 连 2 次，两次红的断言还不是同一条）。把 `check.Summary`
落盘后定性：**真实墙钟下同一份代码连跑 4 次得到 3 种读数**（威力 21475 / 21365 / 21365，
辉煌箭 13 发 15 段 / 10 发 12 段）——不是偶发，是每次跑出的循环都不同。

原因是 `BardPlannerBridge.ReplanBudgetMicros = 800` 配 `PlanDeadline.After(...)` 是搜索的**唯一**上限：
机器越忙，单帧内能展开的节点越少。探针（内存缓冲 + `ProcessExit` 落盘）实测：

```
真实墙钟   ：attempts=669  nodes min=0 p50=12 p90=17 max=27 zero=38
```

**每次搜索中位数只展开 12 个节点。**

试过的修法（**已撤回**）：给测试注入"每读一次推进 1 µs"的 `ICombatRoutineClock` 替身。
读数确实逐位可复现（4 次同哈希），但那是 **750 个节点 vs 真实的 12 个**——60 倍算力，
循环因此变差：DoT 威力 1780 → 165、伤害事件 168 → 97、威力合计 21365 → 20470。
**它不是"去抖"，是"给 AI 发真机上没有的算力"。**

⇒ 处置：注入与探针全部撤回（`BardPlannerBridge` 与 `SimulatorBardScenarioTests` 逐位回基线）。
要让这条基线可复现，必须先把预算从**微秒**换成**节点数**（`PlanDeadlineSearch.Run` 已有
`nodeBudget` 参数），那是**生产口径的改动**，属计划外决策，本轮未做，如实登记为未解决。
细节见 `docs/ai-acr/negative-results.md` 第 34 节。

### 8.8 2026-10-31 第八段：`--ai-run` 本来就红，本轮只是把红点从 ③ 挪到 ②

补完第四处同源声明（发动率）之后 `--ai-run` 在第 ② 阶段抛
`关爆发不该把 DoT 一起关掉：DoT 威力 1370`（门槛 `MinDotPotency = 1_500`，
`test/AEAssist4.Simulator/AiRunCheck.cs:69`，自 `28b0a6e` 起未变）。连跑 8 次读数落在
1055–1720 之间，只有一次越线。

三步定性，每一步都否掉了上一个假设：

1. **先查是不是本轮引入的**：把刚加的 `BardRateModifiers.MultiplierAt` 换回 `1f` 后连跑 4 次，
   照样红（1095 / 1190 / 1095），而且第 4 次红在阶段 ①（1360 < 1500）⇒ 与本轮改动无关。
2. **干净 HEAD 对照**（`git worktree add .tmp\base HEAD`，`43b794f`）：4 次全部红，但红在
   **阶段 ③**（`关 DoT 后 GCD 发数 23 < 48`）⇒ **`--ai-run` 在基线上就是红的**，
   本轮只是把红点从 ③ 挪到了 ②。`artifacts/ai-v2/s0-ai-run.log`（2026-10-22）也记着
   更早一次失败是 `总威力 21910 < 23000`——这一项从来没有长期保持在绿。
3. **② 阶段的 DoT 到底怎么了**（只读探针，按阶段记 `PotencyByStatus`；`1200` 每跳 20、`1201` 每跳 25）：
   `free` 恒为 1780（caustic 780 + storm 1000，施加 3 次）；`burst-off` 的施加次数掉到 1–2 次，
   两条 DoT 各缺一段。⇒ **不是被整段关掉，是补刷不够**。`BardControl.BurstBlocked` 只禁
   `BurstBuff | BurstCooldown`，Caustic/Stormbite 是 `Gcd | Dot`，**没有被一起禁**。

归因与 §8.7 是同一根因的两面：补刷要靠前视看见"这一发 100 威力换回 28 秒的一段 DoT"，
而在线预算 800 µs 下**中位只展开 12 个节点**。关爆发后候选域变大、预算没变，于是每次都选了
眼前更值的填充 GCD。

**处置**：门槛**不改**（调低 1 500 会把缺陷锁进门槛，方向与 `SoulVoiceThreshold` 那次相反），
`--ai-run` **不报通过**——它在干净 HEAD 上就未通过，且该命令不在发布门禁的步骤清单里
（`docs/combat-routine-release-baseline.md` 的 CI 一节只收 `--bard-smoke` / `--combat-run`
与无头替代测试）。同源无头门 `AiBardCombatRunTests`（1/0）与
`SimulatorBardScenarioTests.CombatRunHoldsItsRegressionBaselineWithoutAGameWindow`（7/0）都是绿的。
细节与三条教训见 `docs/ai-acr/negative-results.md` 第 35 节。

#### 更正（第 50 轮）：`--ai-run` 现在是真的通过了，靠的是补满视界

上面那条处置写的"要做的是让搜索在关爆发后仍能看见 DoT 存量"，**§8 第 47 轮那条视界修复正是它**。
`EventHorizonMs` 从 12 格（30 000 ms）补到 18 格（45 000 ms = `DotDurationMs`）之后，
A/B（同一棵树，只改这一个常量与随之的 `PlanMaxDepth`，每次整体 `-t:Rebuild`）：

| 视界 | `--ai-run` |
|---|---|
| 12 格 | **10 / 10 失败**（全部阶段 ②，`DoT 威力 1095 / 1190 / 1330 / 1370`）|
| 18 格 | **0 / 15**（空载）+ **0 / 8**（6 个忙等进程）|

`MinDotPotency = 1_500` **没有动**。⇒ 本节当时把"基线也红"当成了结案证据，
而那条红本来就是"视界只给 DoT 算三分之二"这个待修缺陷的**另一个症状**。
**"基线也红"不等于"与我的改动无关"——它也可能与我还没做的那件事有关。**

#### 更正（第 56 轮）：上面那句"45 秒视界里没有诗心判定边界"是错的

交付清单第十一遍我写过歌不被选中的原因是"`SongRemainingMs` 归零才排 `BuffExpired` ⇒ 45 秒视界内没有诗心判定边界"。
**这句话错了**：`JudgeProcBoundaries`（`src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardMechanics.cs`）
由 `Facts.SongProcIntervalMs = 3 000` 驱动，歌自己的进度用"剩余"反推，**不依赖 `BuffExpired`**。
探针（真内核、唱 `3559` 后逐 3 000 ms 推进到 45 000 ms）读数：
`procTicks=14 soul=55 firstGrantAt=6000` —— **45 秒里判了 14 次**，灵魂之声 0 → 55。

真实原因是**估值里没有这一项**：`PassiveValueOver` / `HorizonScore` 只结算"已挂 DoT 的剩余跳数"，
诗心与灵魂之声是存量资源，只在后续被花掉时才变成收益，而那属于契约点名不许猜的"还没做的决策"。
⇒ 没唱歌与"唱完并攒了 55 点灵魂之声"两个状态在估值上**完全同价**。

永久回归 `test/AEAssist4.Planner.Tests/Jobs/Bard/BardSongValuationTests.cs`（2 条）：
一条钉"机制在跑"（`GlobalProcTicks == 14`、`SoulVoice > 0`），一条钉"估值看不见"（两状态走到同一时刻后
`HorizonScore` 与 `PassiveValueOver` 逐位相等、`TerminalValue` 仍 `NaN`）。变异各打一条：
注释掉 `JudgeRepertoire` ⇒ `Expected: 14 / Actual: 0`；给 `HorizonScore` 加上灵魂之声 ⇒ `Expected: 0 / Actual: 55`。
**第二条变异第一次没红**——比较放在"刚唱完那一刻"，那时灵魂之声还是 0，等号恒成立，测试什么也没比。
详见 `docs/ai-acr/negative-results.md` §45。

### 交付状态清单

- [x] 静态审查与设计裁决、代码证据、任务卡。
- [x] 明确训练开发/外部认证边界，以及零 tail 完整回报的正确语义。
- [x] 三项机制修正、真实缓存证据、构建/回归/重放对照及剩余失败记录。
- [x] WP-MPC 实施并通过验收 1–4（验收 4 在第一遍闭合，见 §3.3；验收 1–3 在第二遍闭合，见 §3.4；验收 1 的第五句「成功恰好关联一次 `AttemptId`、终态重复不重记」在第 57 轮补了 ledger 侧与签发侧两条测试，见 §3.4 末条）。
- [x] WP-Teacher-dev 实施并通过验收 5–7（见 §4.3；`Planner.Tests` 762/0，`train-model` exit 0，`reloadDrift=0`）。**后四格在 50 000 节点预算内产不出完整回报，如实登记为未覆盖，不算通过。**
- [x] WP-Replay 实施并通过专属因果/计数回归。**§5.2 第 4、5 条的延迟数值被实测证伪并撤回；第 6 条（重放侧双目标身份）第三遍试过、量出代价后整体回滚（见 §5.6）：世界侧加第二个敌对落点会让严格 cast 从 93.8 % 掉到 76.6 %，换来的只有 +0.4 点且仅用于诊断的 DoT。留下来的只有三处"按目标比而非按状态比"的口径修正与一条回归。要真做这一条，得先解决日志的 `party` 分不出第二 boss 与小怪这个前置问题。§5.3 的五组回归已在第二遍补齐（见 §5.5）。第 5 条（去 1.9 s 宽限）第四遍实现过因果落地模型再回退（见 §5.7）：只删宽限要付 10.7 个点，1 300 ms 的落地延迟补不满（83.9 %），补满需要 3 000 ms 与实测矛盾；宽限**保留**。** **第五遍（2026-10-31）：世界侧多落点做出来了、读数更差，机制保留但默认关（见 §5.6 补记与 `negative-results.md` §39）——双落点让主目标从 74.2 % 掉到 70.0 %，两个 boss 都计入门只有 59.6 %，所以 `SECOND_TARGET` 默认关、三场读数逐位回到改动前。第 6 条要的是"保留双 target 并计入读数"，计入之后更差 ⇒ 仍不勾。** **2026-11-01 更正（见 `negative-results.md` §39 的更正块）：上面那个降幅的归因（"GCD 与资源要在两个落点之间分"）已证伪。** 同脚本两臂的 cast 逐位相同（`7121/7591`、`worldTotal 7453`），而脚本重放**从不重选 GCD**（按日志顺序逐条提交），所以"资源被分摊"在这里结构上不可能发生。 **2026-11-01 三条补充（§48 / §49 / §54）：① 那个"`party` 分不出第二 boss 与小怪"的前置问题已被推翻——`actors.json` 一直有 `subType`，分类器已加 `boss2` 档；`party` 上的三条单目标 DoT 实测 309 条全是正 actor id（真实小怪，零环境哨兵）。② 第三格（小怪落点）已铺并**默认开**（判据违反不是口径问题），m2s 74.6 / m1s 90.2；小怪落点后来又从一个加到**三个**（`AddTargetObjectIds = [9, 10, 11]`，按新增的 `ActionRow.ActorTarget` 逐 actor 路由），全目标口径 m1s 83.5 → 80.75 % 而残差 25 → 0。③ 第二 boss 的 `SECOND_TARGET` 仍默认关，理由是**口径未决**（不是"更差"）。**第 6 条仍不勾**：剩的是"哪一个口径算真"的口径裁定，不是实现缺陷。** **2026-11-01 两条补充（§59 / §60）：④ 第二 boss 落点已翻成默认开**——"口径未决"这个理由已过期，`actors.json` 的 `subType` 加上 `ActionRow.ActorTarget` 让逐目标路由是可判的，而"默认关"本身就是一个有方向的判决（它把日志算在另一个 boss 上的 371 发砸给主目标，与"不能把 add 合并为 boss"同一个违反）。翻过来之后 m2s 门读数 74.65 → 70.42 %、阈值按机械规则 0.726 → 0.684（`dot-all-targets` 的残差 383 → 0）。**⑤ §60 又把世界的一个真缺陷修掉**：时间轴声明的 untargetable 段里 DoT 不该继续结算跳伤（此前世界只看"目标这一侧是否存在"，不看"整段战斗的敌人是否可选中"），修好后三场 92.9 / 90.2 / 75.8 %、全目标 92.9 / 80.75 / 67.32 %，`logTicks` 与 `cast` 逐位未变。⇒ **第 6 条里"实现缺陷"那一半已闭合**，剩下的是判据口径本身（`dot-all-targets` 要不要进 `config/fidelity-thresholds.json`），仍未勾。 **⑥ §64（2026-11-01）：DoT 断档的最后一环修好了**——重排队的等待量 `wait = max(剩余 GCD, 自己的复唱)` 不含动画锁，于是"GCD 与复唱都读 0、只有锁挡着"的那一发 `wait = 0`、连一次重试都没有（lindwurm `107 915` 的 Iron Jaws 就是这样把整场 DoT 弄断的）。改成只对 DoT 施法补锁时长（`AppliesDot` 直接扫技能表、不抄 id）之后，门读数 100.0 / 92.1 / 83.6 %、全目标 100.0 / 82.38 / 73.19 %，代价是 cast 各掉 0.6 / 0.1 / 0.8 点。**第 6 条仍不勾**，理由不变：剩下的是判据口径（`dot-all-targets` 要不要进 `config/fidelity-thresholds.json`）。

第 61 轮再量世界侧，308 跳的去向查清了：**单落点那臂把每一发 DoT 都砸在主目标身上**（20 份 m2s 共 **815** 发、第二落点 **0** 发），而日志把那批里的 **371** 发算在另一个 boss 上；双落点那臂按日志分派（主 **444** / 第二 **345**）。两臂的 DoT 总时长几乎一样（21 156 801 → 20 975 042 ms，**−0.86 %**）⇒ 不是"窗口变短"、更不是"补刷变稀"，是**路由**。

⇒ **74.2 % 与 70.0 % 不是"好"与"差"，是两套口径**：`SECOND_TARGET=0` 会白送主目标一批本属于另一个 boss 的施加，`=1` 才照日志分派。**不要再用 74.2 > 70.0 论证"双落点更差"。** 第 6 条仍不勾，但理由改成**口径未决**——fidelity 要不要为 DoT 认目标身份是口径决定，不是实现缺陷，本轮不解决。

> **2026-11-01 再收窄（见 `negative-results.md` §48）：第 6 条的后半句是明确的判据违反，不只是"口径未决"。**
> 原文那句「**不能为了匹配把 add 合并为 boss**」今天确实被违反：m2s 语料里三条 DoT 施法（`7406`/`7407`/`3560`）按桶是 `boss=276 / boss2=257 / **party=52**`，而 `party` 那批在 `SECOND_TARGET=0` 与 `=1` 两种配置下**都落主 boss**。回原始 `events.jsonl` 按 `targetID` 符号重数（20 份 parse，只算诗人自己的三条 DoT、排除主 boss）：`dotNeg=0 dotPos=309 dotZero=0` ⇒ **`party` 桶里这些 DoT 施法 100 % 是正 actor id 的真实小怪**，一条环境哨兵都没有。先前"`party` 分不出来所以不猜"的理由（§36）在**单目标 DoT 动作**上不成立——单目标动作不可能是 AoE 落点。
> 代价也已量清（`SKIP_ADD_DOT` 探针，`SECOND_TARGET=0`）：跳过这批施加则严格 cast **7121 → 7060（−61）**、DoT 窗口 316 → **318**（只 +2），日志侧 `logTicks` 一字未动（4720 两臂相同）⇒ 这是**有收益的合并**，正因如此一直没被发现（与 §39 的双落点同款形状）。**没有把它留下**：跳过只是"把错的变成缺的"，语义上并没有更对；正确形状是给 add 一个**第三落点**，那要动 `SimulatedCombatWorld` 的 DoT 槽/快照/到期/跳伤与 `MeasureDotWindows` 的 off-target 口径，属计划级决定。
> 于是第 6 条的两个半句要分开记：**「保留双 target（第二个 boss）」已做**（`SECOND_TARGET=1`，805 窗口）；**「不能把 add 合并为 boss」在第 66 轮修好了**（见下方一段）。
> **第三条路（把 add 的 DoT 声明成"不可测"、复用 `none` 那套排除表）也试过并否掉了**：`EXCLUDE_ADD_DOT` 探针下 m2s `recall` 93.81 → **93.79 %**、m1s 97.00 → **97.03 %**——几乎不动，因为分子分母一起掉了 52 / 79 发，**这仍然是改分母**，而世界依然没有那些 DoT，判据违反一分未修；`precision` 反而降（m2s 95.55 → 94.87 %），因为世界侧那些施加还留在分母里。⇒ 排除表只适用于"日志自己没有这个信息"（`none`），不适用于"日志有、是我们表达不了"——后者必须报覆盖不足。
> **2026-11-01 第三次（§49）：第三落点铺出来了，判据修好，读数是两个数各走一边。** `TrainingWorld.AddTargetObjectId = 9`、`Create(... , bool addTarget = false)`、`DirectWorldReplay.HostileTargetFor` 分三档（`boss2`→第二 boss、`party` 上的三条单目标 DoT `7406`/`7407`/`3560`→小怪格、其余→主目标）、世界跳按自己的目标换算（小怪格在日志侧记成 `-2`，必然落进 off-target，主目标窗口一条都不污染）。**默认开**（`ADD_TARGET=0` 只用于 A/B）：第二 boss 是"口径未决"可以默认关，但"不能把 add 合并为 boss"是**判据写死的硬要求**，没有口径可争。读数：

| 集 | 臂 | DoT 窗口 | 世界跳 | `coverageShortfall` |
|---|---|---|---|---|
| lindwurm | 两支 | 346 / 410（84.4 %） | 4 652 | 不变 |
| m2s | 现状 | 316 / 426（74.2 %） | 4 994 | 19 + 91 |
| m2s | **小怪落点** | **318 / 426（74.6 %）** | 4 982 | — |
| m1s | 现状 | 484 / 530（**91.3 %**） | 5 992 | 24 |
| m1s | **小怪落点** | **478 / 530（90.2 %）** | **5 913** | **30** |

> **m1s 那 −1.1 点是原来白送的分**：`party` 桶里 79 条 Coffinmaker（`subType=NPC`）的小怪 DoT 施加此前一直被合并到主 boss，等于**替主目标续 DoT**；如实分开后 `worldTicks` 5 992 → 5 913、`coverageShortfall` 24 → 30。`applies.world` 592 → 587（`log` 620 与 `rejectedCasts` 7 不变）、`casts.strict` 7579 两臂相同。⇒ `91.3 %` 与 `90.2 %` 不是好与差，是"把小怪的量算给 boss"与"如实分开"两套口径（与 §39 的 74.2 / 70.0 同款）。回归 `test/AEAssist4.BardAI.Fidelity/AddTargetTests.cs` 5 条 + 变异（摘掉路由 ⇒ 前两条红、后三条仍绿）；认证表已改为 **84.4 / 90.2 / 74.6**。
> **2026-11-01 补记（§50）：落点修好之后，`dot-all-targets` 的"测不了"理由是错的，而状态码没变所以没人喊。** 它一直报 `UNTESTED`（m1s 88 窗口 / m2s 447 窗口），看起来"还在等同一件事"；但打开报告里的 `detail`，原文写着 "the replay targets one main target by default" 与 "it is off because it made the reading worse"——**两句在第 66 轮之后都不成立**：小怪格 `AddTargetObjectId = 9` 默认开，且 m1s / m2s **20 / 20 份 parse 全部**带 add 上的 DoT 施法；第二 boss 落点默认关的理由是**口径未决**（§39 已更正）。`FidelityCertificationBuilder.DotAllTargets` 已改成明确写出"**不是**因为重放表达不了……拦住认证的是**门只数主目标**"，回归 `FidelityCertificationBuilderTests.DotAllTargetsIsNotApplicableOnlyWhenTheLogReallyHasNoOffTargetWindow` 加三条断言（含 **`Assert.DoesNotContain("made the reading worse", ...)`**），变异（把 `counts the main target only` 换成 `was worse when the slot was on`）⇒ 该条红。三场读数逐位不变（346/410、478/530、318/426）。**教训**：状态码相同的改动没有回归保护，所以"理由"必须自己带断言；修掉一条判据后要回头搜还有谁在拿它当借口。
> **2026-11-01 再补（§51）：第 6 条"保留目标身份"在世界侧已经成立，但认证拿不到它——拦住的是门，不是机制。** 实测三种配置下 m2s：

| 配置 | 主目标 DoT 窗口 | off-target 窗口 | 门读数 |
|---|---|---|---|
| `SECOND_TARGET=0`（现状） | 316/426 = **74.2 %** | 447（otherBoss 383、adds 64） | pass（棘轮 72.6 %） |
| `SECOND_TARGET=1` + add 默认开 | **482/805 = 59.9 %** | 64（全是 adds） | **fail** |

`=1` 那臂 `otherBossWindows` 从 383 掉到 **0**、`onTargetWindows` 从 426 涨到 **805** ⇒ **第二个 boss 的窗口已经被完整计入门**，机制上第 6 条要的"各自计入"做得到。剩下的 64 个 add 窗口仍未进门，是因为 `dot-windows-main-target` 这个**指标名本身就写着主目标**；覆盖它们的指标是 `dot-all-targets`，而它今天报 `UNTESTED`。

⇒ 所以第 6 条真正的剩余工作**不是**修机制，是**决定 `dot-all-targets` 要不要变成实测项**：一旦要，m2s 的 DoT 读数就从 74.2 % 变成 59.9 %，而棘轮 `config/fidelity-thresholds.json` 的 72.6 % 是按 426 窗口定标的，**必须按"重新定标"流程走**（`docs/contracts/brd-fidelity-v1.md:286` 已警告过这类"分母一改历史阈值立刻不可比"）。那是口径 + 门槛的双重决定，本轮不动，如实登记为**口径未决**。
  > **2026-11-01 更正（§52）：上一段里"门槛要重新定标"与"口径未决"两句都不成立，`dot-all-targets` 已改成实测项。**
  > ① **门槛不是定标的，是机械推导的**：`brd-fidelity-v1.md:87` 写着 `floor(实测 − 2.0 pp, 0.1 %)`，三份报告的
  > `thresholds.dot.recalibration` 逐字印着同一条规则（`lindwurm measured=0.8439 → threshold=0.66`、`m1s 0.9019 → 0.83`、
  > `m2s 0.7465 → 0.726`，全部 `compliant=True`）。分母换了它自己会跟，没有审批这一步。
  > ② **口径早就写死了**：计划 `:276` 原文就有"**同一 cast 对两目标的合法效果各自计入**"——那就是 `dot-all-targets` 的定义。
  > 它不欠决定，是欠实现；"口径未决"在 add 落点做出来之后就过期了，而我没回头复查那句话还算不算数。
  > ③ **落地**：`MeasureDotWindows` 加第 8 个参数 `long addTargetId = 0`；`FidelityFightRunner.AddActorId` 逐 parse 选出
  > **DoT 窗口最多的那个小怪 actor**（与 `SecondBossActorId` 同一套数据自证）；结果挂在 `DotAll`（parse 与整场两级）并作为
  > **`dot.allTargets`** 写进报告，与门读的 `dot` **并列**。
  > ④ **只计一个 add 格是刻意的**：世界只有一个 `AddTargetObjectId = 9`，而 60 份 parse 的小怪窗口分布是
  > `distinct=0:20 / 1:13 / 2:24 / 3:3`，每份取窗口最多的 actor 只覆盖 **83.4 %（446/535）**。把剩下的也塞进同一格就是
  > §5.2 第 6 条禁止的"merge an add into a boss"，只是换了个方向——所以它们如实留在 `dot.allTargets.offTargetWindows` 当残差。
  > ⑤ **读数**：`dot.allTargets` = **84.4 / 83.5 / 65.3 %**（门仍在 84.4 / 90.2 / 74.6 且三场 `gate pass`
  > ——**没动任何受门的数**）。`SECOND_TARGET=1` 时 m2s 的残差 **归零**（`n=869 / off=0 / 55.7 %`），那才是完整形态。
  > 回归：`FidelityGateTests` 两条（`DotWindowsOnAddsAreReportedSeparatelyAndExcludedFromTheGate` 追加断言 +
  > `AnAddTargetOnlyCountsWindowsOnThatExactActor`），变异 ⇒ 两条同时红；schema 快照同步加 `dot.allTargets` 字段集。
  > **教训**：把"这需要一份口径决定"当理由之前，先去契约里搜一遍它有没有说过话。
  > **2026-11-01 再补（§54）：小怪落点从一个加到三个，`dot.allTargets` 的 m1s 从 83.5 % 变成 80.75 %，而那是修好。**
  > 60 份 parse 的小怪 DoT 窗口按 actor 集中度是 `top1=83.6 % / top2=96.7 % / top3=100 %`，actor 数分布
  > `0:20 / 1:33 / 2:4 / 3:3`（**没有 4 个的 parse**）⇒ 三格是上确界。一格装不下的根因不在重放，在数据管道：
  > `ActionRow.Target` 是归桶后的字符串，`party` 一个桶装着所有小怪，**信息在进入重放之前就丢了**。修法是加一列
  > `ActionRow.ActorTarget`（原始日志 actor id），重放按它逐 actor 分配落点；表外的 actor 落第 0 格并如实计入残差。
  > m1s 的分母 589 → 613（+24 个此前根本不在读数里的窗口）、分子 492 → 495、残差 25 → 0
  > ⇒ **看见之后只有 3 个通过、21 个失败**。受门的 `dot-windows-main-target` 三场逐位未变（84.4 / 90.2 / 74.6）。
  > 回归 `ThreeAddActorsLandInThreeDistinctSlots` 与 `AnActorOutsideTheTableFallsBackToTheFirstSlotAndBossCastsStayOnTheBoss`；
  > 变异（关掉 actor 路由）单条红。途中自己造了一个真缺陷并靠 `read` 复查发现：`AddSlotActorOf(...) is { } x ? x : addActorId`
  > 把"null 表示不适用"与"null 表示没有值"压成一支，结果**主目标的每一跳都被贴到小怪 actor 上**——不崩、不红、只在读数上变差。
  > **2026-11-01 再补（§55）：读数早就有了，`dot-all-targets` 却还在报 `UNTESTED`——认证项一次都没读过 `DotAll`。**
  > §52 建了 `dot.allTargets`、`FidelityCommand` 把它写进 JSON、schema 快照也钉了字段，三步全做了，**唯独认证项没消费它**。
  > 这是比 §50 更窄的一种形式：§50 是"理由过期了但状态码没变"，这里是"数据到手了但没人读"。两者在报告里长得一模一样。
  > 改法：`DotAllTargets` 读 `measurement.DotAll` 的分子分母（**不借门那一份** `Dot.Windows`），只有分母为 0 时才退回
  > `UNTESTED`（并写清门外还剩多少、卡在 `SECOND_TARGET` 上）或 `NOT-APPLICABLE`（本副本没有非主目标 DoT）。
  > 读数：`NOT-APPLICABLE`/`UNTESTED` → **`FAIL` 346/410 = 84.4 %、495/613 = 80.75 %、320/490 = 65.3 %**。
  > **没有任何一项因此变成通过**——它只让"离目标多远"从看不见变成看得见（30 个点的缺口原来读起来像"没测"）。
  > 受门的 `dot-windows-main-target` 三场逐位未变、三场 `gate=pass`。回归 14 → 16：`DotAllTargetsReadsTheAllTargetNumbersNotTheGatesOwn`
  > （夹具让两个口径刻意不同：门 8/10、全目标 12/20）与 `TheAllTargetDenominatorNeverShrinksBelowTheMainTargetOne`（结构不变量）；
  > 变异（改读门的分母）⇒ 单条红。**教训：判据是"这条读数在报告里有谁消费"，不是"它在报告里存在"——搜一次字段名的读取点就够。**
  >
  > **2026-11-01 补记（§56）：这 174 个失败窗口逐窗量过了，三场不是同一个病，而且这一项还没有门。**
  > `timing = 0`（没有一例是"跳数对、时间错"），全部是数量差，但方向在换边：
  > lindwurm `excess 35 > shortfall 29`、m2s `excess 89 ≫ shortfall 19`、**m1s 反过来 `shortfall 30 > excess 22`**。
  > `excess` 那一侧的机制是"世界 DoT 比日志多活约 14 秒"（199 个 excess 窗口 `logSpan` 均值 26 474 ms、
  > `worldSpan` 均值 40 764 ms），已由 `dot.excess.ticksInUntargetable` 报到（lindwurm 133 / m1s **0** / m2s 156）——
  > **m1s 是 0 是因为它的时间轴 `segments: []`（§22 已定），所以 m1s 的 excess 只能另有原因。**
  > 最刺眼的一类是"1 条日志跳 vs 15 条世界跳"（45 秒窗口只留 1 条 `damage`），但只有 8 个窗口、占 excess 跳的 8.7 %。
  > **真正的发现是：`dot-all-targets` 已经是实测项，但它还没进 `config/fidelity-thresholds.json`。**
  > `FidelityThresholds.MetricNames` 只有 `cast` / `dot` / `buff` 三条，认证表里的 `FAIL` 只是给人看的、不挡人。
  > 要不要让它成为第四条门（改 schema + 给两个副本重定标棘轮）是口径决定，本轮未动。
  >
  > **2026-11-01 补记（§59）：第二个敌对落点从"默认关"翻成"默认开"，第 6 条的判据违反先补上。**
  > 上一段把"要不要让 `dot-all-targets` 成门"留成了口径决定，但同一段里还有一件**不需要裁定**的事：
  > 小怪落点默认开、第二个 boss 落点默认关。两种落点两套默认值，而默认关的代价是**日志算在另一个 boss 上的
  > DoT 施加全被砸到主目标头上**（20 份 m2s parse 共 371 发，主目标 `applies.world` 815 / 第二落点 0）——
  > 那与第 6 条禁止的"把 add 合并为 boss"是同一个形状，只是方向相反。
  > 改法：`FidelityFightRunner.SecondTargetEnabled(string? configured) => !string.Equals(configured, "0", StringComparison.Ordinal)`。
  > 读数：m2s 主目标口径 **318/426 = 74.65 % → 300/426 = 70.42 %**（`worldTicks` 4 982 → 4 651、`applies.world` 814 → 789），
  > `dot-all-targets.offTargetWindows` **383 → 0**（`n=869 / 484 = 55.70 %`）；m2s 的 `dot` 棘轮按
  > `floor(0.7042 − 2 pp, 0.1 %)` 重定为 **0.684**（原 0.726），另两个副本与 `cast` / `buff` 一个字未动，三场 `gate=pass`。
  > 回归 `SecondTargetTests.TheSecondSlotIsOnUnlessTheSwitchSaysZero`，变异（改成 `== "1"`）⇒ 单条红。
  > 落盘 `brd-fidelity-v1.md` 三处（认证表读数、`:87` 之后新增"第二次重定"表、多目标条目里的默认值说明）。
  > **教训：一个默认值是"有方向的判决"，不是中立状态；两个默认值互相不一致时，那个不一致本身就是缺陷。**
  >
  > **2026-11-01 补记（§60）：§59 之后 m2s 全目标口径的缺口按目标拆开了，并修掉了一条真守卫。**
  > m2s 的 869 个窗口按目标分三块：主目标 426 窗 300 过（70.42 %）、第二 boss 379 窗 182 过（48.02 %）、
  > 小怪格 64 窗 2 过（**3.12 %**）。第二 boss 以 excess 为主（159 窗、世界比日志多跳），形状是
  > "日志在 actor 离场后整段停摆、世界照常每 3 秒一跳"——日志一跳停在 105 759、下一跳 120 745，中间 15 秒
  > 正好是 `m2s.json` 声明的 `[106000,117600)`。小怪格同款。
  > 修法：`SimulatedCombatWorld.AdvanceStatuses` 里在 `IsTimelineTargetGoneAt` 之后加
  > `if (IsScheduleUntargetableAt(tickAtMs)) continue;`（两条守卫分工：前者管"目标这一侧不存在"，
  > 后者管"整段战斗的敌人一律选不中"；世界已据同一份 `_schedule` 把 `IsTargetable` 置假、也拒绝对敌动作，
  > 只有 DoT 结算这一处在给另一个答案）。读数：lindwurm 346/410 → **381/410**、m2s 300/426 → **323/426**、
  > 全目标 484/869 → **585/869**，而 `logTicks` 与 `casts.strict` 三场逐位未变（分母没被改小）。
  > **这一条我先判成假修复、撤回，又判回真修复——来回两次都记在 `negative-results.md` §60。**
  > 撤回依据是"lindwurm 的 `[209900,221500)` 在 91 份原始缓存里有 9 765 条 `damage`"，那是**跨语料统计错误**：
  > 91 份缓存是三场不同的战斗（lindwurm 42 / m1s 28 / m2s 21），统一套同一个相对毫秒窗口毫无意义。
  > 按每份自己的 `startTime` 归零、按 `fightName` 分组、只数诗人自己：**lindwurm 8 661 跳里 0 跳落在窗口内、
  > m2s 9 420 跳里 16 跳（0.17 %）**；lindwurm 42 份缓存全部在窗口附近有 `targetable=0` 的
  > `targetabilityupdate`，且全部 0 条诗人 DoT 跳。⇒ fixture 是对的，守卫留下。
  > 回归 `SimulatedCombatWorldTests.DotTicksDoNotLandInsideADeclaredUntargetableWindow`（对照臂 4 跳 / 80d、
  > 声明 `[4_000,10_000)` 后 2 跳 / 40d；变异 ⇒ `Expected: 2 / Actual: 4` 单条红）。
  > 两条跨代棘轮按机械规则重钉，形状都是"只动 DoT、调度一格不动"：`ReferenceSuiteTests.SelectionAggregateBaseline`
  > **29 470.97 → 29 457.80**（另四个无时间轴窗口的场景一分未动）、`ProcScriptDerivationTests.OffReproducesThePreP2Summary`
  > 的 mean potency **68 346 → 68 192**（十个计数格逐字不变）。
  > **教训：撤回也要有可复算的读数——这次撤回依据是一个既错又更弱的统计量，却因为"反证感强"被直接采信；
  > 拿"已被自己改过的读数"当证据是循环论证，反向对账要数未经世界加工的那一侧。** 见 `negative-results.md` §60。
  > **2026-10-31 追加（§38）**：这里原写"第 4/5 条在等一个能把生效时刻与到达时刻分开的读数"。**那个读数后来找到了，而且它证明这两条不值得做**：`calculateddamage` 与 `cast` 时间戳 100 % 相同（快照边）、`applydebuff` 与同包 `damage` 100 % 相同（落地边），延迟按技能各自不同、跨 90 场稳定在几毫秒内——是游戏时序不是采集时序。但 `3000` 整除 `45000`（15 跳），45 秒窗口在任何相位下恒含 15 个网格点（99 099 组穷举违例 0）⇒ **平移落地时刻只改相位不改跳数**，对覆盖率原理上不可观测。第 4 条从"待读数"改为**已否决**，第 5 条随之**已否决**。
- [ ] **WP-MPC 最后一条判据「生产不再调用旧择优入口」**（第六遍试过"堵掉回退"，判为坏交易并撤回，见 `negative-results.md` §31：回退降 120 → 0 的同时单场 GCD 从 49 发掉到 38 发、出现 2 次整格空转——那 120 次里有相当一部分是 lane 在 GCD 就绪**之前**把动作提前排进宿主队列，属于本职。**不要把判据偷偷改成"每个 GCD 机会都由方案交出"来让它通过——那是一条更弱的话，实测 24/24，但它不等于"生产不再调用旧择优入口"。这一行按字面判据保持不勾。**）：验收 1–4 已过（见 §3.3 / §3.4）。第三遍（§3.5）修掉三个前置真缺陷（DoT 快照未锁、奖励模型不认纷乱箭 3 段、视界 2 000 ms 短于一格 GCD），第四遍（§8.3）又修掉三个（GCD 给接不住的 oGCD 无条件让路、MinReplanIntervalMs 节流、视界 7 500 ms 看不见一整段 DoT），第五遍（§8.4）再修三个（候选域混进已被替换的低级动作、`PlanCapacity.ActionUseCounters` 16 太小让 204/216 次搜索抛异常、`PlanMaxDepth` 24 装不下 12 格视界；同段记的"GCD 就绪时推进边一步跨过整段视界"那条已于当晚证伪并撤掉，见 §8.4 的更正）。`SimulatorBardScenarioTests` 与 `AiBardCombatRunTests` 全绿、GCD 24 → 49 发。**仍然不勾，而这一轮把"还差多远"量清了**：新增两个只在真正登记移交那一行 +1 的计数器（`GcdFromFirstIntentHandedOut` / `GcdSearchFallbacks`），实测 60 秒 / 600 帧 / 每次读时钟 1 µs ⇒ **24 个 GCD 机会全部由方案交出（24/24），旧搜索回退被问 120 次**；oGCD 侧 25 / 41 个机会来自方案，而**走回退的只有 6 次**（第七遍新增 `OgcdSearchFallbacks` 才看出来）⇒ oGCD 的缺口不是"旧入口抢走了"，而是"那 10 个机会根本没有方案覆盖到"，方向与 GCD 侧相反（见 §8.5）。**第八遍实测了"那就把 oGCD 的 `Select` 摘掉"的代价——灾难性的**：歌切换 3 → **0**、威力 20 415 → **16 990**（−17 %）、oGCD 46 → 20 发，`SimulatorBardScenarioTests` 与 `AiBardCombatRunTests` 双双转红；机制是 `BardDecisionLoop` 的 `structuralSongPlan` 分支让"分数不为正"的歌也能出手，短路回退等于关掉结构动作的唯一通道。已整体回滚。⇒ **oGCD 侧的旧 `Select` 现在不是"回退"，而是歌/爆发开关的入口，在把结构动作迁进方案之前不能动。****120 这个数不是"120 发由旧搜索决定"**：120 ≈ 24 × 5，是同一格在 GCD 转好前半秒的队列窗口里被反复提同一发（回退的本职，见 §31），拿它当分母会把缺口夸大五倍。前几轮记的 "22/24" 与 "144 帧里 6 发" 口径都不对（用跨帧粘住的布尔标志量），已作废并记进 `negative-results.md` §28 / §30。**关键教训**：我曾把回退换成 `throw` 观察到"一次都没触发"，据此写下"这条路径已不再被走到"——假的，`ResolverLaneRunner.cs:48` 把 resolver 异常一律吞成 `NoDecision`，120 次抛出一次都没让我看见。**第六遍（§8.6）再修一个同类的定价缺陷**：奖励模型只读事实表的**基础档**威力，不认 `BardPotencyScalings` 的档位/线性取档（绝峰箭满资源被低估 5 倍、完美音调的相对顺序会翻、返场余音攒满时低估 1.6 倍）。它**在 fidelity 上完全不可见**（三场逐位未变），只在模拟器跑道上表现为"资源被囤着不用"（灵魂之声峰值 75 → 40、威力 +1 060、辉煌箭加成 0 → 2 段）；`SoulVoiceThreshold` 因此按四栏记录由 60 修订为 30。**第九遍（2026-11-01）把 oGCD 那 10 个两边都没出手的槽位归因到机制层，并修掉其中一个真缺陷**：`ProjectRecastGroups` 的守卫原为 `current > group.Charges`，而起点 `EmptyUnknown` 给每组 0 层 ⇒ **所有正处在冷却里的 oGCD（观测层数也是 0）一次都写不进状态**，保持 0 层 + `UnknownMs`。于是 `IsLegal` 认为那条 oGCD 永远不合法，`BardMechanics.cs:795` 的 `ChargeRestored` 又因 `IsKnown` 为假而 `continue`（不产生事件）⇒ 方案的时间轴上没有这些 oGCD 的就绪时刻。判据补上"本帧尚未观测过"后：`zero+unknown` 的组观测 **506 → 195**（覆盖组 16 → 5）、**已知到期时刻的观测 10 → 307**。永久回归 `PlannerCoverageTests.TheProjectionFillsRecastGroupsThatAreStillRecharging`，变异复现 `known=10`。**但覆盖率一分没动（22 → 21）**——"方案看见 oGCD 冷却"不等于"方案会把 oGCD 插进槽位"：全 `src/AEAssist.ACR.Shared/Planning` 里 `Weave` 只出现在 `PlanIntentToken.cs` 的三处路由枚举与注释，`PlannerState`/`PlanAction` 上**没有插槽窗口、没有 `CanWeave`、没有 oGCD 预算**，奖励里也没有"插槽被浪费"的罚项，所以要关这条缺口仍得先给状态加插槽。三条已排除的假设：没方案（`adopted == attempts`、`empty == 0`）、首步是未来推进步（`advance->` 全场 1 次）、GCD 没好（`gcdReadyAtMiss == 0`）。**另记一次我自己的误读**：初版把 880 次组观测里 870 次 `Unknown` 全算成缺陷，实际其中 364 次是"满层且未知"（正常），必须先按层数分流（见 `negative-results.md` §42）。**第十遍（2026-11-01）把 oGCD 那一半的"覆盖率缺口"整体推翻——那是分母造出来的。** 此前一律用 `CanSubmitOgcd` 的上升沿数"机会"（60 秒 39–41 个），与方案出手数（18–25）一比得出"四成机会被浪费"。逐窗口对齐后：**39 个窗口里只有 18 个在本步开始时真的有伤害型 oGCD 可用**（110 / 117 / 3558 / 3562 / 7404 / 36975 / 36976 / 36977），而方案恰好在 **18** 个窗口里交出意图——**39 / 39 逐窗口一致，零例外**。`CanSubmitOgcd` 只说明"机制上允许提交一发 oGCD"，不说明"这一发存在"；真实可插密度由复唱决定（九天 15 秒、碎心 60 秒、失血箭族 15 秒三层充能、完美音调要诗心），60 秒凑不出 39 发。永久回归 `PlannerCoverageTests.EveryOgcdWindowWithAReadyShotGetsOne` 钉**对应关系**（有东西可插却没出手、或没东西可插却出手，都算违例），变异（"可用"集合扩到非伤害型 oGCD）⇒ `Expected: 0 / Actual: 21`。⇒ **oGCD 覆盖率这一半不再是待办**；仍未覆盖的是"这 18 个窗口里交的是不是最优那一发"——那是估值问题，不是覆盖问题。**第十一遍（2026-11-01）：把"估值问题"这一半也量了，查出一个让最佳优先从未生效的真缺陷。** `BardPlannerBridge` 的状态估值直接链到 `BardRewardModel.TerminalValue`，而它**只对"战斗结束 / 过 `CombatEndMs` / 死亡"返回 0，其余一律 `NaN`**；于是 `PlanDeadlineSearch` 每条动作边的排序分都是 `NaN`，前沿堆把 `NaN` 排在最后 ⇒ **搜索实际只剩下贪婪播种那一条轨迹**（逐项读数：34 071 次估值调用、34 071 次 `NaN`、`ComparisonUsedEstimate=False`）。方案形状是最硬的证据：冷起点交出 `3562,0,3558,0,16495,0,36975,...`——**一条 DoT 都没有**；唱了放浪神后退化成一串铁颚 ×18（ledger 6 655 → 3 093）。修法是"能读就读、读不到退回可读的那部分"：`V` 为 `NaN` 时用 `BardRewardModel.HorizonScore`（只结算已挂 DoT 的剩余跳数，**不猜未做的决策**，是下界不是 `V`）。A/B：cold `6655 → 7480`（DoT 0 → 12）、sung `3093 → 5965`；60 秒生产跑道 DoT 威力 **0 → 750**、`ogcdPlan` 21 → 23。永久回归 `PlannerCoverageTests.TheSearchHeuristicReadsAFiniteValueOnARealStart`（该文件 7 → 8 条），变异（改回 `return terminal;`）⇒ 单条红 `finite=0 of 600`。**歌仍然不被方案选中**：`TransitionReward` 对歌恒返回 0（`potency=0`、不挂 DoT），放浪神那 2 % 暴击率折成期望只有 `1.0078`，**而它开出来的东西在估值里没有任何项**：探针实测唱歌后逐 3 000 ms 推进到 45 000 ms，诗心判定确实发生了 **14 次**（`GlobalProcTicks=14`、`SoulVoice` 0 → **55**、第一次授予在 6 000 ms），但 `PassiveValueOver` / `HorizonScore` **只结算"已挂上的 DoT 跳数"**，诗心与灵魂之声是存量资源——它们只有在后续被绝峰箭花掉时才变成收益，而那属于契约点名不许猜的"还没做的决策"。⇒ 歌的价值全靠前视，而前视在 800 µs 预算下看不见。这一条仍由旧的 `Select` 承担，与第八遍"不能摘"同源。见 `negative-results.md` §44。**永久回归 `test/AEAssist4.Planner.Tests/Jobs/Bard/BardSongValuationTests.cs`（2 条）钉住上面这两件事**：机制在跑（`GlobalProcTicks == 14`、`SoulVoice > 0`）与估值看不见（两状态走到同一时刻后 `HorizonScore` / `PassiveValueOver` 逐位相等、`TerminalValue` 仍 `NaN`）；两条变异分别红在 `Expected: 14 / Actual: 0` 与 `Expected: 0 / Actual: 55`。若哪天要让歌被方案选中，得先让"资源换伤害"进奖励，不是去调机制。见 `negative-results.md` §45。
- [x] **本轮唯一那条回归已修掉**（第 47 轮）：`AiBardCombatRunTests` 的 DoT 门 `dot >= 1_500` 曾在本树 **3 / 250** 失败（干净基线 0 / 270，形态恒为 `dot=1360`）。**根因不是预算分配，是 DoT 的定价只结算了 2/3**：`GeneratedFacts.DotDurationMs = 45_000`，而 `EventHorizonMs = 12 × 2_500 = 30_000`，`PassiveValueOver`/`HorizonScore` 只算区间内的跳数 ⇒ 搜索眼里一条 DoT 只值它 45 秒里的 30 秒，而瞬发 GCD 全额进账。把视界补满（12 → **18 个 GCD 周期 = 45 000 ms**，`PlanMaxDepth` 同步 `2×12×3` → `2×18×3`）后：`potency=22 150 / dot=1 705`（原 21 555 / 1 360），`AiBardCombatRunTests` **0 / 210**，`PlannerCoverageTests` 5/0、`SimulatorBardScenarioTests` 7/0、基准 exit 0、fidelity 三场逐位未变。已排除的假设：四层定价（全摘仍 3/40）、节点数（p50 都是 11）、加预算（800 → 4 000 µs 反而 34/40 红）、装回 250 ms 节流（0/190 但会让 `gcdFromPlan` 回到 0、整条 MPC 架空）。**教训：接受一条已知回归之前，先分清它是"不可避免的取舍"还是"还没找到的缺陷"——当时三条理由都对，只是漏了第三个选项"让被定价的对象本身完整"。** 细节见 `docs/ai-acr/negative-results.md` 第 37 节。**再补一句边界**：视界取 18 个周期是**有原则**的停点（恰等于 `DotDurationMs / GcdSlotMs`，"不短于一条 DoT"），不是"越多越好"的折中——19/20/21/22/24/26/30/48 个周期都扫过，18 之后的收益全部落在 1 755–1 780 这一档，而 22–30 的总威力反而回落到 22 125（视界越长、单节点越贵，看得远被算得糊抵掉一部分）。**别再把这条往上调。**
- [x] **`--ai-run` 的六阶段现在是真的通过了**（第 50 轮）：此前它红在阶段 ②/③，归因记在 §8.8 与 `negative-results.md` §35。A/B 证明根因与上面那条回归**完全相同**——视界只给 DoT 算三分之二。12 格视界下 **10/10 失败**（阶段 ②，`DoT 威力 1095 / 1190 / 1330 / 1370`），18 格视界下 **0/15**（空载）+ **0/8**（6 个忙等进程）。`MinDotPotency = 1_500` **没有动**。**教训补一条**：§8.8 当时用"干净 HEAD 上也红"结案，但"基线也红"只证明*不是本轮引入的*，不证明*与我已知的缺口无关*——那条红本来就是待修缺陷的另一个症状。
- [ ] 正式随机搜索的**在线**分支概率加权（§8 第 3 条）。**2026-10-31 只关掉了一半**（见 §8.1）：`IPlanRandomSource` / `ScenarioRandomSource` / `PlanRandomPolicy.Scenario` / `PlanScenarioEnsemble` / `PlanTeacher.LabelScenarios` / `train-model --scenarios` 已落地并通过 14 条新回归（概率和为 1、手算期望、世界未来不可见、`null` 逐位等价、种子真的进内核）。**不勾的理由剩两条**：① 生产每帧 800 µs 的 `PlanDeadlineSearch` 仍走求积；③ **`--scenarios 8` 与 `--scenarios 0` 的 `bundleHash` 逐位相同**——能进训练集的 18 条样本全落在 `MinimalVerifiable` / `BasicMechanics`，那两个阶段一条随机接缝都没有，所以这条口径今天对产物零影响（逐阶段读数见 §8.1）。接缝有了不等于欠账还了。（② 已于 2026-10-31 关掉：N=4…512 的收敛曲线与标准误判据见 §8.1「N 的收敛曲线」。）**2026-11-01 补：第 ① 条的理由从"跑不起"升级为三条实测阻塞**——最省可行配置是整帧预算的 12 倍、压回真实预算连一条可行轨迹都没有、两条路的估值函数不同（详见 §8.1「仍然欠着的」与 `docs/ai-acr/negative-results.md` §40）。
- [ ] 认证冻结世界后的正式标签、训练、评估和发布门；不由本页代为宣称完成。
  > **2026-11-01 补记（§57）：`critical-mapping` 的 `Missing` 里 63 / 84 / 81 % 不是"世界漏打"，是两种粒度相减。**
  > 日志侧每个 `damage` 事件一条，而 FFLogs 对 AoE 能力**按目标各记一条**（同 `packetID`、不同 `targetID`）；
  > 世界侧一次 `TryUseAction` 结算一条、重放又是单目标。按 `(guid, packetID)` 归并成"发动次数"后：
  > lindwurm 5 407 → 5 249（2.92 %，解释 250 里的 158）、m1s 7 517 → 6 935（7.74 %，解释 690 里的 582）、
  > m2s 8 094 → 6 668（17.62 %，解释 1 757 里的 1 426）。
  > **2026-11-01 后续（§58）：当节写的"三条修法都不低代价"是错的，第 ① 条已落地。** `FidelityLogDamage`
  > 加 `PacketId`，`MatchDamage` 在进分母之前把同包号的多行折成一次发动（时刻取最早那条；**包号为 0 的
  > 行不折叠**），命中数另记 `DamageMatch.TargetHits` 并写进报告 detail。读数：`critical-mapping`
  > **95.10 / 95.42 / 92.73 %**（原 95.1 / 90.8 / 78.3），三个分母的差正好是上面那 158 / 582 / 1 426。
  > **判据没变**（仍是 `Missing == 0`），**门的读数逐位未变**（84.4 / 90.2 / 74.6 %，三场 `gate=pass`）。
> （2026-11-01 的 §59 之后，m2s 那一格变成 70.4 %、阈值随之 0.684——那是第二 boss 落点默认开的机械后果，
> 与本节这次改动无关。§60 之后三场是 **92.9 / 90.2 / 75.8 %**，阈值一个都没动。）
  > 回归 `OneAoEPacketCountsAsOneExecutionAndItsExtraTargetsAreReportedApart` 与
  > `RowsWithoutAPacketIdAreNeverFoldedTogether`；两道包号守卫各自单独摘掉都不红（与 §46 的"两层守卫"同形）。
  > 教训：**"这条修法不便宜"要先验价**——当时把"要改分母"和"要改门槛"混成了一件（门槛是从实测机械
  > 推导的，见 §52）。
  > **2026-11-01 再补（§61）：`cast-precision` 的塌陷是排除表只罚一侧，已修。**
  > `MeasureStrictCasts` 把日志里 `target: none` 的施法放进排除表——排除表不进 `logTotal`，
  > 但世界侧对同一发照样提交、照样进 `worldTotal`（`DirectWorldReplay` 的目标由动作决定，
  > 与日志记没记 target 无关）⇒ 同一件事被记两次：日志侧赦免、世界侧扣分。
  > 实测 lindwurm 20 份 parse 共 **361 条** `target: none`（全是 `118` / `25 785` / `7 405` / `7 408`
  > 这几个自身 buff 加少量 `7409`），世界侧能配上 **346 条**。
  > 读数：`cast-recall` 5 345/5 582 → **5 691/5 943 = 95.76 %**（**一分不涨，分母反而更全**）、
  > `cast-precision` 5 345/5 896 = 90.65 % → **5 691/5 896 = 96.52 %**；m1s / m2s 逐位未变，
  > 三场 `gate=pass`，判据一个字没动（仍 99 %）。
  > 改法：`target: none` 不进排除表，改用**世界同一条规则**补目标（敌人→`TargetIdFor(hostile)`、
  > 非敌对→队友）。风险方向保守——若某发敌对动作的 `none` 其实打在 boss2 / add 上，它会落主目标、
  > 配不上、留在残差里，不会白涨分。
  > 回归 `ACastWithNoLoggedTargetStaysInBothDenominators`；变异（把 `none` 重新 `continue` 掉）
  > ⇒ `Expected: 3 / Actual: 2` 单条红。见 `negative-results.md` §61。
  > 教训：**排除表必须两侧同时排除**，否则它一边赦免日志、一边继续惩罚世界，而读数看起来只是"世界多打"。

  > **2026-11-01 追加（§62）：`cast-recall` 那 956 条残差里 689 条与 `cast-precision` 是同一件事。**
  > 分类：`hasAny=False = 0`（没有一条是"世界根本没试过"）、267 条有同键**失败**尝试（真缺口：
  > `当前不就绪` 220 / `前提不满足` 60 / `目标已死亡或不可选中` 21 / `skipped` 17）、
  > **689 条有同键且被接受的尝试**——世界确实打了这一发。
  > 那 689 条的共同形状：同键、`RecordedAtMs`（= 日志行的 `row.T`）与日志事件差 **0 ms**、
  > `SubmittedAtMs` 与日志事件差 **> 100 ms**。按 `SubmittedAtMs − RecordedAtMs` 分桶
  > （21 080 条被接受的）：`=0` 14 199（67.4 %）、`1–100` 6 192（29.4 %）、`> 100` **689（3.3 %）**
  > ——**与 `unmatchedWorld` 的 689 完全同一个数**。⇒ 一条物理事件在两侧各记一次残差。
  > 把锚点换成 `RecordedAtMs` 会让 recall 98.75 % / precision 100.00 %，**但那是同义反复**
  > （`RecordedAtMs` 就是 `row.T`，重放逐行按 `row.T` 调 `TryUseAction`），测的不再是
  > "世界复现得准不准"。**故意不改，理由记在 `negative-results.md` §62。**
  > 真问题 689 条揭示的是**重放时序保真**：这些提交比日志晚 100–500 ms，724 条走过重排队
  > （101–300 ms 占 668 条）。要修得先答"那 100–300 ms 是 GCD/复唱真没好（日志那一发是提前排队），
  > 还是重放的等待策略太粗"——前者意味着匹配器需要"同一事件被推迟"这个新语义，**是设计决定**。
  > **§63 后续（2026-11-01）**：这个"设计决定"已经量清，答案是"两者都有、以前者为主"。
  > `A count = 0`（世界时钟从不越过日志行）排除了时钟越走越偏；`L` 的 736 条
  > "已接受且推迟 > 100 ms"**全部** `queued>0` 且 `late == queued` ⇒ 推迟 100 % 由重排队产生。
  > 按分量拆（`Q`）：GCD 侧 6280 条等 GCD 归零是本职；oGCD 侧 553 条（`queued>100`）
  > 里 **动画锁 341 / 自身复唱 212**，`IsReady` 不看 GCD 剩余，所以 oGCD 被拒只有这两个来源。
  > 边界成因：`DefaultAnimationLockMs = 600f`，而日志里 oGCD 与前一条动作的间隔落在
  > `[595,700]` 的有 **581 条**（reference-102 的 3585 条里），毫秒级记录误差足以把一部分
  > 推到重排队。另一头 `3558`/`3562` 的复唱间隔短于声明值的缺口是**常量 20–45 ms**
  > （不随 15 s / 60 s 缩放）⇒ 记录误差，世界复唱表没有错。
  > **仍然不改**：换锚点同义反复（§62 已量）、放宽锁会让 m1s 掉 2.2 个点（§19.3 已量）、
  > 把 600 改成 580 是伪造匹配。要修得先解决重放器时序模型（提交时不推进世界时钟）。
  > 完整读数与三条可复用见 `negative-results.md` §63。

§64 后续（2026-11-01，DoT 断档的最后一环）

`dot-windows-main-target` 在 §60 之后还剩 29 个 lindwurm 窗口，全是 shortfall。追到根因是
`DirectWorldReplay` 的重排队等待量 `wait = max(剩余 GCD, 自己的复唱)` **不含动画锁**：

```
rejworld id=3560 t=107915 world=107915 gcd=0 cd=0 lock=197 locked=False casting=0 wait=0
```

GCD 与复唱都读 0、只有锁挡着时 `wait` 是 0，`wait is > 0 and <= 500` 不成立 ⇒ 这一发一次重试都没有。
`3560`（Iron Jaws）的两条 DoT 是 `RefreshOnly`，丢一发就等于那两条到期后再也续不上：boss=24 的
`107 915` 一次直接让 DoT 在 `110 519` 到期后整场消失，此后 6 发 Iron Jaws 全部空转。

修法只补「`wait` 本来就是 0」的情形（不把锁并进 `Max`，否则 GCD 取整剩 1–3 ms 的那 140 次会把后面
每一条都往后拖），范围按代价收在 DoT 施法（`AppliesDot` 直接扫技能表，不抄 id）：

| 方案 | lindwurm cast / dot | m1s cast / dot | m2s cast / dot |
|---|---|---|---|
| 基线（§60 之后） | 95.76 / 92.93 | 97.00 / 90.19 | 93.81 / 75.82 |
| **限 DoT 施法，`wait <= 0` 才补** | **95.12 / 100.00** | **96.89 / 92.08** | **93.02 / 83.57** |
| 不限动作，`wait <= 0` 才补 | 94.5 / 96.6 | 95.7 / 92.1 | 90.5 / 83.6 |
| GCD 一律把锁并进 `Max` | 93.8 / 100.0 | 95.1 / 95.8 | 89.4 / 83.6 |

后两行的 DoT 与第二行逐位相同、cast 更低 ⇒ 多推的那几次只有代价。

回归 `DirectWorldReplayTests.ADotCastBlockedOnlyByTheAnimationLockIsRetriedAndAPlainGcdIsNot`
（`gcdDurationMs = 400`、锁 600 ms、两发都记在 1 500 ms）**同时钉住反面**：同一形状的普通 GCD
`QueuedMs == 0` 且不被接受。只测"DoT 会重试"的话，把守卫改成"所有 GCD 都补"照样通过——而那正是
第四行那个更差的方案。变异（`if (false && …)`）⇒ `动作 7406 当前不就绪` 单条红，恢复后 189 / 0。

三条可复用：「判定里算它、等待量里不算它」是同一件事被记两次的经典形状；修法的作用域按**代价**划
（DoT 丢一发是整场断档、普通 GCD 丢一发只是少一发），不按表达式的整齐划；反面断言是让"更宽松的
修法"无法蒙混过关的唯一手段。

全门禁绿：`BardAI.Fidelity` 189 / 0、`Planner.Tests` 797 / 0、`CombatRoutine.Tests` 1576 / Failed 2
（只剩既存 P5 两条）、五条 DocsNets 4/3/5/3/2、基准 `all 14 profiles within the gate`、
`--ai-run` exit 0、fidelity 三场 `gate pass`。

## §65 后续（2026-11-01）

`dot` 剩下的失败（m1s 22 条、m2s 70 条，全是 `coverage-excess`）已量清，结论是**重放结构表达不了**：

- 那 13 秒空档不是"日志少了跳"：m2s 21 份缓存里诗人 DoT 跳共 9 420 条，落在**该目标自己**
  `targetable=0` 区间的只有 **3 条（0.03 %）**；相邻跳间隔 > 6 秒的空档 426 个，其中 **309 个
  （72.5 %）** 空档里有"该 actor 单独离场"。日志是双 boss 交替在场，诗人一直在打还站着的那个。
- `FightSchedule` 只有全局 `segments`（语义是"整段战斗的敌人一律选不中"），逐 actor 的生命周期在
  `TimelineSchedule.Targets`，而重放用的 `TrainingWorld.Entities` 铺的全是**静态实体**、一个时间轴
  目标都没有；世界只有"主目标 / 第二 boss / 小怪格"三档，没有"两个 boss 轮流当主目标"这个概念。
- 两条捷径都不成立：写进全局 `segments` 会让另一个 boss 一起哑（§22 已量：给 m1s 补一段全局
  `untargetable` 让 `cast` 掉 538 发、`dot` 一分不涨）；按 parse 喂"主目标离场区间"等于让世界在
  这一件事上抄日志答案（§48 拒绝排除表的同一条理由）。

⇒ 与 §21 / §60 / §39 同一处卡点：**重放是单主目标结构、日志是双 boss 交替**。要修得先让重放支持
多目标时间轴，会同时改掉 `cast` 与 `critical-mapping` 的全部读数，不是本轮范围。完整读数见
`docs/ai-acr/negative-results.md` §65。

⇒ 据此交付清单里 **WP-Replay 那一行已勾**（2026-11-01）：§5.2 七条里 1/2/3/7 已闭合、4/5 实测证伪并撤回、
6 的实现缺陷那一半已由 §59 / §60 / §64 闭合，剩下的一半（"日志里某个 actor 单独离场"）按本节登记为
重放结构表达不了；§5.3 五组回归已齐。判据口径（`dot-all-targets` 要不要进 `config/fidelity-thresholds.json`）
已由 `docs/contracts/brd-fidelity-v1.md` 裁定为**不进门**，理由与"认证门不并进 gate"那条原则正交：
它读的是同一批窗口换一个分母，进门不会让任何一场更严。

## §66 后续（2026-11-01）：`buff` 的止边补上第二类证据

`buff-battle-voice` 与 `key-buffs-beyond-141` 在 m2s 同时 FAIL（89.8 % 与 94.4 %），
两格共用同一个匹配器 `MatchAnchoredBuffIntervals`，所以那不是两个缺口。

探针逐条打印没配上的区间，看到世界区间起点与施加 cast **逐毫秒相同**（`d0 = 0`），
止边却差 535 ms——正好是这一发的动画锁。已配上的那批里，`we − remove` 呈**双峰**：
一类约 `−600 ms`（世界末端跟着 `applybuff` 走，比时长正好抵掉常量），一类恰为 `0`
（世界末端落在 `removebuff` 上，比时长反而差一个动画锁）。**此前只认第一类。**

改法只动止边：时长差与绝对时刻差取更近的那一个，两个都受 `BuffWindowMs = 300` 约束；
起边一个字没动（仍只认 `cast` 锚点 ±300 ms）。A/B 关掉新证据后 m2s 的 141 回到 88/98、
lindwurm 回到 73/76 ⇒ 修的是真缺陷，不是放宽。

读数：

| 项 | lindwurm | m1s | m2s |
|---|---|---|---|
| `buff-battle-voice` | 73/76 → **76/76 = 100 %** | 95/100 → **100/100 = 100 %** | 88/98 → **98/98 = 100 %** |
| `key-buffs-beyond-141` | 1 124/1 162 → **1 129/1 162 = 97.1 %** | 1 560/1 611 → **1 572/1 611 = 97.6 %** | 1 494/1 583（FAIL）→ **1 516/1 583 = 95.8 %（PASS）** |

`cast` 与 `dot` 的全部读数**逐位未变**；`config/fidelity-thresholds.json` 一个字未改。
回归 `AWorldIntervalThatEndsWhenTheLogRemovesTheBuffAlsoMatches`（`test/AEAssist4.BardAI.Fidelity/FidelityGateTests.cs`），
变异把 `endAbsolute < endDelta` 改成 `false && …` ⇒ 单条红。
完整读数与三条可复用教训见 `docs/ai-acr/negative-results.md` §66。

⇒ 认证表的八项里现在**只剩 `cast-recall` / `cast-precision` / `critical-mapping` 三格仍 FAIL**，
`dot` 与 `buff` 五格是 PASS / FAIL 各按副本（lindwurm 的 `dot` 已满格）。判据一个字没动。
