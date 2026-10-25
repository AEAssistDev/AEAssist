## REMOVED Requirements

### Requirement: Rotations can register named hotkey slots
**Reason**: 具有 arbitrary utility-action payloads 的 Slots 已由引用 published rotation flows 的 Hotkeys 替代。
**Migration**: 将可识别 slot key 映射至 NamedCommand 或 NamedPlan；丢弃无法映射项。

### Requirement: Hotkey slot state persists per rotation
**Reason**: Rotation setting-folder persistence 已移除。
**Migration**: 通过纯函数映射 compatible enabled/chord values，其余项使用默认值。

### Requirement: Hotkey slots expose lightweight diagnostics
**Reason**: Feature diagnostics 现在报告 registry resolution 和 flow dispatch，而非 slot action payloads。
**Migration**: 使用按 rotation、hotkey、resolved flow 和 accepted/consumed result 键控的 Hotkey diagnostics。
