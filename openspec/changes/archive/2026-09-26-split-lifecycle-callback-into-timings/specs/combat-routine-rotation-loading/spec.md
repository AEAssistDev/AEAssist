## MODIFIED Requirements

### Requirement: ACR 回调错误不会打断宿主
宿主 SHALL 在 resolver、dynamic Plan step、NamedCommand、Enter、Exit、Update 与 execution-event 边界捕获异常并映射为有限诊断。每次调用 SHALL receive the current callback context, including the current stable rotation identity, 宿主内部的包会话 key（`PackageSessionKey`）, callback kind/key, activation/step identity when applicable, and execution epoch. resolver fault SHALL 按其声明策略继续或禁用且不得产生部分 intent；Plan step fault SHALL 以 `CallbackFault` Abort 当前 activation；NamedCommand fault SHALL 返回 Rejected；Enter fault SHALL 使 selection 失败并尝试一次 Exit；Exit fault SHALL 继续 stop/close；**Update fault SHALL 跳过本帧并只记诊断，每帧继续尝试——SHALL NOT 因它禁用该 callback 或停用该 rotation**（唯一会停用 rotation 的例外是设置读取出错，见"设置读取出错停用该 rotation"）；execution-event fault SHALL 丢弃该次通知并继续 attempt 状态机。异常 SHALL NOT 离开 Update，且故障 SHALL NOT 发布部分 callback result。

#### Scenario: Exit 抛出异常
- **WHEN** 重载关闭旧 selected rotation 且其 Exit callback 抛出
- **THEN** 宿主记录封闭原因、继续关闭顺序，下一帧主循环仍运行

#### Scenario: Resolver callback throws after constructing a decision
- **WHEN** a resolver throws before returning its decision
- **THEN** the host applies the declared fault policy and publishes no partial intent

#### Scenario: Update 连续抛出两次
- **WHEN** Update callback 在两帧里各抛一次
- **THEN** 宿主记两条诊断，且第三帧仍然调用该 callback（不因异常停用），rotation 保持选中
