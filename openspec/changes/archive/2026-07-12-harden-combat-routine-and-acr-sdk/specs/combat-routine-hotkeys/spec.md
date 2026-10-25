## ADDED Requirements

### Requirement: Host input update 分发已发布热键
宿主 SHALL 在 scheduler execution 前运行一个 CombatRoutine hotkey update 阶段，每帧只采集一次 closed input state，评估 active rotation 已发布的 hotkey，并通过作者 UI 共用的 named-flow dispatcher 分发 accepted binding。typing、capture input、paused、stopped、closing 或其他声明的 host context gate 不满足时 SHALL 抑制分发。

#### Scenario: 热键调用 NamedCommand
- **WHEN** active rotation 的 enabled hotkey 出现 press edge 且全部 host context gate 允许
- **THEN** 宿主只通过共享 dispatcher 调用当前 publication 的 named command

#### Scenario: 重载时 chord 仍被按住
- **WHEN** rotation reload 时 enabled chord 仍被按住
- **THEN** release 后再次按下前不得分发 binding
