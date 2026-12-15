## Why

基于国服 7.58 实战日志复盘与跨框架对比，`AEAssist.ACR.BlackMageAI` 与宿主调度层在切态回包竞态、阶段完备出口、失目标防抖、oGCD 前瞻预测、读条打断恢复及副本通关感知等环节存在多处高频故障，导致出现抢发旧态 GCD、UI1/UI2 卡死、瞬发资源空转、尾王通关后仍触发脱战准备以及被 BMR 拦停后断条震荡等实战问题。本次变更旨在系统性闭环修复黑魔实战可靠性短板，并分阶段吸收 `BossModReborn`（BMR）经实战验证的读条稳定性、断条归因与机制协同提示能力。

## What Changes

- **Phase 1 — 黑魔实战问题速修、宿主基础即修与错题沉淀**：
  - 修复黑魔在 `Transpose` UI3→AF1 切态后的次帧抢发旧冰态 GCD 问题，补齐 `IsTransposeEffectPending` 宽限判定。
  - 修复灵极冰 UI1/UI2 满心满蓝永久死锁，为战斗内失目标转冰引入持续失目标防抖阈值，避免瞬时切目标或闪烁清空高价值火阶段层数。
  - 修复 oGCD 窗口下瞬发判定漏传 `forecast: true` 及未前瞻下一发真实 GCD 是否需要读条的问题，消除在瞬发 GCD 前空交 `Swiftcast`/`Triplecast` 的浪费。
  - 修复无属性移动开怪抢发 `Scathe`、战复低蓝强读 `FireIII`、冰态移动高余量强补雷及无轴 4 人本 Boss 极残血浪费长冷却资源等问题。
  - 修复宿主 `MemApiDuty.IsOver()` 未读取 `_dutyState.IsDutyCompleted` 导致通关后误触发 `Pull` 动作的缺陷；自动醒梦排除 `JobId.BlackMage`；打通 `LineOfSightBlocked` 视线阻挡反馈与选敌节流的实时联动；在 `ACR state:` 日志补充 `suppressed=` 状态可见性。
  - 在 `acr/docs/ai-acr/acr-pitfalls.md` 补充通用错题 `P-12 ~ P-15`。
- **Phase 2 — 宿主读条稳定性、断条归因与动作动画锁元数据补强**：
  - 引入读条被打断后的 `CastSettleHold` 防抖窗口（默认 `500ms`），期间暂缓新读条并允许瞬发 GCD/oGCD，消除走位-读条震荡。
  - 引入可配置的失效目标读条与重复复活自动打断机制（`200ms` 节流，忽略坐骑与任务道具，命中目标死亡或复活目标已存活/已带复活状态 `148`/`1140` 时自动断条）。
  - 新增断条归因追踪（区分移动、目标死亡、主动/机制取消）并投影至 Debug RPC `verdicts` 与日志；改进 `AttemptLedger` 对已被新 GCD 接管、主动断条、过场或玩家死亡作废的在途 attempt 提前静默结案（`Cancelled`），消除 5s `TimedOut` 噪音告警。
  - 在 `AEAssist4.Jobs` 与调度元数据中补全动作级精准动画锁时长（常规 0.6s、位移/跳跃 0.8s、LB 3.1–8.1s），改善位移后紧接动作的卡 GCD 与 `RequestNotAccepted`。
- **Phase 3 — BMR 深度机制协同与只读契约层 `WorldHints`**：
  - 扩展 `BossModRebornIpc` 读取 `Timeline.NextDowntimeIn` / `NextDowntimeEndIn` / `NextVulnerableIn` / `NextVulnerableEndIn`、`Hints.SpecialModeType`（`NoMovement=2`/`Freezing=3`）、`Hints.ShouldCleansePlayers`、`Hints.ForbiddenDirectionsCount` 与位移/站位安全查询。
  - 在 `AEAssist4.CombatRoutine.Contracts` 的 `ICombatFrame` 增量暴露零分配只读 `WorldHints`（带默认接口实现与 `CombatFrame` `init` 属性以保持 ABI 兼容，无 BMR 时安全降级）。
  - 黑魔优先消费 `WorldHints` 主动切换瞬发/提前织瞬发与停手前倾泻资源；宿主侧可选接入 `ShouldCleansePlayers` 自动康复与 `AutoAutos`（倒计时防提前平 A / 反伤禁打停平 A）。

## Non-goals

- 不引入 `AnimationLockTweak`、`RemoveCooldownDelay` 等修改发包时序、动画锁上限或冷却延迟的高敏越界机制。
- 不接管 BMR 的自动寻路、自动躲圈与移动控制（`AIBehaviour`）。
- 本次不一次性重构黑魔之外其余 22 个职业的 ACR 策略（仅通过 `P-12 ~ P-15` 错题集与宿主共通能力使全职业受益）。
- 不破坏 `AEAssist4.CombatRoutine.Contracts` 既有主构造器签名与稳态帧 `0 B/update` 零托管分配基线。

## Capabilities

### New Capabilities
- `combat-routine-blm-reliability`: 规范黑魔法师 ACR 在切态回包宽限、阶段完备出口、失目标防抖、oGCD 读条前瞻、无属性/战复/残血资源门控以及消费 `WorldHints` 机制提示时的可验收战斗行为。

### Modified Capabilities
- `combat-routine-scheduling`: 扩展在途 attempt 早结案条件（接管/断条/过场/死亡提前静默 `Cancelled`）、新增读条打断防抖窗、无效目标与重复复活自动断条、动作级动画锁预算以及 BMR 特殊机制停手与方向禁区协同行为。
- `combat-routine-combat-snapshot`: 新增 `ICombatFrame` 零分配只读 `WorldHints` 世界提示契约及降级语义，修正副本通关状态 `DutyState.Complete` 的真实发布条件。
- `combat-routine-configuration`: 扩展宿主共通技能调度（自动醒梦排除黑魔、自动康复、`AutoAutos` 自动攻击控制）并新增读条防抖、无效目标断条、自动康复与自动攻击等全局配置项契约。
- `framework-target-selector`: 补充探测阶段触发 `LineOfSightBlocked` 时的实时拒绝记录与 150ms 选敌节流旁路重评行为。
- `debug-rpc`: 补充断条归因与宿主停手抑制原因（`ActionsSuppressed`）在诊断状态与 `verdicts` 投影中的可观测行为。

## Impact

- **ACR 包**：`acr/src/AEAssist.ACR.BlackMageAI/` 策略与对应单元测试、基准验证；`acr/docs/ai-acr/acr-pitfalls.md`（追加 `P-12 ~ P-15`）。
- **契约与职业库**：`src/AEAssist4.CombatRoutine.Contracts/`（只读 `WorldHints` 值类型与 `ICombatFrame`/`CombatFrame` 兼容扩展）；`src/AEAssist4.Jobs/`（动作级精确动画锁元数据）。
- **宿主模块与配置**：`src/AEAssist4/Framework/MemApi/`（`MemApiDuty` 与快照采集）、`src/AEAssist4/Modules/CombatRoutine/Scheduling/`（`BossModRebornIpc`、`CombatRoutineService`、`CombatScheduler`、`AttemptLedger`、`FrameView`、`DebugVerdicts`）、`src/AEAssist4/Modules/TargetSelector/`、`src/AEAssist4/Modules/Actions/`、`src/AEAssist4/Config/`（含中英 `loc` 与设置 UI）。
- **测试与验证**：`test/AEAssist4.CombatRoutine.Tests/`、`acr/test/AEAssist4.AcrTests/` 与 `acr/test/AEAssist4.Benchmarks/`，需维持 `0 B/update` 零分配门禁与全部模拟器/单元测试通过。
