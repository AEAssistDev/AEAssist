## MODIFIED Requirements

### Requirement: 机制事实只在存在可用观测来源时作为运行时事实
时间轴 SHALL 仅把宿主在当前帧实际采集并发布的事实作为可观测条件。Contracts 扩展了 `CombatEventKind`（含 `CastFinished`、`Headmarker`、`Tether`、`TetherBroken`、`MapEffect`、`DirectorUpdate`、`PlayActionTimeline`、`EventObjectState`、`EventObjectAnimation`、`NpcYell`）与 `TimelinePhaseTriggerKind`（含 `StatusChanged`、`ActorDespawn`、`Headmarker`、`Tether`、`MapEffect`、`DirectorUpdate`、`ActionTimeline`、`AbilityCast` 的 `TimelineCastStage`、`VoiceLine` 的 `YellId`）；定义了这些事件或触发器种类本身 SHALL NOT 被视为在所有运行环境中都具备对应采集源。当前帧或当前环境（如未接线的真机钩子降级期或离线仿真器）没有可用观测来源时，相关条件 SHALL 求值为 `Unknown` 或未触发，验证与能力审计 SHALL 如实报告缺少运行时采集源或未支持，不得伪装成可命中的事实条件或退化为按时间猜跳。

#### Scenario: 事实类型存在但采集源未接线
- **WHEN** 时间轴使用一个已定义、但当前帧事件源不会产生的机制事件条件
- **THEN** 验证或能力审计报告该事实缺少运行时采集源，不将其列为已支持的触发能力

#### Scenario: 历史轴使用宿主未观测信号
- **WHEN** 需求审计发现 MapEffect、TargetIcon 或 Tether 等信号，但宿主没有可靠采集源
- **THEN** 该需求保留为未支持或待证据状态，且不新增可执行的假条件

#### Scenario: 新增信号采集源未接线或降级
- **WHEN** 时间轴使用一个已定义的新增事件信号（如 `MapEffect`、`Headmarker` 或 `Tether`），但当前运行的帧事件源未启用或未采集到该信号
- **THEN** 条件求值保持 `Unknown`、阶段触发器不误触发，且能力审计或验证报告标注该信号在当前环境缺少实时采集源

#### Scenario: 运行时采集源接线后可发布结构化事件
- **WHEN** 宿主帧事件源为某个事件种类（如 `CastFinished`、`StatusApplied`/`StatusRemoved`、`Headmarker`、`Tether`、`MapEffect`、`DirectorUpdate`、`PlayActionTimeline`、`NpcYell`）接入结构化采集并在当前帧发布 `CombatEvent`
- **THEN** 仅该已接线信号作为可观测运行时事实参与帧条件与阶段转移求值，无需通过文本日志猜测代替

## ADDED Requirements

### Requirement: 副本轴阶段图支持扩展边界触发器、期望时长与向后兼容指纹
副本轴 `schedule.phaseGraph` 的 `TimelinePhase` SHALL 支持可选的 `ExpectedDurationMs`（JSON 字段 `expectedDurationMs`）；若声明，值 MUST 为正整数毫秒（`> 0`），非正值 SHALL 在构造或读取阶段被拒绝。阶段触发器 SHALL 支持以下声明与往返读取，且所有计数型触发器 `Occurrence` SHALL 受 `[1, 64]` 上界约束：
- `AbilityCast`（`ability-cast`）可选 `CastStage`（`Start` / `Finish`，默认 `Start`）；
- `VoiceLine`（`voice-line`）支持文本 `Text` 与正整数 `YellId`（`yellId`）至少声明其一；
- `StatusChanged`（`status-changed`）支持 `StatusId`（`> 0`）、`StatusGained`（默认 `true`）、可选 `MinStacks`（`> 0`）与实体过滤；
- `ActorDespawn`（`actor-despawn`）支持 `NameId` / `EntityDataId`（至少声明其一）与 `AllCleared`（默认 `false`）；
- `Headmarker`（`headmarker`）支持 `IconId`（`> 0`）与实体过滤；
- `Tether`（`tether`）支持 `TetherId`（`> 0`）、`Active`（默认 `true`）与实体过滤；
- `MapEffect`（`map-effect`）支持 `MapIndex`（`byte` `0..255`）与 `MapState`（`uint`）；
- `DirectorUpdate`（`director-update`）支持 `DirectorUpdateId`（`> 0`）与可选 `DirectorParam1`（`uint?`）；
- `ActionTimeline`（`action-timeline`）支持 `ActionTimelineId`（`ushort > 0`）与实体过滤。

`TimelineScheduleHash` SHALL 保持既有副本轴的指纹向后兼容：未声明 `ExpectedDurationMs`、使用默认 `CastStage.Start`、未声明 `YellId` 且未使用新增触发器种类的副本轴，其计算出的内容哈希 MUST 与变更前完全一致；显式启用新字段或新触发器种类时，哈希 MUST 随内容确定性变化。

#### Scenario: 旧版副本轴与显式默认值保持相同哈希
- **WHEN** 一份副本轴省略 `expectedDurationMs`、`stage` 与 `yellId`，另一份等价副本轴显式声明 `ability-cast` 的 `stage: "start"`
- **THEN** 两份副本轴均可正常解析，且 `TimelineScheduleHash.Of` 产出完全相同的 16 位十六进制指纹

#### Scenario: 启用新增阶段约束或触发器字段改变指纹并拒绝非法载荷
- **WHEN** 副本轴声明正数 `expectedDurationMs`、`stage: "finish"`、`yellId` 或 `status-changed` / `actor-despawn` / `headmarker` / `tether` / `map-effect` / `director-update` / `action-timeline`
- **THEN** `TimelineScheduleReader` 与 `TimelineDocumentValidator` 接受合法文档并产出区别于旧轴的确定性哈希；若关键 ID 为零、`expectedDurationMs <= 0` 或必填组合缺失，则抛 `FormatException` 拒绝加载
