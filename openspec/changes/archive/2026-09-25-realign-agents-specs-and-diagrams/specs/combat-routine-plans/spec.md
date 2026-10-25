## MODIFIED Requirements

### Requirement: Plan is an immutable ordered sequence
RotationSession SHALL 注册 immutable Plan，step 的决策结果 SHALL 封闭为 `Wait`、`Execute`、`Complete`、`Skip`、`Abort` 五种且按声明顺序推进：`Wait` 保持当前 step，`Execute` 提交一个意图，`Complete` 推进到下一步，`Skip` 跳过本步，`Abort` 携带 `PlanAbortReason` 终止整个 plan。Plan SHALL NOT 动态生成 step、分支为通用工作流或自动激活。每个 `PlanDefinition` SHALL 携带自己的 `PlanStepCallback`；宿主 SHALL 按激活的 plan 直接调用其 callback，作者侧 SHALL NOT 在单一共享 callback 内按 plan key 写字符串 switch 分派，也 SHALL NOT 依赖 step key 前缀约定（如 `"custom."`）来区分 step 类型。`PlanStepDeclaration` SHALL 保持既有字段不变（不引入 action 字段）；step 的实际动作始终由该 plan 的 callback 在 `Execute` 时返回的 `ActionIntent` 决定，需要动态解析的动作（如 Bard 当前歌曲）由 callback 用 ACR 内部数据结构表达，SHALL NOT 使用字符串哨兵。

#### Scenario: Wait 条件尚未满足
- **WHEN** active Plan 到达 Wait step 且条件为 false
- **THEN** Plan 保持该 step，且不创建 attempt

#### Scenario: Dynamic action resolved by callback without sentinel
- **WHEN** a Bard opener step needs to execute whichever song is currently active
- **THEN** the plan callback resolves the song action at execute time from its own typed step data, without any `"$song"`-style sentinel string in the rotation source
