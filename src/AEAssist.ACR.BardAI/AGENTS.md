# AEAssist.ACR.BardAI — 模型臂默认的诗人包

产物 `Output/ACR/AEAssist.ACR.BardAI/AEAssist.ACR.BardAI.dll`；`RotationId = "ai.bard"`，100 级。最多 2 个 `focus` 目标（对称、只互相续 DoT），>2 时主目标 + AoE；快死目标不刷，DoT 黑名单按时间轴 `data_id` 屏蔽；支持死亡恢复；不做移动与低等级链。见 [`docs/ai-acr/README.md`](../../docs/ai-acr/README.md)。

## 目录

- `Ai/Runtime/` — 一帧事实、跨帧记忆、恢复、执行与编排。
- `Ai/Decision/` — 候选判据、双焦点仲裁、评分器之后的安全层、开关枚举。
- `Ai/Search/` — 束搜索、rollout、oGCD 集合与搜索请求；rollout 的逐动作表是定长内联数组（`ActionFloatTable` / `ActionByteTable`，`[InlineArray]`），复制不分配。
- `Ai/Valuation/` — 职业数据、伤害 / DoT / 歌 / 窗估值、参数集、D3 影子价格与 D4 续期价值。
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
- 目标：当前 + 最多两个 `focus` 的 `BardTarget`，每目标两条 DoT；寿命由 `TargetLifeEstimator` 估，DoT 定价按 `min(15, floor(寿命/3s))` 剪；两个焦点各跑一次搜索，次焦点只取 DoT 首格且须高于当前目标首格；选中目标写 `BardSequenceDecision.Target`，执行用显式 ObjectId。
- 死亡/复活：`BardRecoveryController` 识别 `IsDead` 边沿，按死前 `BardBurstPhase` 记 `BardDeathSnapshot`，死亡清空计划与搜索缓存；`BurstJustOpened` 压到下一周期，复活 10 秒内不重上已有 DoT，歌重起、资源从 0 重建。

## 基因组

基因组是 `BardTuning` 的 10 维：`BardPolicy.Create(float[])` 只接受 10 维，生产传 `BardTuning.Prior`；旧 388 维布局的解码已删除（X1），其它长度一律抛。

- 10 维全部接进决策：θ → `ObjectiveDamage` / `WindowScore`；`DotRefreshRatio` / `ApexHoldForWindowMs` / `PitchPerfectSlackMs` → 三道资格门；`WindowGateLeadMs` / `WindowDeadZone` → `BardWindowPlanner`；两个溢出价 → `BardRollout`；`OgcdSetBranches` → `CollectOgcdOptions`；`DotRefreshWindowMs` 只经 `BardValuation.FromTuning` 夹取后存进 `BardValuation`——X2 删除意图标签后包内没有决策读数再读它（基因组槽位保留，X4 处理）。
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
- `Ai/Runtime/BardPolicyOptions.cs` — 策略装配的唯一入口（`BardPolicy.Create` 收的纯值，初值即出厂行为）：束深 / 束宽 / `OgcdPerSlot` / `GcdBranches` 四个结构整数（D6，默认 8/8/2/6）+ 开窗 / 歌轴 / 安全冗余 / D3 价格 / D4 价值。
- `Ai/Runtime/BardDecisionLoop.cs` — 搜索 / 选招 / 开窗；每帧一次的刷新与搜索缓存。
- `Ai/Search/BardSequenceSearch.cs` — 束搜索核心：`Decide(in BardSearchRequest)`、`Expand`、`CollectGcdCandidates`；四个结构整数从 `BardSearchSettings` 进（束深 / 束宽 / `OgcdPerSlot` / `GcdBranches`，默认 = 出厂常量；诊断面 `LastOgcdPerSlot` / `LastGcdBranches`）；叶子 `Damage + TerminalStock`（`Prices` 非 null 时再加 D3 的 `Σ price·x − gcdOpportunity × 已用 GCD 槽`；`Utility` 非 null 时换成 `Damage + V(s)`，`model = advantage` 时是 `Damage + max_a Q(s_leaf, a)`，且第一槽 GCD 由决策帧的 `argmax_a Q(s,a)` 钉死）。
- `Ai/Valuation/BardSequenceValuation.cs` — 定价与候选资格（纯函数）：单发/团辅定价、`TerminalStock`、`LeafScore`。
- `Ai/Valuation/BardPrices.cs` — D3 影子价格（`brd-prices-v1` 五系数）与叶子增量 `LeafAdjustment`；经 `BardPolicyOptions.Prices` opt-in，默认 `null` = 没有价格层。
- `Ai/Valuation/BardUtility.cs` / `BardUtilityFeatures.cs` / `BardUtilityActionFeatures.cs` — D4 续期价值（`brd-utility-v1`）：`BardUtilityModel.State` = 44 个状态特征的 `V(s)`（第一轮，`utilityHash` 逐字不变），`BardUtilityModel.Advantage` = 44 + 21 个动作特征的 `Q(s,a)`（第二轮，叶子 `Damage + max_a Q(s_leaf, a)`）；特征面与事实哈希；经 `BardPolicyOptions.Utility` opt-in，默认 `null` = 没有价值层（叶子逐位不变）。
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
