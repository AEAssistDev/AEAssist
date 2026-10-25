## MODIFIED Requirements

### Requirement: 目标解析使用统一动作错误码
目标解析 SHALL 是动作执行流程的一步。失败 SHALL 返回 `ActionExecutionResult.Error(ErrorCode)`；`ErrorCode` SHALL 是封闭、稳定、与显示文本解耦的错误码枚举，至少覆盖 `TargetMissing`、`TargetUnavailable`、`SourceUnavailable` 和 `InvalidTarget`。公共结果 SHALL 只携带成功标志、该枚举值与尝试 id，SHALL NOT 包含任意动态错误字符串；宿主 MAY 根据 code 本地化显示文本。系统 SHALL NOT 定义独立的目标失败模型。

#### Scenario: 所需分区不可用
- **WHEN** 解析依赖的 frame 分区整体不可用
- **THEN** 返回 `ActionExecutionResult.Error(ErrorCode.SourceUnavailable)`，不改写记忆且不选择替代目标

### Requirement: Action kinds are executable through one action model
The system SHALL express spell, item, potion, and virtual actions through one executable action model: actions SHALL be referenced by `ActionCatalogKey`, labelled by `ActionKind` and dispatched on `ActionLane`, without reintroducing spell-only naming at call sites.

#### Scenario: Potion action executes
- **WHEN** an action carrying `ActionKind.Potion` is executed
- **THEN** MemApi uses item execution semantics and does not run spell-only unlock or level checks
