# AEAssist4.Simulation — 模拟战斗世界

纯库：唯一持有可变战斗状态的地方。时间由虚拟时钟推进，帧按 `ICombatFrameSnapshotSource` 回填，动作机制按 `IMemApiAction` 回答。引用 Core 与 Contracts；Dalamud/Lumina 仅以 `Private=false` 提供对象层形状，无 `OutputPath`。职业事实（GCD / 歌 / DoT / 威力）读 `Shared/BardJobFacts.cs`——与发布包链接同一份源码（W9 第二期）。

## 目录结构

- `Shared/` — 从 `src/AEAssist.ACR.Shared/` 链接进来的共用源码（`BardJobFacts.cs`）：职业事实的唯一源，与发布包同源；不引入程序集引用。

- `Profiles/` — 机制 profile 的契约类型与 JSON（`MechanicsProfileManifest` / `MechanicsProfileHash` / `MechanicsEvidence` / `MechanicsUnresolved` / `ProfileNotCalibratedException`）；不进世界、不改机制数值。
- `Schedules/` — boss 时间轴的契约与数据（`FightScheduleFile` + 一个 boss 一份 JSON），由宿主调 `FightSchedules.LoadDirectory` 注册进 `Resolve`。
- 直属类型：
  - 世界与时基：`SimulatedCombatWorld`（`sealed partial`，按职责分文件 `Time` / `Setup` / `SpecTable` / `FixedTable` / `Gauge` / `Effects` / `Submission` / `Action` / `Recast` / `Damage` / `Frame` / `ObjectFacts` / `Schedule` / `Party` + 状态与共用值 `cs`）、`VirtualClock`、`SimEntity`、`SimulatedPlayer`、`StatusRuntime`
  - 技能表：`SimulatedActionSpec`、`SimulatedActionSpecs`、`SimulatedActionKind`、`SimulatedSkillCondition`、`SimulatedConditionKind`
  - 量谱：`JobGaugeModel`、`BardGaugeModel`、`BardGaugeEffects`、`GaugeTimeScope`、`SimulatedGaugeField`、`SimulatedGaugeFieldId`、`SimulatedGaugeEffect`、`SimulatedGaugeEffectKind`、`SimulatedGaugeRule`、`SimulatedGaugeRegistry`
  - 状态与 proc：`SimulatedAppliedStatus`、`SimulatedStatusSide`、`SimulatedProcScript`、`SimulatedProcKind`、`SimulatedProcSampler`、`SimulatedProcSource`、`DiagnosticStatusEvent`（B6 只读状态时间线的事件）、`DiagnosticStatusChange`
  - 伤害与威力：`SimulatedCombatStats`、`SimulatedHitRates`、`SimulatedRateModifier`、`SimulatedDamageModifier`、`SimulatedDamageSide`、`SimulatedPotencyScaling`、`SimulatedPotencyTier`、`SimulatedLinearPotencyScaling`、`SimulatedHitScaling`、`SimulatedHitTier`
  - 队伍与时间轴：`SimulatedPartySpec`、`FightSchedule`、`FightSegment`、`FightWindow`、`FightSchedules`、`WorldTimelineTarget`
  - 对象层：`WorldObjects`、`WorldObjectReader`、`WorldObjectFacts`、`WorldGameObject`、`WorldCharacter`、`WorldPlayerCharacter`、`WorldBattleChara`、`WorldPartyMember`、`WorldCustomizeData`

## 推进与时间

- `Advance` 是唯一演化入口，顺序固定：时钟/倒计时 → 队伍 → 时间轴窗口与目标生命周期 → 复唱 → 动画锁 → 咏唱 → 状态 → 目标消失收尾 → 量谱 → 道具复唱（`SimulatedCombatWorld.Time.cs`）。读时不补算。
- `CombatElapsedMs` 只在 `IsInCombat` 时累加，锚"战斗开始"；倒计时归零后停在 0。帧里的 `EncounterSnapshot.CombatElapsedMs` 在没有 schedule 时保持 setup 静态值（零回退），装上 schedule 后 = 本场推进（t=0 是战斗开始，不叠 setup 的静态起点）。
- 不读墙钟、不并行；负 delta 抛。**随机数只许经 `SimulatedProcSampler` 取**（见下），别处一律不许掷骰。
- 世界只有一份时基（`Clock`），宿主用它替换 `IClock` 单例。

## 帧回填

- 回填零分配：`Span` + 预分配数组，不新建集合、不装箱、不拼字符串。
- `SourceLoss` 必须整体报不可用：`ReadPlayer()` null、`TryCopy*` false 且 `count = 0`、`CopyEvents` 报 `Unavailable`；不填乐观默认值。
- 帧分区与实时读取必须同一份读数（至少 `DataId` 与分类）；不一致时 `--combat-run` 的实体数会掉一个量级。
- 对象层是视图不是快照：只持 `(世界, objectId)`，现读，不缓存副本；没有的事实报默认值（`Address` 0 不是可用地址）；`StatusList` 明确抛。
- 未声明报"读不到"：`ResolvedId` null、等待为 `PositiveInfinity`，不用 0 顶替。

## 动作、提交与 ledger

- 技能表由环境在 setup 时声明（`SimulatedActionSpecs.BardDefaults`），场景改不动；表外动作一律不可用（就绪 false、两个"还要多久" `+∞`、提交返回带 id 的失败）。
- 两个 id：键是 `ActionId`；`CanonicalId` 表示等级替换，`ReplacementInto` 是多步替换边，都受升级形态上的 `ReplacementMinLevel` 门控（0 = 无条件）。
- 默认值：`GcdRecastMs = 2500`、`DefaultAnimationLockMs = 600`（`SimulatedActionSpec.cs:133`、`:163`）。
- 提交失败路径一律"一个字段都不改 + 带原因"，`LastFailureActionId`/`LastFailureReason` 供面板读。
- `Reset` 清声明、复唱（动作与道具）、状态、量谱、动画锁、咏唱、待投递事件、队伍与时间轴；只保留动作序号。
- 铺中间态（`PutOnRecast`/`PutItemOnRecast`）只在 setup 阶段：铺的是状态，事件与序号不动。

## 复唱

`Total` = 单次复唱 × 满层；用掉一层扣单次，不清零。"还要多久" = `max(0, 单次 − Elapsed)`；"再攒一层" = 满层 0，否则 `单次 − (Elapsed % 单次)`。每用掉一层按此刻动作速度重写 `PerChargeMs`/`TotalMs`，并先把 `Elapsed` 夹进新的总时长再扣这一发。

## 量谱与 proc

- 世界不持量谱状态：量谱在 `JobGaugeModel` 实例里；`CreateFor` 每次新建，共用实例会被 `Apply` 串场。
- 顺序固定：量谱效果 → 状态（含容量预检）→ 累积规则；判定只有一处 `ConditionMet`；钳位与数值在职业模型。
- **概率一律独立采样，不走确定性节拍**（R1.2 起）：诗心 80%（`BardGaugeFacts.ProcPermille = 800`）、鹰眼 35% / 重射与速射 20%（`SimulatedAppliedStatus.ProcPermille`）。采样一律经 `SimulatedProcSampler.Judge(seed, source, 绝对时刻, 序号, 分子, 分母)`：键是**(接缝, 绝对时刻, 序号)**——不是"第几次调用"，于是改推进粒度不改运气，多打一发别的技能也不改这一发的运气。seed 由世界持有（`ProcSeed`，`DeclareProcSeed` 可改）并作为参数传进量谱模型，模型不存 seed。声明 `SimulatedProcScript` 时对应接缝改由脚本判（诗心按第几首 × 第几次判定，鹰眼按全局武器技能提交序号），**脚本与采样互斥**。
- **一次提交里每条状态只裁决一次**：`TryUseAction` 在容量预检与施加两个循环之前先算好一张"这次给不给"的位图（`ProcAllows`），两处共用。分两次采样会抽到两个不同结果，而两条路都不会红。
- **`RefreshOnly` 有一格"刚到期"的宽限**（`RefreshOnlyGraceMs = 1_900`）：真机日志里 DoT 的起边比产生它的 `cast` 晚 1 241–1 332 ms（服务器结算），而世界从**施加那一刻**起算 45 秒，于是世界总比日志早到期；那一发 Iron Jaws 落进缝里就既不铺也不续，此后整场再无 DoT（实测 `fQrtxmF2LpcKJYPj-f4` 因此丢 138 秒）。所以 `AdvanceStatuses` 在移除时记下 `_expiredStatusIds` / `_expiredTargetObjectIds` / `_expiredAtMsBySlot`（`RecordExpiredStatus`），`ShouldApplyStatus` 在这条状态**刚刚到期**（距移除 ≤ 1 900 ms、同目标）时也判挂着。**这不能退回成"不看 `RefreshOnly`"**：这一格只在"真挂过并到期"时写，从没挂过的 DoT 仍判 false，`docs/ai-acr/negative-results.md` §29.5 的"白送两条 45 秒 DoT"不会回来。**也不能退回成只留一格**：1200 与 1201 由同一个技能同时施加、同一刻到期，在**同一趟** `AdvanceStatuses` 里先后移除，只留一格时后移除的覆盖先移除的——症状是"两条由同一技能施加、窗口数一模一样的 DoT（lindwurm 各 205）世界侧跳数差 20 %（1200 = 2384 / 1201 = 1955，`coverageShortfall` 9 vs 45）"。所以按 (目标, 状态) 去重追加。`B1aSemanticsTests.IronJawsStillRefreshesADotThatOnlyJustExpiredButNeverInventsOne` 钉两个方向，`BothDotsThatExpiredInTheSameStepAreStillRefreshable` 钉多格（`RecordExpiredStatus` 变异成只留一格 ⇒ 它单条红）。
- **诗心判定挂歌自己的 3 秒计时器**（起唱/换歌相位归零；45 s 歌 14 次，45.0 s 到期那次不判）；DoT 跳伤只结算伤害、不再给资源。
- DoT 快照在施加/刷新那一刻锁增伤倍率与暴击/直击率；跳伤走目标身上的全局 3 秒时钟，刷新不重置相位。

## 队伍与时间轴

- `SimulatedPartySpec`：队友 DPS = `DpsRatio × ReferencePlayerDps`，120 秒周期内 `[5s,30s)` ×2；玩家支援窗口 `[5s,25s)` ×1.15 只乘玩家伤害，不乘队友 ledger、不进威力账。
- 三份 ledger 分开：`PartyDamage`、`PartyBaseDamage`、`PartyBuffDamage`（训练只加增量）。
- `FightSchedule` 的四个标志正交：`Untargetable`（提交报目标不可用）、`Invulnerable`（无伤害事件）、`ActionLocked`、`PlayerDead`（清自身状态与量谱，不动复唱；复活只翻回 `IsDead`）。
- 累计 `ForcedIdleMs`（不可选中 + 锁行动 + 死亡）与 `InvulnerableMs`；复活边起 30 秒记 `PostResurrectionPotency`/`PostResurrectionGcds`。
- `Timeline.Targets` 由世界在 `Advance` 里落地：`spawnMs` 出现、`despawnMs` 消失；`targetable` 空 = 整个存活期可选中，否则只在该区间内可选中；全局 `Untargetable` 压在所有目标之上。目标消失会移除其全部状态并清掉当前目标；DoT 在消失点之前的跳仍结算，之后的跳不结算。
- `Timeline.Targets` 优先按 `dataId` 绑定场景已铺的实体，找不到才新建（object id 从 `0x40000000` 起）；`WorldTimelineTarget` 是只读投影，不是第二份状态。
- `Timeline.DotBlacklist` 按 `dataId` 在提交路径拒绝挂 DoT（`TargetResolutionFailed`），不是“靠估值压低”；自身 buff 与纯 debuff 不受影响。
- 同一时刻最多 2 个可选中 `focus`；世界在 `SetSchedule` 再校验一次（`TimelineSchedule` 也可以由代码直接构造）。两个 focus 对称，世界不做主/副切换。

## 明确不模拟

- 不做伤害公式、不把 ledger 伤害扣进 HP：血量只按场景声明的量增减；未声明血量的实体不吃伤害。
- 不模拟队友的真实技能与目标选择；队友只有一条 DPS 曲线。
- 不读 Dalamud 实现与游戏内存；射程按 `distance <= RangeYalms` 直比（射程 0 的自施技对敌人不判红，`TargetCompatibility` 必须照真机语义声明）。
- 静态数据不进世界；世界不出现具体职业的数值上界。

## 验证

```powershell
dotnet build test/AEAssist4.Simulation
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~Simulated"
```

改这里至少跑一次 `--bard-smoke`；日志里 `Framework update ... threw` 与 `OnUpdateFrame error` 都应为 0。
