## MODIFIED Requirements

### Requirement: ResolvedActionTarget 冻结解析结果
解析 SHALL 只读取 callback 直接接收的当前 `CombatFrame`。每个 package `ActionIntent` 在最终 host validation 前 SHALL 通过同一个 closed target resolver，将 `Self`、所有 last-selected target、`PartySlot`、`ObjectId` 或 `Location` 冻结为对象 ID 或位置；不得以 hostile memory 代替任一其他 target kind。`PartySlot` SHALL 冻结当时 occupant 的 `ObjectId`。提交前 SHALL 按当前宿主对象表验证同 `ObjectId` 是否存在且可用；暂时缺失 SHALL 失败，后续同 `ObjectId` 重现 SHALL 可恢复，不同 `ObjectId` SHALL NOT 自动替代。后续验证失败 SHALL NOT 重新解析槽位或重新选择。

#### Scenario: PartySlot 解析后换人
- **WHEN** 原 occupant 离开且槽位被另一实体占用
- **THEN** 原 `ObjectId` 验证失败且不指向新 occupant

#### Scenario: ACR 指定队友或对象
- **WHEN** ACR intent 使用 `PartySlot`、`LastSelectedPartyMember` 或 `ObjectId`
- **THEN** 宿主只提交对应的冻结对象，或返回封闭目标错误，不得退回 hostile memory
