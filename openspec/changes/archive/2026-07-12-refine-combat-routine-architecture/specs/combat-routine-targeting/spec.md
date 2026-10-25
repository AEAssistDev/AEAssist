## MODIFIED Requirements

### Requirement: ResolvedActionTarget 冻结解析结果
目标解析 SHALL 只读取 callback 直接收到的当前 `CombatFrame`，并只冻结 `ObjectId` 或有限位置；`PartySlot` SHALL 冻结解析时 occupant 的 `ObjectId`。`ObjectId` 值 `0` SHALL 表示缺失/非法身份，不得表示 self、current target 或自动选择。提交前 SHALL 直接以当前 live 宿主对象表最终验证同一非零 `ObjectId` 的存在、可用性和动作约束；失败 SHALL NOT 重新解析槽位、恢复为 frame 对象或选择替代目标。位置目标 SHALL 最终验证数值有限且符合动作约束。

#### Scenario: PartySlot 解析后换人
- **WHEN** 原 occupant 离开且槽位被另一实体占用
- **THEN** 冻结的原 `ObjectId` 验证失败且不指向新 occupant

#### Scenario: 显式 ObjectId 为零
- **WHEN** package 提交 `ActionTarget.ObjectId(0)`
- **THEN** 解析返回 InvalidTarget 且不将其解释为任何隐式目标

#### Scenario: frame 后 live 对象失效
- **WHEN** frame 中目标有效但提交前 live 对象表已不存在该 `ObjectId`
- **THEN** 最终验证失败且本次提交不调用游戏动作 API
