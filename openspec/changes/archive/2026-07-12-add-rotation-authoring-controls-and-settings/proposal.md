## 原因

ACR 需要由宿主托管的强类型控制、热键和设置，并以统一、可恢复的方式持久化。

## 变更内容

- 新增 Button、Toggle、Select、Slider 控制及 frame-bound snapshot。
- Hotkey 仅绑定 `NamedCommand` 或 `NamedPlan`，删除 context callback。
- 提供封闭 Host Preferences 与 ACR Private Settings，删除 recommendation callback。
- 保留四个业务文件，但统一复用 `AtomicJsonStore`。
- envelope 仅含 `formatVersion`、`revision`、`payload`；迁移实现为纯函数。
- Control Panel、Settings 和后续 ACR 页面复用同一宿主 UI component schema。
- `timeline-variables.json` 的数据 ownership 仍属于 G4，但底层可复用共享存储。
- 删除旧 QT、hotkey slot/configuration、setting folder 和 `DrawSettings` 契约。

## 能力

### 新增能力
- `combat-routine-control-panel`
- `combat-routine-hotkeys`
- `combat-routine-preference-settings`

### 修改能力
- `combat-routine-configuration`
- `combat-routine-authoring-diagnostics`
- 旧 QT、hotkey 和 ACR settings 能力
