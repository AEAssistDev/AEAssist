## REMOVED Requirements

### Requirement: Rotation entries receive a setting folder
**Reason**: Writable paths 赋予 ACRs untyped serialization ownership，并阻止 host validation、migration 和 atomic persistence。
**Migration**: 仅通过 declared ACR private-setting migrations 导入 recognized legacy values；不在 new context 中暴露 path。

### Requirement: Rotation entries can expose minimal settings UI
**Reason**: 包括 `DrawSettings` 在内的 arbitrary settings callbacks 已由 host-generated bool/select/slider/text UI 替代。
**Migration**: 声明 typed ACR private-setting schemas；author Tab 和 `FullCustom` renderer 不属于本 change。

### Requirement: ACR settings remain isolated from host internals
**Reason**: old context 结合 setting-folder 和 scheduling integration，已由更窄的 typed readers、snapshots、registries 和 published flows 替代。
**Migration**: 针对 new authoring contracts 重新编译 ACRs；不保留 compatibility context 或 scheduler escape hatch。
