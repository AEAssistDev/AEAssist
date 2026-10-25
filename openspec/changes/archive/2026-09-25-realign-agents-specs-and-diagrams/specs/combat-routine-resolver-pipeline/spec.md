## MODIFIED Requirements

### Requirement: Resolver results are closed
Resolver SHALL 只返回封闭集合 `NoDecision`、`Execute`、`StopLane`、`StopForFrame`、`PlanRequest` 中的一个，SHALL NOT 有第六种取值，也 SHALL NOT 携带 deferred work。`NoDecision` SHALL 只表示"本 resolver 本次不决策、继续同队列后续 resolver"；返回值里没有、也 SHALL NOT 新增任何由作者填写的诊断 reason 字段，宿主诊断只按 resolver 的诊断键记录非 `NoDecision` 的结果。`StopLane` SHALL 只停止当前 lane；`StopForFrame` SHALL 停止本帧后续 resolver；`PlanRequest` SHALL 请求激活一个 plan，宿主 SHALL 按既有 `PlanRequest` 语义处理（`Busy`/`UnknownPlan` 结构化拒绝后按 `NoDecision` 继续，接受后本帧不再出动作、序列从下一帧接管）；`Execute` SHALL 选择一个 catalog-backed intent with explicit target/window preference and 停止本帧后续 resolver。每帧 SHALL 最多开始一次 game-action submission，priority request、Plan 和 resolver SHALL 汇入同一 scheduler submission gate。

#### Scenario: GCD resolver 返回 StopLane
- **WHEN** 当前 GCD resolver 返回 StopLane
- **THEN** 后续 GCD resolver 不运行，但 eligible oGCD lane 可运行

#### Scenario: Bard intentionally holds a proc
- **WHEN** burst policy requires preserving an available proc and no action should be selected
- **THEN** the resolver returns `NoDecision` and no submission occurs；保留的原因 SHALL NOT 经返回值表达（返回值里没有 reason 字段），作者要说明只能写在自己的代码或日志里

#### Scenario: 触发规则请求 plan 接管
- **WHEN** resolver 返回 `PlanRequest` 且宿主接受该请求
- **THEN** 本帧不再产生动作提交，plan 序列从下一帧接管；若宿主以 `Busy` 或 `UnknownPlan` 拒绝，则按 `NoDecision` 继续询问同队列后续 resolver
