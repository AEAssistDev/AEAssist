## ADDED Requirements

### Requirement: Host preference catalog 封闭且强类型
V1 catalog SHALL 定义明确 key、type、default、range 和 consumption point。未知 key SHALL 返回 `UnknownPreference`，不得提供 string property bag 或 object value。

#### Scenario: 请求未知 preference
- **WHEN** ACR 读取 catalog 外 key
- **THEN** 返回 UnknownPreference

### Requirement: Preference 修改由用户或宿主发起
Host preference SHALL 通过宿主 UI 或宿主策略修改并执行 range/capability 校验。公共契约 SHALL NOT 提供 recommendation callback、applicability callback 或 package delegate。

#### Scenario: 值超出安全范围
- **WHEN** 用户提交越界值
- **THEN** 值被 clamp 或拒绝，当前有效值保持可用

### Requirement: Private settings 复用共享 UI component schema
ACR SHALL 使用与 Control Panel 和 ACR page 相同的 closed host component schema 定义 bool/select/slider/text setting。schema 只包含宿主纯值，不得包含 formatter、renderer、predicate 或 arbitrary object。宿主 SHALL 发布 frame-bound typed snapshot。

#### Scenario: UI 修改 setting
- **WHEN** frame N 接受有效修改
- **THEN** frame N 仍读取旧值，frame N+1 读取新值

### Requirement: Settings migration 为纯函数
preference 与 private settings SHALL 按稳定 owner/key/type/version reconciliation。旧 payload 迁移 SHALL 为纯函数；失败时使用 backup/default，不维护 ledger、fingerprint 或 quarantine。

#### Scenario: 旧 setting 无法转换
- **WHEN** migration 无法产生有效 typed value
- **THEN** 该 key 使用 current default
