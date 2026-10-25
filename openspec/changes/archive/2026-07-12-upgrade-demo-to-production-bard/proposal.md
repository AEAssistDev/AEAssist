## Why

当前 `AEAssist.ACR.Demo` 只能验证最小 callback 链路，且生产 frame bridge 尚未真实提供 Bard 所需的 gauge、状态、动作窗口和确认历史，无法承载 Wotou Bard 的完整循环。需要以 Wotou Bard 的可观察行为作为生产验收基准，在保留纯值 Contracts、session 隔离、冻结目标和唯一提交路径的前提下补齐架构，并将 Demo 升级为可实际使用的完整 Bard ACR。

## What Changes

- **BREAKING** 升级 CombatRoutine Contracts ABI，使 resolver、named command 和 plan callback 收到稳定调用身份，并以明确单位暴露真实 execution window、action state、job gauge、encounter 和 execution history。
- 修复内部 ACR 加载的 ABI/type identity、重复与必填声明、frame availability、callback 异常隔离、目标相关最终校验和 session/timeline 清理等现有正确性问题；任何不可用事实不再伪装为零值、`true` 或空集合。
- 增加 rotation 声明式 action catalog，并在 publication 切换时原子配置 live frame sampler，支持动作替换、冷却、充能、解锁和确认型近期使用判断。
- 扩展只读 CombatFrame，提供完整玩家、当前目标、敌人、队伍、来源相关状态、BRD gauge、战斗/倒计时/territory/duty/weather 和有界事件历史。
- 扩展执行窗口与 intent，使 package 能表达第一/第二 weave、受策略控制的三插、跨 GCD 等待、Potion/Item 和指定冻结目标，但不能写宿主 weave 计数或直接提交动作。
- 将静态 Plan 扩展为宿主托管的动态 opener/sequence model，提供 activation/step identity、deadline、timeout、retry/skip/abort、countdown-relative action 和 forced interruption 后重判。
- 增加 scheduler-backed forced/high-priority request，包含 lane、来源、TTL、replacement key、取消和结构化结果，不暴露可变队列。
- 扩展 Standard authoring state，以稳定 key 支持 Wotou Bard 的 QT、song order/duration、阈值、opener 选择、自定义 opener、hotkey 和 timeline mutation；不引入任意 ImGui callback。
- 将 `AEAssist.ACR.Demo` 升级为单个完整 Bard rotation，保持 Wotou Bard 的 resolver 优先级和对外战斗功能，包括 ST/AoE、DoT、Iron Jaws、songs、Soul Voice、proc、burst、potion、utility、openers、恢复 sequence、模式/QT、hotkeys 和 Bard timeline controls。
- 将生产 Bard 的简洁性、优雅性和可读性作为明确交付目标：按领域组织内聚模块，以表驱动方式注册 resolver，复用命名清晰的纯谓词与 helper，保持最少必要层次和类型，避免每技能一类及无多消费者的通用框架抽象。
- 明确不复制旧版偶然耦合：不暴露 `Core.Me`、`AI.Instance.BattleData`、可变 Slot/Queue、`Spell.Cast()`、服务定位器、Dalamud 对象或反射型 trigger。Chat/TTS、命令和 vnavmesh 保持可选宿主集成，不作为 Bard 主循环验收前置条件。
- 明确 ACR 是受信任的内部 DLL，而非外部不可信 package 或沙箱对象；加载器不承担路径防御、程序集/引用黑名单扫描、签名/hash/capability 信任判定、callback target ALC 所有权审查或敌意返回值校验。仅保留防止意外宿主损坏所需的合同兼容、声明一致性、容量边界、异常隔离、session 清理与可回收重载约束。

## Capabilities

### New Capabilities
- `combat-routine-action-catalog`: 定义 rotation 声明动作目录及其到 live action-state sampler 的原子 publication。
- `combat-routine-job-gauges`: 定义版本化纯值职业量谱，首先完整支持 BRD song、timer、repertoire、Soul Voice 和 coda。
- `combat-routine-priority-requests`: 定义 scheduler-backed forced/high-priority 请求、替换、过期、取消和仲裁。
- `combat-routine-bard-parity`: 定义完整 Demo Bard 相对 Wotou Bard 的战斗行为、配置和验收矩阵。

### Modified Capabilities
- `combat-routine-rotation-loading`: 改为受信任内部 ACR 的直接加载模型，仅保证 ABI/type identity、必填与重复声明、事务 publication、session 清理和可回收卸载等正确性。
- `combat-routine-fluent-rotation`: 增加 action catalog、完整 Bard 能力组合及深冻结声明语义。
- `combat-routine-combat-snapshot`: 要求生产 frame 提供真实完整的玩家、实体、队伍、状态、encounter、动作与历史事实，且不伪造 availability。
- `combat-routine-resolver-pipeline`: callback 获得 resolver identity，并支持完整 Bard 有序优先级和主动停手诊断。
- `combat-routine-execution-windows`: 扩展精确 GCD/weave budget、窗口偏好、目标相关最终校验和确认历史。
- `combat-routine-targeting`: 增加当前目标、指定实体和纯值 hitbox-aware geometry，同时保持一次解析和冻结语义。
- `combat-routine-plans`: 从固定序列扩展为可恢复动态 opener/sequence，支持 countdown、策略化失败处理和中断重判。
- `combat-routine-control-panel`: 支持 Bard QT 依赖、结构化列表/顺序设置和 named flow mutation。
- `combat-routine-hotkeys`: 支持带条件、目标和优先级的 scheduler-backed Bard action hotkey，并修复 held/repeat 语义。
- `combat-routine-trigger-timeline`: 支持 rotation-scoped typed Bard action/condition、gauge/status/target facts 和安全 mutation。
- `combat-routine-package-demo`: 将最小示例升级为 Wotou 功能对等的生产 Bard，并要求真实 loader/scheduler/Simulator 验收。
- `combat-routine-authoring-diagnostics`: 增加 resolver、plan、priority request、冻结目标、validation blocker 和 submitted/confirmed history 的结构化诊断。

## Impact

- 影响 `src/AEAssist4.CombatRoutine.Contracts` 的公开 ABI，需提升 ABI major；现有内部 ACR DLL 必须重新编译迁移。
- 影响 Core 的 package loading、frame publisher、MemApi snapshot source、scheduler、targeting、plans、timeline、authoring UI/hotkeys、diagnostics 和 DI wiring。
- 影响 `src/AEAssist.ACR.Demo` 的绝大多数实现，并新增少量内聚的 Bard 领域模块、表驱动 resolver 注册、共享纯决策 helper、配置和测试 fixtures；Wotou 可观察功能对等保持不变。
- 影响 Simulator 和 `test/AEAssist4.CombatRoutine.Tests`，需要可确定构造 BRD gauge、aura、cooldown、AoE、weave、opener、countdown、party utility 和 reload 场景。
- 内部 ACR 可共享内部 Contracts，但不新增 Core/Dalamud/ImGui 引用，也不增加第二条动作提交路径；这是架构正确性约束，不是安全边界。
- 可选命令、通知、TTS 和 vnavmesh 能力后续可独立提案，不阻塞本 change 的战斗逻辑对等验收。
