## ADDED Requirements

### Requirement: Package 生命周期诊断仅包含宿主纯值
系统 SHALL 以有界宿主记录描述 manifest 验证、candidate、publication、invocation、close 和 unload 结果。记录 SHALL 只包含稳定 identity、`SessionId`、phase、reason、时间和计数，SHALL NOT 保留异常、delegate、package value、反射对象、assembly 或 ALC。

#### Scenario: Candidate prepare 失败
- **WHEN** candidate 失败而 current publication 继续服务
- **THEN** 诊断记录失败阶段、原因和 current 未改变

### Requirement: Invocation 异常在边界内映射
唯一 invocation registry SHALL 在 callback 边界内把异常映射为宿主纯值结果。registry、lease、publication 和诊断 SHALL NOT 保留异常、package string、返回负载或 callback delegate 的额外副本。

#### Scenario: Package-defined exception
- **WHEN** callback 抛出 package-defined exception
- **THEN** 对外结果只含宿主 reason，session 仍可在 revoke 后卸载

### Requirement: Close 诊断反映协作状态
close 诊断 SHALL 记录请求、revoke、deferred、最外层 lease release 和 unload 请求。它 SHALL NOT 把协作等待解释为强制 timeout，也 SHALL NOT 在仅调用 `Unload` 后宣称 ALC 已回收。

#### Scenario: 重入 close
- **WHEN** callback 内关闭自身 session
- **THEN** 诊断记录 deferred，并在最外层 invocation 返回后记录一次清理

### Requirement: Unload 测试报告可观察结果
unload 测试 SHALL 报告稳定 identity、`SessionId`、弱引用类别和宿主基线计数，不得解引用弱目标。回收尝试次数 SHALL 由测试配置提供。

#### Scenario: Callback cell 未回收
- **WHEN** 配置的回收尝试结束后弱引用仍存活
- **THEN** 测试以 session、类别和宿主计数失败，不存储目标对象
