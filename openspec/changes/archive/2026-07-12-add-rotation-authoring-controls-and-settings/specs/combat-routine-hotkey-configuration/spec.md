## REMOVED Requirements

### Requirement: Hotkey configuration maps to utility actions
**Reason**: Direct utility-action mappings 绕过 published ACR strategy flows。
**Migration**: 仅使用对 published NamedCommand 或 NamedPlan 的 Hotkey reference 替换 supported mapping；不存在 control action 第三流程。

### Requirement: Hotkey payload uses public action target model
**Reason**: New Hotkeys 不包含 action ID、forced mode、source payload 或 target。
**Migration**: 将 target/action decisions 移入 referenced ACR-owned flow；不迁移 payload fields。

### Requirement: Hotkey execution remains host-boundary safe
**Reason**: 该 requirement 已由更严格的 main-thread Hotkey registry 和 injected host input boundary 取代。
**Migration**: 使用 new host-owned input dispatcher；不保留 legacy configuration execution path。

### Requirement: Hotkey configuration supports rotation-defined slots
**Reason**: Rotation-defined slots 已移除，改用 stable Hotkey definitions 和 published-flow references。
**Migration**: 将 compatible slot keys 和 bindings 纯函数映射至 `rotation-hotkeys.json`；忽略无法映射项。
