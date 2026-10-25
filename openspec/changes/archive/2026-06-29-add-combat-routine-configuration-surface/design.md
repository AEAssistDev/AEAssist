## Context

当前 CombatRoutine 已经完成第一条可运行闭环：外部 ACR 从 `Output\Debug\ACR` 加载，UI 能 reload/select，调度器能执行 Slot、Sequence、utility action，并能显示 target/action diagnostics。但这套状态目前仍偏 runtime：重启后不会恢复用户选择，外部 ACR 没有稳定的 setting folder，也没有公开的最小设置 UI/Hotkey 配置入口。

旧版 CombatRoutine 的相关能力分散在 `SettingMgr`、`View/Setting/*`、`View/JobView/*`、`HotkeyResolver/*` 和 `IRotationEntry.Build(settingFolder)`。这些能力不能直接平移：旧实现强依赖全局单例、旧 UI、中文类名、旧 Trigger/Overlay 生态。下一阶段应先迁移配置表面和最小 Hotkey 闭环，作为后续 QT/Trigger/职业 ACR 迁移的基础。

## Goals / Non-Goals

**Goals:**
- 为 CombatRoutine 增加全局配置模型，持久化 enabled、auto target、selected rotation、reload folder 等轻量状态。
- 为外部 ACR 提供稳定 setting folder，使 ACR 能在自身目录下管理配置文件。
- 扩展 rotation entry 契约，允许 ACR 暴露最小 setting UI 和可选 lifecycle，不要求旧版二进制兼容。
- 建立 Hotkey 配置到 `ICombatRoutineService.EnqueueHotkeyAction` 的最小执行闭环。
- 保持配置读写、UI、调度器、MemApi 边界清晰，避免把旧版全局单例迁入新 Core。

**Non-Goals:**
- 不迁移完整旧版 QT 编辑器和职业专属复杂 UI。
- 不迁移 Trigger line、Cloud ACR、Overlay、近战身位提示、TTK/日志过滤等完整旧生态。
- 不提供旧版 ACR 二进制兼容层；如果后续需要旧 ACR 兼容，应单独设计 adapter。
- 不把配置系统做成通用插件市场/云同步机制。

## Decisions

1. 使用 Core `Configuration` 承载 CombatRoutine 全局配置，而不是恢复旧版 `SettingMgr`。
   - 理由：现有 Core 已有 `IPluginConfiguration` 机制和 DI 注入，能统一持久化入口，也避免旧版全局单例和路径拼接。
   - 备选：复制旧 `SettingMgr` 自动扫描 `IBaseSetting`。放弃，因为会引入反射扫描、静态实例和旧路径语义。

2. ACR setting folder 由 `RotationManager` 计算并传入 rotation entry context。
   - 理由：ACR folder、loaded assembly、selected rotation key 都由 `RotationManager` 掌握，setting folder 应与 loaded rotation 绑定，便于 reload/unload 生命周期清理。
   - 备选：让 ACR 自行根据 base directory 推导。放弃，因为外部 ACR 不应假设宿主目录结构。

3. 新增轻量 `RotationContext`，替代扩大 `IRotationEntry.Configure(ICombatRoutineService)` 参数列表。
   - 理由：后续可以逐步加入 setting folder、service、logger、localization 或 host capability，而不反复破坏接口形状。
   - 备选：继续只传 `ICombatRoutineService`。放弃，因为 setting folder 和配置 UI 需要宿主上下文。

4. ACR 设置 UI 先保持 ImGui 最小入口，不引入 Web/QT 框架。
   - 理由：当前 CombatRoutine UI 是 ImGui 状态页，最小设置入口可快速验证 ACR setting folder 和持久化闭环。
   - 备选：直接做完整 QT/Web 编辑器。放弃，因为范围会扩张到旧版 JobView、布局、样式和复杂控件迁移。

5. Hotkey 先作为 CombatRoutine 配置项驱动 utility action，不先做通用键位编辑器。
   - 理由：`EnqueueHotkeyAction` 已存在，下一步只需要让配置能声明热键和 action payload，并在 update 中检测触发。
   - 备选：迁移旧版 `HotkeyWindow`、`HotkeySlot` 和所有 resolver。放弃，因为旧 UI 和 resolver 类强耦合旧模型。

## Risks / Trade-offs

- 接口破坏风险：`IRotationEntry.Configure` 可能改为接收 context，会影响 Demo ACR。缓解：当前外部生态尚未稳定，只同步 Demo ACR 和 specs。
- 配置保存频率风险：UI 每帧变化可能造成频繁保存。缓解：只在状态变更时保存，必要时复用已有 Configuration save 方法。
- ACR setting folder 生命周期风险：reload/unload 时 ACR 可能持有旧路径或文件句柄。缓解：通过 lifecycle exit/dispose 明确释放，reload 前先 exit/dispose。
- Hotkey 输入抽象风险：直接依赖 Dalamud input API 会破坏 MemApi 边界。缓解：如需底层按键状态，放入 `IMemApiInput` 或现有框架服务，不让 CombatRoutine 直接调用运行时实现。
- 范围膨胀风险：QT、Trigger、Overlay 很容易被一起带入。缓解：本 change 只做配置表面和最小 Hotkey 闭环，其余能力另开 change。
