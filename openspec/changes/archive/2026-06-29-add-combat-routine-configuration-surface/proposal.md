## Why

CombatRoutine 当前已经具备外部 ACR 加载、运行时控制、目标选择和 utility action 入队能力，但这些状态仍主要停留在一次运行内，ACR 也没有稳定的配置入口。下一阶段需要补齐可持久化、可验证的配置表面，才能继续迁移旧版 Hotkey、QT、职业配置和用户默认选择。

## What Changes

- 新增 CombatRoutine 运行时配置持久化：启用状态、自动目标、默认 ACR 选择、最近 reload folder 等轻量状态。
- 新增外部 ACR 配置目录与配置入口契约，让 ACR 能在自己的目录下读写配置并暴露最小设置 UI。
- 新增最小 Hotkey 配置模型和 UI 绑定，只覆盖将快捷键映射到 utility action 的闭环。
- 更新 rotation loading 行为：加载与切换 ACR 时提供稳定 setting folder，并在 reload 后尽量恢复上次选择。
- 更新 runtime control 行为：UI 状态变更写入配置，启动时恢复配置，但不迁移旧版完整 QT 编辑器、Trigger line、Cloud ACR 或 Overlay。

## Capabilities

### New Capabilities
- `combat-routine-configuration`: CombatRoutine 全局运行时设置、ACR 选择和轻量状态的持久化契约。
- `combat-routine-acr-settings`: 外部 ACR 的配置目录、配置入口和最小设置 UI 契约。
- `combat-routine-hotkey-configuration`: 快捷键到 utility action 的最小配置与执行契约。

### Modified Capabilities
- `combat-routine-runtime-control`: 运行时控制 UI 需要从配置恢复状态并在变更时保存。
- `combat-routine-rotation-loading`: rotation 加载、选择和 reload 需要支持配置目录传递与当前 ACR 恢复。

## Impact

- 影响 `src/AEAssist4/CombatRoutine/` 下的 service、UI、rotation contract 和 loading 流程。
- 影响 `src/AEAssist4/Config/Configuration.cs` 及 CombatRoutine 相关 i18n 文案。
- 影响外部 ACR 公共契约 `IRotationEntry`，但当前尚未承诺旧版 ACR 二进制兼容，可按新架构简化迁移。
- 需要同步 `src/AEAssist4/CombatRoutine/AGENTS.md`，明确配置、Hotkey 和 ACR setting 边界。
