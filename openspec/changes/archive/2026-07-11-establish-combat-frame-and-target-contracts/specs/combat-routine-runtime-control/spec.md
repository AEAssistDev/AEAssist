## MODIFIED Requirements

### Requirement: CombatRoutine UI exposes runtime control
系统 SHALL 提供启用、暂停、停止、清除、重载、选择当前 rotation 和编辑轻量持久化设置的控制。UI、配置和公共 DTO SHALL NOT 暴露或保存 auto-target。

#### Scenario: 检查运行时控制
- **WHEN** 检查 UI、配置和公共 DTO
- **THEN** 不存在 auto-target 或隐式替换目标的控制

#### Scenario: 用户选择 rotation
- **WHEN** 用户选择已加载 rotation
- **THEN** 选择被保存并成为当前 rotation
