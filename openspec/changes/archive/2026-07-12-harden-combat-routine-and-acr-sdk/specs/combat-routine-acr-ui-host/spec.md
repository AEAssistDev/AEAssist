## MODIFIED Requirements

### Requirement: FullCustom 是本地包 renderer
FullCustom SHALL 使用当前本地 ACR package 声明的 raw ImGui renderer，不增加签名、白名单、授权或沙箱机制。宿主 SHALL 在作者区域外提供返回、诊断和 reload。renderer 抛出异常时，宿主 SHALL 捕获异常、记录有限诊断、停用当前 renderer 并显示 fallback；combat execution 和宿主 UI 主循环 SHALL 继续运行。

#### Scenario: Renderer 抛出异常
- **WHEN** visible FullCustom renderer 抛出异常
- **THEN** 当前 renderer 被禁用并显示宿主 fallback，异常不离开宿主 UI 绘制边界，combat execution 继续

### Requirement: UI capability 使用统一封闭分发
context SHALL 只提供 published values 的读取，以及 control、setting、host preference、named command、named plan、reload、diagnostics 的封闭 request。Standard Button、hotkey 和 FullCustom 的 named request SHALL 使用同一个当前 publication 分发器。context 仅在当前 renderer callback、主线程和 active session 内有效；过期或 closing context SHALL 快速返回拒绝结果且不得改变状态。

#### Scenario: FullCustom 调用当前 NamedPlan
- **WHEN** FullCustom renderer 请求当前 rotation 已登记的 NamedPlan
- **THEN** 宿主通过共享分发器提交该请求，或返回封闭拒绝结果

#### Scenario: 保留旧 context
- **WHEN** renderer 返回后再次使用其 context
- **THEN** request 快速失败且不改变状态
