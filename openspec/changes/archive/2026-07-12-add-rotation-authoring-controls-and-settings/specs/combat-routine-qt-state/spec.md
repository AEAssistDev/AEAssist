## REMOVED Requirements

### Requirement: Rotations can define QT toggles
**Reason**: QT 已由 typed RotationControlPanel 及其 Toggle control 替代。
**Migration**: 在 one-time import 期间将 recognized QT keys 显式映射至 RotationControlPanel control keys；不暴露 QT API。

### Requirement: QT state persists per rotation
**Reason**: Rotation setting folders 已移除，control values 具有 dedicated file ownership。
**Migration**: 将 compatible boolean values 纯函数导入 `rotation-control-panel.json`，忽略无法映射项。

### Requirement: QT state remains minimal
**Reason**: 替代方案支持 typed controls、dynamic schema、layout 和 reconciliation，而非 QT compatibility subset。
**Migration**: Authors SHALL 声明 RotationControlPanel definitions，且 SHALL NOT 依赖 QT style 或 layout metadata。
