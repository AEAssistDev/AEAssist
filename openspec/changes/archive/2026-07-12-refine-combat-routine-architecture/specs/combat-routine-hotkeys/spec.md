## MODIFIED Requirements

### Requirement: Hotkey context 由宿主状态判断
宿主 SHALL 使用当前 input、focus、typing、runtime enabled/paused/stopped、combat、job、territory 与 target kind 判断 binding 是否可用。声明 SHALL 只包含宿主实际执行的封闭 context 条件；package callback、live query 及宿主无法兑现的条件字段 SHALL NOT 存在。combat-only binding 仅在 runtime enabled、未 pause、未 stop 且 in-combat 时可分派。

#### Scenario: 离开战斗
- **WHEN** combat-only chord 产生 press edge 但当前不在战斗
- **THEN** 宿主不分派且该 edge 不在进入战斗后重放

### Requirement: Priority、消费和预算由宿主限制
priority、repeat delay/interval、每帧 evaluation 与 invocation 数量 SHALL 由 profile 封闭范围校验或 clamp。冲突全序 SHALL 为：priority 降序；满足条件数降序；chord modifier 数降序；chord key 数降序；`PackageId`、`RotationId`、`hotkeyKey` 按 ordinal 升序；最后 registration sequence 升序。消费仅为 `ConsumeOnDispatch|ConsumeOnAccepted`；Rejected 继续下一候选，单 edge 对同 binding 至多一次。

#### Scenario: 首个 ConsumeOnAccepted 候选被拒绝
- **WHEN** 排序第一的 candidate 返回 Rejected
- **THEN** 宿主继续尝试下一候选，直到 Accepted 或预算耗尽

#### Scenario: 两个候选完全冲突
- **WHEN** priority 与 specificity 相同
- **THEN** 稳定 registration order 的首个候选先执行，结果不受集合迭代顺序影响

### Requirement: Hotkey repeat is edge-based and bounded
不允许 repeat 的 binding SHALL 仅在 press edge 分派。允许 repeat 的 binding SHALL 在初始 edge 后等待宿主限制的 delay，再按宿主限制的 interval 产生 repeat；release、focus loss、capture、pause、stop、disable、reload 或 context 失效 SHALL 清除 held/repeat 状态，恢复时不得合成 edge。

#### Scenario: pause 时按键持续按住
- **WHEN** chord 在 pause 前按下并保持到 resume
- **THEN** resume 不分派 edge 或 repeat，必须 release 后再次按下
