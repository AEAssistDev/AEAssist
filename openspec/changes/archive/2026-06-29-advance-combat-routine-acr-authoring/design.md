## Context

当前 CombatRoutine 已完成调度内核、外部 ACR 加载、rotation 选择、最小 settings UI、target selection、utility actions 和最小 hotkey mapping。旧版 CombatRoutine 中仍有 `JobView`/`QtWindow`、`HotkeySlot`、`Data`/`DataCenter`、`BattleLog`、`Trigger`、`Overlay`、`CloudACR` 等能力尚未迁移。

下一阶段不适合直接迁完整旧系统。更实际的目标是先建立 ACR 作者能稳定依赖的 host-facing surface：ACR 能拿到安全上下文、定义 QT 状态、注册 hotkey slots、读取必要运行时 DTO、查看诊断，并在 Demo ACR 中形成可验证样例。

## Goals / Non-Goals

**Goals:**

- 为外部 ACR 提供稳定的 `RotationContext` 扩展服务，而不是让 ACR 依赖旧版全局单例或 Dalamud/FCS 对象。
- 提供最小 QT/job-view toggle 模型：定义、持久化、UI 渲染、resolver 查询、reload 后恢复。
- 提供 rotation-aware hotkey slots：由 ACR 定义语义，宿主负责输入检测、持久化和入队。
- 提供 authoring diagnostics，帮助定位 resolver/sequence/lifecycle/action/target/hotkey/QT 问题。
- 扩展 Demo ACR 和 simulator/mock 数据，使新 surface 可手动验证。

**Non-Goals:**

- 不迁移完整旧版 Trigger line、Trigger condition/action 生态。
- 不迁移 Cloud ACR 下载、在线数据中心完整刷新/贡献流程。
- 不迁移 Overlay 或完整旧版 JobView/QT 编辑器视觉系统。
- 不恢复旧版 `Data` 全局静态可变中心；只提供明确 DTO/服务边界。
- 不做旧 ACR 二进制兼容层；现有 `IRotationEntry.Configure(RotationContext context)` 仍是新契约入口。

## Decisions

### Decision: 通过 `RotationContext` 分发 authoring services

`RotationContext` 已经是 ACR 配置入口，继续在其中增加 `Qt`, `Hotkeys`, `Diagnostics`, `RuntimeData` 等 host services。这样比新增多个全局静态门面更可控，也更容易在 reload/dispose 时清理 per-rotation 状态。

备选方案是恢复旧版 `Data` / `SettingMgr` / `JobViewWindow` 风格全局访问。该方案迁移短期更快，但会破坏当前 DI + MemApi 边界，也不利于 simulator 替换。

### Decision: QT 先做状态模型，不做完整旧编辑器

本阶段 QT 表达为 rotation-scoped named boolean toggles，包含 display name、default value、optional tooltip、order、当前值。宿主负责持久化到 rotation setting folder，并在 CombatRoutine UI 用现有 ImGui 区域渲染。

完整旧版 QT editor 包含样式、布局、排序、多窗口和自定义 UI 扩展，范围过大且会拖入大量 UI 细节。先落地状态模型可以让 ACR resolver 立即消费 `GetQt`/`SetQt` 语义，并为未来编辑器提供数据基础。

### Decision: Hotkey slot 由 ACR 定义，宿主绑定输入

ACR 注册 named hotkey slot，包括 action payload、target、forced/high-priority、display metadata、enabled/default key。宿主将它映射到配置和 `ICombatHotkeyInput`，触发时仍调用 `ICombatRoutineService.EnqueueHotkeyAction` 或统一 utility action API。

这样保留现有 host-safe input 边界，也避免把旧版 `IHotkeyResolver.Draw/Run/Check` 直接迁进 CombatRoutine 业务层。

### Decision: Runtime data 只读 DTO 化

ACR 需要的数据应从 `ICombatRoutineRuntimeData` 或已有 MemApi DTO 获取，例如当前 combat context、player level/job、targets、party、duty action ids、recent action result。服务可以由 MemApi 实现聚合，但对 ACR 暴露只读模型，避免直接传递 Dalamud object 或 FFXIVClientStructs 指针。

旧版 `Data.AllBattleChara`、`Data.FinalList`、`Data.DutyActions` 等先按可验证最小子集迁移；在线资源集合和完整 target list 过滤策略后续单独设计。

### Decision: Diagnostics 独立于调度核心行为

新增 diagnostics 只观察和记录，不改变 scheduler 决策。它可以记录 lifecycle event、resolver registration、sequence registration、QT/hotkey registration、recent action result 和 load records。UI 从 diagnostics snapshot 读取，避免在 ImGui 层反向推断内部状态。

## Risks / Trade-offs

- `RotationContext` 过度膨胀 -> 将新增服务拆成小接口，context 只聚合引用，不承载具体逻辑。
- QT/hotkey 数据模型过早固化 -> 只提供 boolean toggles 和 action slots 的最小字段，避免迁入旧 UI 样式细节。
- ACR setting folder 写入损坏 -> 使用 rotation-scoped JSON 文件，读失败记录 diagnostics 并回退默认值，不阻塞加载。
- Hotkey 输入误触发 -> 保留 `Enabled`、`IsEnabled`、pressed-once 语义和 UI 诊断，不在 scheduler 内直接检测键盘。
- Runtime data 与 MemApi 边界不清 -> 新增 DTO 必须放在 `Framework/MemApiInterface/` 或 CombatRoutine 纯模型中，真实 Dalamud/FCS 访问只在 MemApi 实现。

## Migration Plan

1. 扩展 public contracts 和 DTO：`RotationContext`、QT service、hotkey slot service、diagnostics snapshot、runtime data service。
2. 实现 Core services，并接入 rotation load/unload lifecycle，确保 reload folder/reload all 时清理和恢复 per-rotation state。
3. 更新 CombatRoutine UI，按折叠区域展示 authoring diagnostics、QT toggles、hotkey slots 和 runtime data 摘要。
4. 扩展 Demo ACR，注册 QT toggle 和 hotkey slot，并在 resolver 中读取 QT state。
5. 更新 simulator mocks 和文案，运行 Core、Demo ACR、solution build。

## Open Questions

- QT toggle 的 key 是否需要强制命名空间前缀，还是由 rotation setting folder 隔离即可。
- Hotkey key code UI 是否继续使用整数输入，还是本阶段增加简单 capture button。
- Runtime data 第一批是否包含 party DTO，还是只暴露 player/job/targets/duty action ids。
