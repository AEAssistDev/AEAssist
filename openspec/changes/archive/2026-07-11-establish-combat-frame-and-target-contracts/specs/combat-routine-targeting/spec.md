## ADDED Requirements

### Requirement: ActionTarget 只支持封闭显式变体
公共 `ActionTarget` SHALL 只包含 `Self`、`LastSelectedHostile`、`LastSelectedPartyMember`、`LastSelectedFriendly`、`PartySlot`、`ObjectId` 和 `Location`。它 SHALL NOT 包含 `Dynamic`、current target、target's target、auto-target、fallback 或宿主对象。

#### Scenario: 检查目标模型
- **WHEN** contract test 反射目标变体
- **THEN** 只存在规定的显式变体

### Requirement: ResolvedActionTarget 冻结解析结果
解析 SHALL 只读取 callback 直接接收的当前 `CombatFrame`。结果 SHALL 只冻结 `ObjectId` 或位置，不得携带来源 frame 身份；`PartySlot` SHALL 冻结当时 occupant 的 `ObjectId`。提交前 SHALL 按当前宿主对象表验证同 `ObjectId` 是否存在且可用；暂时缺失 SHALL 失败，后续同 `ObjectId` 重现 SHALL 可恢复，不同 `ObjectId` SHALL NOT 自动替代。后续验证失败 SHALL NOT 重新解析槽位或重新选择。

#### Scenario: PartySlot 解析后换人
- **WHEN** 原 occupant 离开且槽位被另一实体占用
- **THEN** 原 `ObjectId` 验证失败且不指向新 occupant

### Requirement: 目标解析使用统一动作错误码
目标解析 SHALL 是动作执行流程的一步。失败 SHALL 返回 `ActionExecutionResult.Error(ErrorCode)`；`ErrorCode` SHALL 是稳定、固定、非本地化的字符串 code，至少覆盖 `TargetMissing`、`TargetUnavailable`、`SourceUnavailable` 和 `InvalidTarget`。公共结果 SHALL NOT 包含任意动态错误字符串；宿主 MAY 根据 code 本地化显示文本。系统 SHALL NOT 定义独立的目标失败模型。

#### Scenario: 所需分区不可用
- **WHEN** 解析依赖的 frame 分区整体不可用
- **THEN** 返回 `ActionExecutionResult.Error("SourceUnavailable")`，不改写记忆且不选择替代目标

### Requirement: 几何规则明确
公共几何 SHALL 使用 X/Z 水平面、Y 高度和 yalms；朝向 SHALL 归一化到 `[-pi, pi)`。圆、扇形和矩形 SHALL 包含边界。NaN、Infinity、负尺寸、非法角度或缺失位置 SHALL 返回 `GeometryInvalid`，SHALL NOT clamp 或猜测。

#### Scenario: 实体恰在边界
- **WHEN** 实体 hitbox 与形状边界相切
- **THEN** membership 为 true

## REMOVED Requirements

### Requirement: TargetType is the single target selector enum
**原因**：它混合显式身份与隐式宿主策略。
**迁移**：使用 `ActionTarget` 和 `ObjectId`。

### Requirement: MemApi resolves targets for action execution
**原因**：解析应基于同一 frame。
**迁移**：先解析冻结目标，再由执行能力窄验证。
