# combat-routine-resolver-pipeline Specification

## Purpose


规定有序的 resolver lane、封闭的 resolver 结果，以及确定性的异常处理。它要说清同一 lane 内按什么次序调用、五种结果各自停到哪一层、以及某个 resolver 抛异常时它自己和其他人分别怎么办。
## Requirements

### Requirement: `RotationSession` 拥有有序的 resolver lane
活动的 `RotationSession` SHALL 事务性地注册有序的 Always、GCD、oGCD lane，lane 顺序固定为 `[Always, Gcd, Ogcd]`。同一 lane 内的 resolver SHALL 严格按声明顺序调用，且声明顺序是它唯一的排序键（SHALL NOT 存在显式的数值优先级字段，也 SHALL NOT 需要 tie-break）；重复的键 SHALL 原子拒绝候选的发布。每条 resolver 声明 SHALL 在注册时绑定非空的 `ResolverCallback`；宿主 SHALL 按声明的键查表，直接调用对应的处理函数，作者侧 SHALL NOT 再按 `context.Invocation.Key` 写字符串 switch 做分派。`context.Invocation.Key` 在处理函数调用内恒等于它注册时的键。

#### Scenario: 候选包含重复的 resolver 键
- **WHEN** 注册提交时发现重复的键
- **THEN** 提交失败，且上一份 resolver 目录保持活动

#### Scenario: 作者删掉分派 switch
- **WHEN** 一个 v4 rotation 曾用一个 `Resolve()` 方法，靠 `switch (context.Invocation.Key)` 在十二个键上分派
- **THEN** v5 迁移按预期的调用顺序注册十二条独立的 `.Resolver(key, lane, handler)` 声明（没有数值优先级），并删掉 `Resolve()` 里的 switch

### Requirement: resolver 的结果是封闭的
resolver SHALL 只返回封闭集合 `NoDecision`、`Execute`、`StopLane`、`StopForFrame`、`PlanRequest` 中的一个，SHALL NOT 有第六种取值，也 SHALL NOT 携带延迟的工作。`NoDecision` SHALL 只表示"本 resolver 这一次不决策、继续交给同队列后续的 resolver"；返回值里没有、也 SHALL NOT 新增任何由作者填写的诊断理由字段，宿主诊断只按 resolver 的诊断键记录非 `NoDecision` 的结果。`StopLane` SHALL 只停掉当前 lane；`StopForFrame` SHALL 停掉本帧后续的 resolver；`PlanRequest` SHALL 请求激活一个 plan，宿主 SHALL 按既有的 `PlanRequest` 语义处理（以 `Busy`/`UnknownPlan` 结构化拒绝后按 `NoDecision` 继续，接受之后本帧不再出动作、序列从下一帧接管）；`Execute` SHALL 选出由 catalog 支持、带显式目标与窗口偏好的意图，并停掉本帧后续的 resolver。每一帧 SHALL 最多开始一次游戏动作提交，优先请求、Plan 与 resolver SHALL 汇入同一个 scheduler submission gate。

#### Scenario: GCD resolver 返回 `StopLane`
- **WHEN** 当前 GCD resolver 返回 `StopLane`
- **THEN** 后续 GCD resolver 不再运行，但符合条件的 oGCD lane 仍可运行

#### Scenario: 诗人故意保留一次 proc
- **WHEN** 爆发策略要求保留一个可用的 proc，且此时不应选择任何动作
- **THEN** resolver 返回 `NoDecision` 且不产生任何提交；保留的原因 SHALL NOT 经返回值表达（返回值里没有理由字段），作者要说明只能写在自己的代码或日志里

#### Scenario: 触发规则请求 plan 接管
- **WHEN** resolver 返回 `PlanRequest`，且宿主接受该请求
- **THEN** 本帧不再产生动作提交，plan 序列从下一帧接管；若宿主以 `Busy` 或 `UnknownPlan` 拒绝，则按 `NoDecision` 继续询问同队列后续的 resolver

### Requirement: resolver 的异常处理在调用边界受保护与隔离
宿主调用每条 resolver 时 SHALL 在单次调用边界内进行异常捕获与隔离保护。resolver 回调抛出的任何异常 SHALL NOT 逃逸执行阶段打断整帧主循环。若抛出设置访问异常 `SettingAccessException`，宿主 SHALL 将其归类为设置故障 `SettingFault` 并停用当前轮转；若抛出其他未捕获异常，宿主 SHALL 记录调用失败诊断并作为无决策安全跳过，同队列后续 resolver 继续按顺序运行。

#### Scenario: Resolver 回调抛出未捕获异常
- **WHEN** resolver 的回调抛出未捕获异常
- **THEN** 异常被调用边界捕获隔离且不冒泡逃逸，宿主记录调用失败诊断，同队列后续 resolver 继续按顺序运行

### Requirement: 候选选择只在本地进行
resolver MAY 在内部选择候选，但宿主 SHALL NOT 跨 resolver 比较分数，也 SHALL NOT 暴露通用的意图提交 API。

#### Scenario: 后续 resolver 的内部分数更高
- **WHEN** 较早的 resolver 已经返回 `Execute`
- **THEN** 后续 resolver 不运行，且结果不被替换

### Requirement: resolver 的处理函数在注册时绑定
resolver 声明所绑定的 `ResolverCallback` 为 null 时，该声明 SHALL 在冻结时被拒绝。宿主 SHALL 按 `context.Invocation.Key` 查表分派到对应的处理函数，SHALL NOT 回退到共享的 switch 回调。在 v5 下，一个处理函数因为自己的键被静默解除绑定而永远返回 `NoDecision` 这件事 SHALL 不可能发生。

#### Scenario: 每个声明的键都有对应的处理函数
- **WHEN** 宿主冻结一个 rotation，它的每条 resolver 声明都带非空的处理函数
- **THEN** 每个声明的键都能被分派，且没有任何键会静默地产生永久的 `NoDecision`
