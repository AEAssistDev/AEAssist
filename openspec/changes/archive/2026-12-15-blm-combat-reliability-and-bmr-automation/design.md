## Context

本变更基于国服 7.58 实战日志复盘与跨框架（`BossModReborn`）机制对照，分三个阶段解决黑魔法师 ACR 与宿主调度链路的可靠性问题（动机与问题清单见 [proposal.md](proposal.md)）。

系统架构硬约束（决定技术选型边界）：
1. **三层单向依赖**：`AEAssist4.CombatRoutine.Contracts` 为独立 ABI 程序集，零反向依赖；`AEAssist4.Jobs` 为纯职业事实库，不依赖 Core 或 Dalamud；`AEAssist4`（Core）协调调度、MemApi 适配、UI 与自动化；`acr/src/AEAssist.ACR.*` 通过 `ProjectReference`（`Private=false`）引用 `Contracts` 与 `Jobs`，不接触 Core 内部实现。
2. **稳态零分配与单线程约束**：宿主热路径及包侧回调必须维持稳态 `0 B/update` 托管堆分配（`CombatFrame` 结构体通过复用 `FrameView` 视图借用传入），且生产代码受 `AEAS0001`（源码禁中文字符串字面量）及 `AEAS0010`/`AEAS0011`（单线程约束）校验。
3. **单管线原子性**：唯一动作提交入口仍为 `CombatScheduler.Submit`（`CombatScheduler.cs:780-865`），所有新增断条保护、防抖窗口与自动化能力均作为既有管线的输入门控或宿主共通决策节点接入，不建立旁路执行队列。

## Goals / Non-Goals

**Goals:**
- **Phase 1**：零回退修复黑魔 P0/P1 实战缺陷（`Transpose` 回包宽限、UI1/UI2 出口与失目标防抖、oGCD 读条前瞻、无属性/战复/补雷/残血门控）、宿主 4 处基础缺陷（`MemApiDuty.IsOver()`、醒梦排除黑魔、LoS 与选敌节流联动、`ACR state:` 抑制可见性）及沉淀 `P-12 ~ P-15` 错题。
- **Phase 2**：补强宿主读条与窗口可靠性——`CastSettleHold` 移动断条防抖窗、`CancelCastOnDeadTarget` 与重复复活自动断条、`CastTracker` 断条归因、`AttemptLedger` 在途作废 attempt 早结案，以及按动作类别区分精确动画锁预算。
- **Phase 3**：扩展 `BossModRebornIpc` 与 `Contracts` 只读 `WorldHints`（零分配、ABI 兼容），使黑魔优先消费机制提示主动避开断条/停手，并按需接入宿主 `AutoCleanse` 与 `AutoAutos`。

**Non-Goals:**
- **严禁引入**：`AnimationLockTweak`、`RemoveCooldownDelay` 等修改原生发包间隔、绕过动画锁或压低冷却延迟的高敏改包机制。
- **严禁接管**：BMR 的角色自动移动、自动寻路、躲避 AoE 逻辑（`AIBehaviour`）。
- **不打破**：`CombatFrame` 主构造器签名及 `ICombatFrame` 的向后兼容（仅允许默认接口实现与 `init` 属性增量扩展）。

## Decisions

### 1. Phase 1 黑魔策略修复（`acr/src/AEAssist.ACR.BlackMageAI/BlackMagePolicy.cs`）
- **决策 1.1：`IsTransposeEffectPending` 切态回包宽限（P0-1）**
  - **现状问题**：`BlackMagePolicy.cs:106-114` 与 `1045-1047` 已对 `BlizzardIV`/`Freeze` 和 `Manafont` 建立了回包宽限（`_iceMpRestorePendingUntilMs` 与 `IsManafontEffectPending`），但 `Transpose` 在 `BlackMagePolicy.cs:290-292, 355-370, 486-490` 切火时缺乏同类宽限。次帧量谱仍短暂报告 `InUmbralIce` 时，`PickGcd` 会抢发 `HighFireII`、`Paradox` 或旧 `FireIII`。
  - **方案**：参照 `IsManafontEffectPending`（`BlackMagePolicy.cs:1045-1047`）读取 `Transpose` 的 `CooldownDurationMs - CooldownRemainingMs <= TransposeEffectGraceMs`（或由 `Observe` 记录刚提交 `Transpose` 的宽限窗口并在量谱转入 `InAstralFire` 时立即清零），在 `PickGcd` 的 `shouldAoETranspose`（`BlackMagePolicy.cs:355-366`）与单体/2 目标 `cleave2 && shouldAoETranspose`（`BlackMagePolicy.cs:486-490`）及 `Paradox` 判定前屏蔽旧冰态退化分支，仅在过渡完成后或切态失效后放行火态/常规循环。
  - **备选方案与取舍**：不采用无条件等待固定帧数（会导致 `Transpose` 未真正发出时卡死），而使用与服务器冷却起转绑定的有界宽限（约 `500–800ms`）并在量谱切换成功当帧提前解除。
- **决策 1.2：UI1/UI2 满心满蓝出口与战斗内失目标防抖（P0-2）**
  - **现状问题**：`iceReadyToLeave`（`BlackMagePolicy.cs:287-289`）要求 `UmbralIceStacks >= ElementStackCap`，而在 `!iceReadyToLeave` 分支（`BlackMagePolicy.cs:463-477`）中，Lv58–100 且 `UmbralHearts == 3`、`mp >= 9000` 时既不满足 `BlizzardIV` 条件也未补 `BlizzardIII`，导致 UI1/UI2 满心满蓝永久 `NoDecision`。同时 `PickOgcd` 在 `!TryAttackTarget`（`BlackMagePolicy.cs:704-709`）只要 1 帧失目标（且 `AstralSoulStacks < 6`）便立刻提交 `Transpose` 切冰，瞬时闪烁会炸毁 4 层星极魂火阶段。
  - **方案**：在 `BlackMagePolicy.cs:463-477` 的 `!iceReadyToLeave` 内为 `gauge.UmbralIceStacks < ElementStackCap` 补齐 `BlizzardIII`（低级兜底 `Blizzard`）升层出口；在 `Observe` 中零分配维护 `_targetLostSinceMs`（仅当 `InCombat == true` 且 `!TryAttackTarget` 时计时，重新锁定目标即置 `long.MaxValue` 并在 `Reset()` 清零），`PickOgcd` 在 `BlackMagePolicy.cs:704-709` 要求连续失目标 `>= 1_500ms` 才允许在战斗内通过 `Transpose` 转冰。
- **决策 1.3：`hasReadyInstantForMovement` 与 `Swiftcast`/`Triplecast` 读条前瞻（P0-3）**
  - **现状问题**：`BlackMagePolicy.cs:797-814` 中的 `hasReadyInstantForMovement` 调用 `Ready(frame, ..., native)` 默认 `forecast: false`（`BlackMagePolicy.cs:971-980`）。在 GCD 转动期间的 oGCD 窗口，所有 GCD 技能 `IsUsable == false`，导致 `hasReadyInstantForMovement` 恒为 `false`，使 `Triplecast`/`Swiftcast`（`BlackMagePolicy.cs:819-852`）无视手中已就绪的瞬发 GCD。此外站定交 `Swiftcast`/`Triplecast` 前仅判断 `hasFireCastAhead`，未检查下一发实际要出的 GCD 是否真需读条。
  - **方案**：`hasReadyInstantForMovement` 统一调用 `Ready(frame, ..., native, forecast: true)`（或显式封装 `ReadyForNextGcd`），并使用 `PickGcd(frame, target, hits, forecast: true, context: context)` 辅助判断下一发真实候选的 `CastTimeMs > 0`（且非自带瞬发触发如 `Firestarter` `FireIII` / `Paradox` / Lv100 `Despair` / `Foul` / `Xenoglossy` / `Thunder`），仅当确需读条时才交出 `Swiftcast`/`Triplecast`。
- **决策 1.4：无属性开怪、战复低蓝、补雷上限与残血长冷却（P1-1 ~ P1-4）**
  - **方案**：
    - `P1-1`（`BlackMagePolicy.cs:534-536, 629-635, 686-687`）：无属性移动接战在 `PickOgcd` 中允许无属性移动开怪时优先织入 `Swiftcast`（次选 `Triplecast`），`PickPrecombatGcd` 无属性分支禁用 `Scathe` 抢跑，仅在无瞬发增益且无法读条时才兜底；`PickPrecombatGcd` 的满冰 `aoe` 分支（`629-635`）对齐 `PickGcd` 策略，先考虑 `Transpose → Flare`。
    - `P1-2`（`BlackMagePolicy.cs:499-504`）：无属性 `FireIII` 增加最低安全 MP 门控（例如 `mp >= FireIIIFirstCastSafeMp`，如 `3_200` 或 `4_000`；战复 2,000 MP 时跳过 `FireIII` 直接进 `BlizzardIII → BlizzardIV`）。
    - `P1-3`（`BlackMagePolicy.cs:529-531`）：冰态移动兜底的通用 `thunderhead` 分支补充与火态一致的 `dotRemainingMs <= 12_000` 上限。
    - `P1-4`（`BlackMagePolicy.cs:763-788, 819-836`）：在无自定义时间轴的 4 人本 Boss 战（`frame.Encounter.IsDungeon == true && _timeline.FightRemainingMs(nowMs) == long.MaxValue`）中，当 `targetHpPercent <= 5` 时视为极残血收尾，跳过 `LeyLines` 与爆发用途的 `Triplecast`。

### 2. Phase 1 宿主基础修复与错题集
- **决策 2.1：`MemApiDuty.IsOver()` 恢复 `DutyState.Complete` 契约**
  - `MemApiDuty.cs:45-46` 当前为 `!IsBoundByDuty() && _clientState.TerritoryType == 0`，这仅在退出客户端或加载真空期成立，尾王击杀后仍在副本内时永远返回 `false`，导致 `MemApiCombatFrameSnapshotSource.cs:410` 持续报告 `DutyState.InProgress`，进而在副本通关脱战瞬间误触发 `PickPull`。改为读取已注入的 `_dutyState.IsDutyCompleted`（并在非副本/主城保持安全判定）。
- **决策 2.2：自动醒梦显式排除黑魔**
  - `FrameworkActionDecision.cs:126-138` 的 `SelectLucidDreaming` 当前只匹配 `JobRole.Healer or JobRole.MagicDps`，导致黑魔低蓝期被宿主强插无收益的醒梦。在模式匹配或前置条件中显式排除 `frame.Player.JobId == JobId.BlackMage`。
- **决策 2.3：`LineOfSightBlocked` 与选敌节流的实时联动**
  - **现状问题**：`FrameView.IsActionTargetReachable`（`FrameView.cs:48-64`）把 `actions.CheckActionRange(...) == ActionRangeCheck.Ok` 折叠成布尔返回值，ACR 预过滤跳过不可达目标后不再进入 `ValidateLive`（`CombatRoutineService.Execution.cs:239-250`），因此 `_rejections.Observe(...)` 永远没有机会记录 562 视线阻挡；同时 `TargetSelectorService.cs:115-136` 的 150ms 节流（`EvaluationIntervalMs`）仅响应 `exclusionsChanged` 与 `automaticTargetDisengaged`，不响应视线拒绝变化。
  - **方案**：让 `FrameView.IsActionTargetReachable` 在底层返回 `ActionRangeCheck.LineOfSightBlocked` 时经回调/接收器即时向 `_rejections` 报告（或由 `FrameView` 持有可选的视线拒绝观测委托，仅观测 562、不记录 566 `OutOfRange` 以防靠近自锁），并在 `TargetSelectorService.cs:115-136` 检测 `BlockedTargets` 变化或当前目标命中 `BlockedTargets` 时令 `_nextEvaluationAtMs` 失效以旁路 150ms 节流立即换目标。
- **决策 2.4：`ACR state:` 诊断补充 `suppressed=`**
  - `CombatRoutineService.cs:408-412` 的 `_executionGate` 掩码 `gateBits` 目前仅编码 `IsEnabled`、`isDead`、`betweenAreas`、`occupied`，未包含 `actionsSuppressed`（`CombatRoutineService.cs:362`）。将 `actionsSuppressed` 纳入 `gateBits` 并在 `ACR state:` 与心跳日志（`CombatRoutineService.Telemetry.cs:120-128`）补打 `suppressed={actionsSuppressed}`，第一时间区分 BMR/机制停手与未知卡死。
- **决策 2.5：错题集 `P-12 ~ P-15`**
  - 在 `acr/docs/ai-acr/acr-pitfalls.md`（现有 `P-11` 之后，遵循第 `172-183` 行模板）追加：`P-12`（切态 oGCD 回包宽限）、`P-13`（oGCD 前瞻下一发 GCD 必传 `forecast: true` 与读条核验）、`P-14`（阶段门控完备性与失目标切态防抖）、`P-15`（无属性低蓝/跑位开怪门控）。

### 3. Phase 2 读条稳定性、断条归因、`AttemptLedger` 与动画锁元数据
- **决策 3.1：`CastSettleHold` 读条打断防抖窗**
  - **做法**：在 `CombatRoutineService`（`CombatRoutineService.cs:368-382` 附近）或专门的轻量状态机中跟踪玩家读条生命期：当检测到非自主完成的读条因移动被打断（上一帧 `IsCasting` 且非完成/非外部强断，当前帧变为 `!IsCasting` 且伴随移动或中断事件）时，设置 `_castSettleHoldUntilMs = nowMs + _configuration.CombatRoutine.EffectiveCastSettleHoldMs`（默认 `500ms`，见 `CombatRoutineSettings.cs`）。在防抖窗内将 `holdCasts` 传递至 `ExecutionHostState` 与 `CastSubmissionGate`（`ExecutionWindowGates.cs:43-64`、`CombatScheduler.cs:442-450`），从而只拦截 `CastTimeMs > 0` 的新读条，而瞬发 GCD 与 oGCD 完全不受阻。
  - **为什么不用通用 `Paused`**：暂停会冻结全部瞬发技能与 oGCD，反而浪费移动窗；沿用既有的 `CastSubmissionGate.Blocks` 机制精准只拦读条，可实现零开销复用。
- **决策 3.2：`CancelCastOnDeadTarget` 与重复复活自动断条**
  - **做法**：扩展 `CombatRoutineService.cs:368-382` 的断条检查块（沿用既有 `BossModCancelCastCooldownMs = 200ms` 节流与 `MemApiAction.TryCancelCast` 在 `MemApiAction.cs:596-616` 对 `ActionType.Mount` / `EventItem` 的过滤）。当 `CancelCastOnDeadTarget` 开启且当前读条目标对象存在时：
    - 若当前读条动作不是复活类技能且目标 `IsDead == true`（或已不可选中且非转阶段预期），调用 `TryCancelCast`；
    - 若当前读条动作是复活类技能（如白魔/学者/占星/贤者/赤魔/召唤复活技能表）且目标 `IsDead == false` 或目标身上已出现状态 `148`（复活待确认）或 `1140`（部分副本特殊复活状态），同样调用 `TryCancelCast`。
  - **可配置性与本地化**：在 `CombatRoutineSettings`（`CombatRoutineSettings.cs:5-65`）新增 `CastSettleHoldMs`（默认 `500`）与 `CancelCastOnDeadTarget`（默认 `true`），并在 `Config/loc/zh-cn.json`、`Config/loc/en.json` 及设置窗口补齐 i18n 文案。
- **决策 3.3：`CastTracker` 断条归因与 `AttemptLedger` 早结案**
  - **断条归因**：在 `DebugVerdicts.cs`（`27-28, 127-163`）与 `CombatRoutineDebugStateProvider.cs`（`260-270`）扩展断条原因枚举（如 `CastCancelReason`: `Movement` / `TargetDead` / `DuplicateRaise` / `BossModForceCancelCast` / `ManualOrOther`），统一记录最近一次断条的归因、动作键、目标与时间戳，并在日志输出时附带具体归因。
  - **`AttemptLedger` 早结案**：当前 `AttemptLedger.Expire`（`AttemptLedger.cs:121-127`）需等 3s+ 才把未收到效果事件的断条/被顶掉的排队 GCD 判为 `TimedOut`，触发 `CombatScheduler.OnAttemptTransition`（`CombatScheduler.cs:925-933`）打印 `Warning` 噪音。改进方案：在 `CombatScheduler.Settle`（`CombatScheduler.cs:892-904`）和 `Submit`（`831-853`）中识别三种早结案条件：
    1. 同一 `GcdCycle` 或更新周期成功提交了新的 GCD，旧仍处于 `Submitted` 的排队 GCD attempt 立刻转为 `Cancelled`（可记入 `HostCancellation` / `Superseded` 诊断标签）；
    2. 观测到与 `Submitted` 读条 attempt 匹配的 `CombatEventKind.CastCancelled` 或宿主主动调用 `TryCancelCast` 成功；
    3. 玩家死亡（`IsDead == true`）或跨区读图（`IsBetweenAreas == true`）。
    上述情况在进入 `Expire` 前由 `AttemptLedger` 静默转为 `Cancelled`，不触发 `Rejected`/`TimedOut` 告警。
- **决策 3.4：动作级精确动画锁元数据**
  - **现状问题**：`CombatScheduler.CalculateWindow`（`CombatScheduler.cs:307-357`）目前对所有常规 oGCD 统一使用常量 `WeaveLockBudgetMs = 600`（`ActionExecutionHost.cs:32`），且 `ActionStateSnapshot` / `JobActionTable` 仅对少数职业（如 `DragoonActionTable.cs:164`、`WarriorActionTable.cs:59`）标注了非 600ms 的 `AnimationLockMs`。对于黑魔 `BetweenTheLines`/`AetherialManipulation`（约 `800ms`）及其他职业位移/LB（3.1–8.1s），硬用 600ms 估算会导致二次插槽误判开放并触发 `RequestNotAccepted`。
  - **方案**：在 `AEAssist4.Jobs` 动作规格及宿主运行时动作元查询中为位移/跳跃（`800ms`）与 LB（`3_100–8_100ms`）补全固有 `AnimationLockMs`，在 `ExecutionHostState` / `CombatScheduler` 提交与窗口估算时参考刚提交动作的预估锁时长（不改变游戏底层 `MemApiAction._animationLock` 实时读数，仅让调度预测与实测对齐）。

### 4. Phase 3 扩展 BMR IPC 与契约层 `WorldHints`
- **决策 4.1：`BossModRebornIpc` 扩展读取**
  - 在 `BossModRebornIpc.cs:50-78` 增量新增可选 `ICallGateSubscriber` 句柄（复用既有 `Read(...)` 空安全模式，任一 IPC 未注册时独立返回 `null`，不影响已有提示）：
    - 时间轴：`BossMod.Timeline.NextDowntimeIn`、`NextDowntimeEndIn`、`NextVulnerableIn`、`NextVulnerableEndIn`（`float` 秒 → 帧毫秒）。
    - 机制提示：`BossMod.Hints.SpecialModeType` 扩展识别 `NoMovement = 2` 与 `Freezing = 3`；`BossMod.Hints.ShouldCleansePlayers`（`bool`）；`BossMod.Hints.ForbiddenDirectionsCount`（`int`）或禁区方向标记。
    - 位移/站位安全查询（按需查询或本帧轻摘要）：`BossMod.Hints.IsDashSafe` / `IsFixedDashSafe` / `IsBackdashSafe` / `IsPositionSafe`。
- **决策 4.2：ABI 兼容的零分配 `WorldHints`**
  - 在 `AEAssist4.CombatRoutine.Contracts` 新增纯值只读结构体 `WorldHints`（含 `bool IsAvailable`、`long? MaxCastTimeMs`、`long? NextDowntimeInMs`、`long? NextDowntimeEndInMs`、`long? NextVulnerableInMs`、`long? NextVulnerableEndInMs`、`WorldSpecialMode ImminentSpecialMode`、`bool ForbiddenDirectionsActive`、`bool? IsDashSafe`、`bool? IsFixedDashSafe`、`bool? IsBackdashSafe`、`bool? IsPositionSafe`）。
  - 在 `ICombatFrame`（`ICombatFrame.cs:6-58`）以**默认接口实现**增加 `WorldHints WorldHints => default;`；在 `CombatFrame`（`CombatFrame.cs:7-59`）以 **`init` 属性**增加 `public WorldHints WorldHints { get; init; }`；在 `FrameView`（`FrameView.cs:70-97`）同步拷贝该字段。由此外部已编译 ACR 包无需重新编译即可二进制兼容，`CombatFrame` 主构造器签名零变动，且稳态帧完全零堆分配。
- **决策 4.3：黑魔消费与宿主共通自动化**
  - **黑魔消费**：在 `BlackMagePolicy` 中通过 `frame.WorldHints` 读取 `MaxCastTimeMs` 与 `NextDowntimeInMs`：当 `MaxCastTimeMs` 有限且小于当前候选读条法术时长时，在 oGCD 主动提前织入 `Swiftcast`/`Triplecast`（或优先出瞬发 GCD）；当未加载时间轴（`_timeline.NextDowntimeInMs(...) == long.MaxValue`）时回退读取 `frame.WorldHints.NextDowntimeInMs`，复用既有 `downtimeImminent` / `LeyLines` 停发逻辑。
  - **宿主共通自动化**：在 `FrameworkActionDecision`（`FrameworkActionDecision.cs:78-87`）增加可选 `AutoCleanse`（仅治疗职业、读 `ShouldCleansePlayers` 并结合小队可驱散状态按标准冻结/校验链路调度 `Esuna`）；在 `CombatRoutineService` / `MemApiAction` 增加可选 `AutoAutos`（倒计时期间抑制平 A 开启；反伤/热病机制激活期间强制抑制平 A）。

## Risks / Trade-offs

- **[Risk] 失目标防抖阈值（1,500ms）过长可能延误正常机制转场后的回蓝节奏** → **Mitigation**：脱战 `Pull` 通道不走此防抖（脱战立刻由 `PickPull` 切冰回满）；仅战斗内高价值火阶段受 `1,500ms` 防抖保护，且 `AstralSoulStacks == 6` 本就禁止在失目标瞬间清空，兼顾了极短闪烁与长时间上天转阶段。
- **[Risk] BMR 扩展 IPC 名称或参数签名在不同版本 BossModReborn 中可能缺失或微调** → **Mitigation**：`BossModRebornIpc` 对每条新建 `ICallGateSubscriber` 做独立 `try/catch` 与版本容错，任一门面缺失仅使对应字段退化为 `null`/`false`，不抛出异常且不影响既有战斗循环与 BMR 已支持的读条/减伤/击退功能。
- **[Risk] `AttemptLedger` 早结案若判定过于激进，可能掩盖真实的服务器丢包故障** → **Mitigation**：仅对“已被新 GCD 接管”、“观测到明确 `CastCancelled` 或宿主主动断条成功”、“玩家死亡或 `IsBetweenAreas`”这三类确定作废情形提前转 `Cancelled`；普通因网络异常无回执的提交仍走原 `TimedOut` 路径并保留告警。
- **[Risk] 动作动画锁估算偏差或与 `FrameView` 新增视线观测逻辑引入每帧委托分配** → **Mitigation**：所有新增回调/观测路径使用预分配实例字段与纯值结构体（`WorldHints`），严禁热路径闭包的隐式堆分配，并通过 `AEAssist4.Benchmarks` 稳态 `0 B/update` 门禁验收。

## Migration & Verification Plan

1. **分阶段落地与向后兼容**：
   - Phase 1 不涉及任何配置结构或 ABI 变更，可独立合并并立即交付黑魔与宿主基础可靠性修复。
   - Phase 2 新增 `CombatRoutineSettings` 配置字段使用可空/默认值属性，旧版本配置文件反序列化自动采用默认行为（`CastSettleHoldMs = 500`、`CancelCastOnDeadTarget = true`），无需人工迁移脚本。
   - Phase 3 的 `WorldHints` 采用 `ICombatFrame` 默认属性 + `CombatFrame` `init` 属性 + `AutoCleanse`/`AutoAutos` 默认关闭，确保外部 ACR 与存量时间轴/测试零破坏升级。
2. **验证矩阵**：
   - 增量验证脚本：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope all`
   - 黑魔专项与模拟器门禁：运行 `AEAssist4.AcrTests` 黑魔测试集、`AEAssist4.CombatRoutine.Tests` 宿主调度/选敌/配置/DebugRpc 测试集、`AEAssist4.Simulator.dll --headless-smoke` 冒烟测试，以及 `AEAssist4.Benchmarks` 验证稳态 `0 B/update` 托管零分配。
   - 静态分析门禁：确认全仓零 `AEAS0001`（中文字符串字面量）、`AEAS0010`/`AEAS0011`（单线程违例）告警。
