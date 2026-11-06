# AEAssist.ACR.BardAI — 模型臂默认的诗人包

产物 `Output/ACR/AEAssist.ACR.BardAI/AEAssist.ACR.BardAI.dll`；`RotationId = "ai.bard"`，100 级。最多 2 个 `focus` 目标（对称、只互相续 DoT），>2 时主目标 + AoE；快死目标不刷，DoT 黑名单按时间轴 `data_id` 屏蔽；支持死亡恢复；不做移动与低等级链。见 [`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)。

## 目录

- `Ai/Runtime/` — 一帧事实、跨帧记忆、恢复、执行与编排。
- `Ai/Decision/` — 候选判据、双焦点仲裁、评分器之后的安全层、开关枚举。
- `Ai/Search/` — 束搜索、rollout、oGCD 集合与搜索请求；逐动作表使用 `[InlineArray]`，复制不分配。
- `Ai/Valuation/` — 职业数据、伤害 / DoT / 歌 / 窗估值、参数集。
- `Ai/Diagnostics/` — 只读诊断面与训练器接缝。
- `Greedy/` — L1 贪心执行层：精确即时收益（直伤 + DoT 差值）、候选生成、选择与并列规则。
- `Directive/` — L2 指挥层的二值位指令：组表、Fire / Release / Skip 判定与动作映射。
- `Learned/` — L2 的模型面：34 维特征（状态 + L1 每组 Gain 向量）与 10 头线性位策略、纯文本权重往返。
- `loc/` — `zh-CN.json` / `en.json`：两份键集合必须一致。

## 直属文件

- `BardModelBundleResource` — 嵌入的值模型产物与启动装载。
- `BardCandidatePriorResource` — 嵌入的候选级先验（`candidate-prior.json`）与启动装载；
  它给**动作**打分（只覆盖 oGCD 首步），与给**状态**估值的值模型是两条线。
- `DirectivePolicyResource` — 嵌入的 L2 位策略（`directive-policy.txt`）与启动装载；读不出来直接让装配失败，
  因为那等于指挥层整段消失。产物由 `two-layer-train --teacher=g1` 落盘。
- `BardAiPackageEntry` — 唯一 `IRoutinePackage`，持有 `BardControl`。
- `BardAiRotationEntry` — 唯一 rotation 组合入口（catalog / 起手 / lane resolver / 命令 / UI / `OnEnter`）。
- `BardAiSettings` — 控制面 typed schema：控件、热键、mutation、预设。
- `BardAiCommands` — 命名命令 `SuppressBurst` / `SuppressDot`。

## 运行时

默认：束搜索（8 槽 / 束宽 8）+ `WindowPlan.Auto` + `SongPlan.Auto`；排序只有模型评分器一条通道。

- `BardResolver.ResolveGcd` / `ResolveOgcd`（`BardPolicy` 一行转发）：每帧一次刷新，两条 lane 共享 `BardState` 与 `BardSequenceDecision`。
- 排序只读 `BardDamageModel.ObjectiveDamage`（纯伤害 + 团辅 θ）；唯一可训输入是 10 维 `BardTuning`；阈值 `score > 0`。
- 第一槽叠 `view.Ready` + `BardControl` 禁用判据，后续槽用 `BardRollout.CanUse`。
- 宿主每帧至多一次动作提交；每槽至多 2 发 oGCD（`OgcdPerSlot`，默认 2）；只有第一槽多分支；第二发由下一帧提交。
- `BardTimeline` = 机制窗口 + `FightEndMs`；时刻优先 `BardState.TimelineElapsedMs`。
- 投影：`BardPlannerBridge.Project` 起点为 `BardPlanningKernel.EmptyUnknown`，字段清单与来源见 [`docs/contracts/brd-projection-v1.md`](../../docs/contracts/brd-projection-v1.md) 与 `BardProjectionMatrix.Rows`。
- 目标：当前 + 最多两个 `focus`，寿命由 `TargetLifeEstimator` 估算，DoT 定价按 `min(15, floor(寿命/3s))` 剪枝；次焦点只取 DoT 首格且须高于当前目标首格。
- 死亡/复活：`BardRecoveryController` 识别死亡边沿，按死前相位重置与恢复，复活 10 秒内不重上已有 DoT，歌重起、资源重置。
- 首动作 token：`BardResolver.Refresh` 末尾从 `TryReadFirstIntent` 签发，版本每帧 +1；`ResolveGcd` 首动作为 oGCD 且对方能提交时让路。
- `Own` 选招与提交：`TryResolveFirstIntent` 命中时置 `NaN` 分数；命中后只登记 `PendingSubmission`，等待执行历史确认回执后才 `ConsumeFirstIntent`（交出不等于做到，见 `docs/ai-acr/decision-path.md`）。
- 执行历史时序：当帧执行历史看不到当帧提交，最早下一帧可见。
- 内核视界：桥给内核构造期视界为 `long.MaxValue`，在线终止由死亡 / `CombatEndMs` / 每次搜索显式视界决定。
- 生产 bridge 不模拟执行，`AdvanceThroughOneEvent` 只做投影与当帧搜索，不写回模拟推进状态。
- 每帧搜索与无节流：每个决策帧跑一次搜索，`PlanReplanTrigger` 只回答原因，不加重算间隔下限（见 `docs/ai-acr/negative-results.md` §31）；覆盖率读数必须数上升沿。
- 等待步规则：首步为未来推进时必须等待，不可穿过去找后续动作。
- 搜索视界：`EventHorizonMs = PlanFeatures.LookAheadMs`（15 格 / 37 500 ms），测试读 `EventHorizonMilliseconds`；`PlanMaxDepth` 同步为 `2 * 15 * 3`（90）。
- 有限估值保证：估值无效退回 `HorizonScore`，喂进比较器的估值必须有读出有限值的回归测试。
- 投影上锁：DoT 槽位经 `LockDotSnapshot` 拍倍率上锁，避免因解锁状态导致奖励求值丢弃。
- 段数与档位威力：奖励模型同时乘以段数（`HitsOf`）与档位威力（`PotencyOf`），且必须有消费者端断言覆盖。
- 候选域与容量：候选域跳过已被替换动作；`ActionUseCounters` 容量必须容得下全量动作。
- 约束重建：`BardConstraintSource.ContributeMerged` 原子替换，`Owns` 按精确来源四档判定，避免误删时间轴等生产者。
- 搜索口径：推进边结算跨过被动，动作边过 `IsLegal`；结果 `Score` 为重放 ledger 数，`EstimatedTotal` 参与比较。
- 模型产物：`PlanModelBundleLoader` 为唯一判定者，校验不写回构造器；嵌入资源名与 `ResourceName` 必须一致。

## 基因组

基因组为 `BardTuning` 的 10 维，`BardPolicy.Create(float[])` 仅接受 10 维，非 10 维一律抛异常：
- 9 维接进决策：θ → 伤害与窗分；倍率比/压窗/余量 → 三道资格门；提前量/死区 → 开窗规划；溢出价 → rollout；分支上限 → oGCD 枚举。
- `DotRefreshWindowMs` 无决策侧消费者（X4，见 `docs/ai-acr/open-gaps.md` 第 8 条），仅经 `FromTuning` 夹取存入 `BardValuation` 保留兼容。
- `FromWeights` / `ToWeights` 强制 10 维往返；全 0 按先验处理；字段与动作序号只追加、不重排。

## 约定

1. 包不读文件、不读时钟、不持有 frame；评测只用回调期帧。
2. `BardJobFacts` 为职业事实唯一源。
3. 一起改：`BardTuning` 顺序/校验、`BardAction` 序号（均 append-only）。
4. 设置读错抛 `SettingAccessException`；新增控件/热键必须补齐两份 loc。
5. 目录不参与命名空间（`AEAssist.ACR.BardAI.Ai` 统一命名空间）。

## 关键文件

- `Ai/Runtime/BardPolicy.cs` — 装配与转发：对外统一接口，转发至 `BardResolver`。
- `Ai/Runtime/BardPolicyOptions.cs` — 策略装配入口纯值结构。
- `Ai/Runtime/BardDecisionLoop.cs` — 搜索缓存、双焦点仲裁与开窗迟滞。
- `Ai/Search/BardSequenceSearch.cs` — 束搜索内核：`Decide`、候选生成与 rollout 展开。
- `Ai/Valuation/BardSequenceValuation.cs` — 搜索定价与候选资格纯函数。
- `Ai/Valuation/BardTuning.cs` — 唯一 10 维可训参数集。
- `Ai/Decision/BardSafetyPolicy.cs` — 安全层规则（用户设置驱动，不参与训练）。
- `Ai/Decision/BardTargetArbiter.cs` — 双焦点目标仲裁与首槽位图构造。
- `Ai/Diagnostics/BardDiagnostics.cs` — 只读诊断面与提交测量接缝。

## 验证

```powershell
dotnet build src/AEAssist.ACR.BardAI
dotnet build AEAssist4.sln -c Experimental
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research
```

参考：[`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)。
