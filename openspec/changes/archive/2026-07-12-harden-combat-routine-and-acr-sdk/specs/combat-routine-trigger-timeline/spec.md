## ADDED Requirements

### Requirement: Timeline 的生产归属必须明确
active production scheduler SHALL NOT 暴露未配置的 strategy 或 timeline runtime。若 timeline 和 strategy 保留，publication、identity、variable-store lifecycle、stop/reload 和 snapshot SHALL 绑定 current session，并返回真实 runtime value；若当前没有 enabled publication，scheduler snapshot SHALL 明确报告 unavailable，不得填充虚假的 identity、count 或 version。

#### Scenario: 当前没有 timeline publication
- **WHEN** active rotation 没有发布 timeline runtime
- **THEN** scheduler diagnostic 和 snapshot 报告 timeline unavailable，不返回伪造 identity、count 或 version

### Requirement: 重发 timeline 时重置旧 trigger 状态
timeline publication 替换 trigger definition 时，runtime SHALL 丢弃旧 trigger state。旧 publication 的状态 SHALL NOT 抑制或安排 replacement publication 的 trigger。

#### Scenario: 重发后修改 repeat mode
- **WHEN** 同一个 trigger ID 在重发时修改 repeat mode
- **THEN** replacement trigger 使用新的空 state 评估
