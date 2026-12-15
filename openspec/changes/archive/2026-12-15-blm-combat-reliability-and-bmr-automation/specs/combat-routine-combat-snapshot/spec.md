## ADDED Requirements

### Requirement: 战斗快照提供零分配只读世界提示
`ICombatFrame` 与 `CombatFrame` SHALL 以零堆分配的只读值类型公开 `WorldHints` 分区，在不破坏既有 ABI 主构造器签名与稳态帧 `0 B/update` 约束的前提下，向包侧回调透传外部世界机制摘要（包括 `MaxCastTimeMs`、`NextDowntimeInMs`、`NextVulnerableInMs`、`ImminentSpecialMode`、`ForbiddenDirectionsActive` 及位移/站位安全标记）。当外部机制来源未加载、当前处于 PvP 或来源不提供提示时，`WorldHints` SHALL 报告为不可用（缺失/默认安全值），不得伪造有限倒计时或虚假禁令。

#### Scenario: 外部机制来源可用时透传世界提示
- **WHEN** 当前处于进行中的 PvE 副本帧且外部机制插件已加载并提供读条时限与停手倒计时
- **THEN** 包侧回调在 `ICombatFrame.WorldHints` 上读取到与宿主当前帧一致的 `MaxCastTimeMs` 与 `NextDowntimeInMs` 等标量，且读取过程产生 `0 B` 托管堆分配

#### Scenario: 外部机制来源不可用时安全降级
- **WHEN** 外部机制插件未安装、未启用或当前不在支持提示的副本环境中
- **THEN** `ICombatFrame.WorldHints` 标记为不可用且各倒计时/时限字段保持 `null` 或非阻断默认值，ACR 照常按本地规则运行

### Requirement: 副本通关状态如实标记为 Complete
宿主采集 `EncounterSnapshot.DutyState` 时 SHALL 基于客户端实时副本完成状态（如 `IDutyState.IsDutyCompleted`）判定通关，使副本（含四人本尾王、讨伐歼灭战及大型任务）在结算完成瞬间即使玩家尚未离开副本区域，帧快照中的 `Encounter.DutyState` 也如实报告为 `DutyState.Complete`。

#### Scenario: 副本尾王击杀通关但玩家仍在副本内
- **WHEN** 玩家在四人迷宫或讨伐副本中击败最终首领、客户端已触发副本完成标志，但玩家尚未退出副本地图（`TerritoryId != 0`）
- **THEN** 当前帧的 `Encounter.DutyState` 报告为 `DutyState.Complete`，脱战准备分支（如 `Pull`）据此立即停用
