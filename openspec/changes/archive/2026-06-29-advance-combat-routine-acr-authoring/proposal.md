## Why

CombatRoutine 已经具备运行时薄壳：外部 ACR 可以加载、选择、持久化配置、入队动作，并暴露最小 settings UI。下一阶段的主要阻塞是 ACR 作者体验：rotation 作者仍缺少稳定的宿主上下文、job-view/QT 状态面、更完整的 hotkey slot，以及足够的只读运行时数据来编写和调试非 demo rotation，而不是回退到 Dalamud 或旧版全局单例。

## What Changes

- 新增 ACR authoring 契约，通过公开 CombatRoutine/MemApi-facing API 暴露 host-safe runtime context、diagnostics 和只读 combat data。
- 新增最小 QT/job-view 状态面，允许 ACR 定义、持久化到自身 setting folder、在 CombatRoutine UI 渲染，并从 resolver 查询。
- 将 hotkey configuration 从一次性 action mapping 扩展为 ACR 可见的命名 hotkey slots，并提供轻量 cooldown/active diagnostics。
- 新增 rotation diagnostics 和开发者向 UI 输出，覆盖 registered resolvers、sequences、lifecycle events、QT states、hotkey slots、recent action results。
- 扩展示例 ACR，实际消费 authoring surface，确保 simulator 能验证真实集成路径。
- 本阶段继续排除完整旧版 Trigger line、Cloud ACR、Overlay 和完整旧 QT editor 迁移。

## Capabilities

### New Capabilities
- `combat-routine-acr-authoring-context`: 面向 ACR 的公开宿主上下文，覆盖运行时数据、diagnostics 和安全服务访问。
- `combat-routine-qt-state`: 最小持久化 QT/job-view toggle 状态，rotation 可定义、渲染和消费。
- `combat-routine-hotkey-slots`: ACR 可见的命名 hotkey slots，由 host-safe input 和 utility action enqueue API 驱动。
- `combat-routine-authoring-diagnostics`: 面向开发者的 diagnostics，覆盖 loaded rotations、lifecycle events、resolvers、sequences、QT state、hotkey slots 和 recent action execution。

### Modified Capabilities
- `combat-routine-rotation-loading`: 扩展 `RotationContext`，加入 authoring services，同时保留 isolated ACR loading 和 setting folder 边界。
- `combat-routine-runtime-control`: 将 CombatRoutine UI 从运行时控制/状态扩展为当前 rotation 的 authoring/debug surface。
- `combat-routine-hotkey-configuration`: 从最小全局 hotkey mapping 扩展为 rotation-aware named hotkey slots。
- `combat-routine-configuration`: 持久化 host-level authoring UI preferences，但不把 per-ACR 私有配置存进全局配置。

## Impact

- 影响 Core 区域：`src/AEAssist4/CombatRoutine/Rotation/`、`Scheduling/`、`Hotkeys/`、`Targeting/`、`CombatRoutineModule.cs`、`Config/Configuration.cs`。
- 影响 Framework/MemApi 区域：可能在 `Framework/MemApiInterface/` 新增只读 DTO 或接口，并在 `Framework/MemApi/` 实现；必要时同步 simulator mocks。
- 影响 Demo ACR：`src/AEAssist.ACR.Demo/` 应消费新的 context、QT state、hotkey slot 和 diagnostics 路径。
- 公开 API 影响：`RotationContext` 会新增 public services；现有 `IRotationEntry.Configure(RotationContext context)` 仍作为入口。
