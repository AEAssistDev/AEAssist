## ADDED Requirements

### Requirement: Rotation unload releases UI host roots
轮换卸载 SHALL 复用统一 `InvocationRegistry`/`InvocationLease`：先 revoke 新 lease，再将重入 close deferred 到最外层调用返回，随后释放 trusted renderer cell。Standard visibility/state/localization SHALL 为宿主值且不得存在 package delegate。仅宿主标量诊断可留存。

#### Scenario: Rotation with author UI reloads repeatedly
- **WHEN** Standard 或 FullCustom Demo 按 profile 配置完成加载、渲染和卸载周期
- **THEN** 每个旧 ALC 弱引用均变得不可达，且 registry/cell/lease/publication/queue/handle 相对空 host 与仅 session baseline 的差分回零

#### Scenario: Timeline and rotation reload independently
- **WHEN** 轮换和时间线固件各自按 profile 配置完成重新加载周期
- **THEN** 两组可收集 ALC 弱引用均被收集，且两个会话均不保留对方的 UI 对象

#### Scenario: UI teardown reports a leak
- **WHEN** 渲染器委托或上下文在有界卸载探测后仍被根引用
- **THEN** 卸载门禁以宿主拥有的标识和清理阶段诊断失败，且不为报告而保留泄漏的外部对象
