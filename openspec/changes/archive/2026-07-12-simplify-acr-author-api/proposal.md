## Why

当前 ACR API 使用 `Authoring*` 描述运行时快捷控件和设置，名称与实际用途不符；同时 `ICombatRoutinePackageRotation` 集中承载所有可选能力，使每次扩展都扩大所有 ACR 实现面对的接口。现在 ABI 尚未稳定发布，适合一次性收敛作者术语并建立可持续扩展的按需组合模型。

## What Changes

- **BREAKING**：将 package 作者侧入口和 rotation 类型改为更短、职责明确的名称，并统一使用 rotation、UI、control、setting、binding 等口语化术语。
- **BREAKING**：以 `RotationUi`、`UiControl`、`SettingValue` 和 `SettingsSnapshot` 替代误导性的 `Authoring*` API；callback 通过 `context.Settings` 读取当前运行时值。
- **BREAKING**：删除由 ACR 类实现的宽接口 `ICombatRoutinePackageRotation`，改为 Contracts 提供的 sealed fluent `Rotation`；创建时必须提供 resolver，其余 UI、Plan、命令、timeline、生命周期和事件 callback 均按需链式挂载。
- package 加载时一次性冻结和校验 fluent 声明，只注册实际提供的 callback，并在 session 关闭时清除全部 delegate root 后卸载 ALC。
- 简化 Core 中与作者 API 重名或过度冗长的 rotation/UI/binding 类型；不为未发布 ABI 保留兼容垫片。
- 更新 Demo、测试、基准、简体中文作者指南、生产规范和模块说明。

## Capabilities

### New Capabilities

- `combat-routine-fluent-rotation`: 定义 resolver 必填、其他能力按需链式组合、加载期冻结和安全释放的 rotation 作者 API。

### Modified Capabilities

- `combat-routine-rotation-loading`: package 入口、candidate 校验、可选 callback 注册和 ALC root 释放改为 fluent rotation 模型。
- `combat-routine-acr-authoring-context`: 作者交互术语改为运行时 UI/settings，并由按需能力组合原子发布。
- `combat-routine-acr-ui-host`: Standard UI 使用简化的 rotation UI/control/settings 纯值契约。
- `combat-routine-control-panel`: 控件和值快照改用明确的 UI/settings 术语，保持下一帧 publication 语义。
- `combat-routine-package-demo`: Demo 改为普通状态对象加 fluent rotation 声明，展示最小和可选能力组合。

## Impact

- Contracts ABI 主版本递增，已按旧 ABI 编译的 ACR 将在构造入口前被拒绝。
- 主要影响 `src/AEAssist4.CombatRoutine.Contracts/`、`src/AEAssist4/Modules/CombatRoutine/`、`src/AEAssist.ACR.Demo/` 和 CombatRoutine 测试。
- package 仍只能依赖 Contracts；不新增 Core、Dalamud、MemApi、ImGui 或第三方依赖。
- fluent 组合、复制和校验只发生在加载期；每帧 callback 不增加反射、能力扫描、锁、I/O 或临时集合分配。
