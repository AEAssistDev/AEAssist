# combat-routine-rotation-loading Delta Specification

## MODIFIED Requirements

### Requirement: Package publication is transactional and atomic
A candidate transaction SHALL privately hold all definitions, metadata, callback registrations, frozen action catalogs, sampler configuration, authoring declarations, Plans, hotkeys, and timeline bindings. It SHALL verify the supported Contracts ABI and required type identity, required and duplicate declarations, catalog validity, and configured capacities. Any ABI, type, catalog, capacity, callback-shape, or declaration validation failure SHALL roll back the whole package-directory candidate; successful commit SHALL atomically publish one complete immutable snapshot and sampler generation while leaving other packages unchanged. The ACR SHALL be treated as a trusted internal DLL; its separate assembly and Contracts dependency SHALL be maintainability and testability boundaries, not a sandbox or adversarial package-security boundary.

#### Scenario: One definition fails preparation
- **WHEN** one definition in a multi-definition package is invalid
- **THEN** all candidate items are rolled back and the current snapshot remains complete

#### Scenario: Required declaration is duplicated
- **WHEN** a candidate publishes more than one declaration for a single required capability
- **THEN** the complete directory candidate is rejected before callbacks or sampler configuration become visible

#### Scenario: Contracts ABI major is incompatible
- **WHEN** the candidate was compiled for an unsupported Contracts ABI major
- **THEN** loading fails with an ABI diagnostic and the production publication remains unchanged

### Requirement: ACR 回调错误不会打断宿主
宿主 SHALL 在 resolver、dynamic Plan step、NamedCommand、Enter、Exit、Reset、BattleUpdate 与 execution-event 边界捕获异常并映射为有限诊断。每次调用 SHALL receive the current callback context, including the current stable rotation identity, `SessionId`, callback kind/key, activation/step identity when applicable, and execution epoch. resolver fault SHALL 按其声明策略继续或禁用且不得产生部分 intent；Plan step fault SHALL 以 `CallbackFault` Abort 当前 activation；NamedCommand fault SHALL 返回 Rejected；Enter fault SHALL 使 selection 失败并尝试一次 Exit；Reset/Exit fault SHALL 继续 stop/close；BattleUpdate fault SHALL 跳过本帧并禁用该 callback 至 reload；execution-event fault SHALL 丢弃该次通知并继续 attempt 状态机。异常 SHALL NOT 离开 Update，且故障 SHALL NOT 发布部分 callback result。

#### Scenario: Exit 抛出异常
- **WHEN** 重载关闭旧 selected rotation 且其 Exit callback 抛出
- **THEN** 宿主记录封闭原因、继续关闭顺序，下一帧主循环仍运行

#### Scenario: Resolver callback throws after constructing a decision
- **WHEN** a resolver throws before returning its decision
- **THEN** the host applies the declared fault policy and publishes no partial intent

### Requirement: 生产包会话只有一个所有者
宿主 SHALL 使用同一生产 owner 处理 candidate preparation、callback registration、catalog sampler publication、atomic replacement、selection、close 与 collectible unload。旧 publication 被替换或删除时，owner SHALL 先阻止其新工作，再清理 resolver cache、named registration、active dynamic plan、pending priority/utility request、attempt、strategy/timeline binding、authoring publication、hotkey held/repeat state 和 renderer cell，最后释放 package root。关闭 SHALL 幂等，且旧 session 的请求、身份或冻结目标 SHALL NOT 迁移到 replacement session。

#### Scenario: 已选 package 被替换
- **WHEN** 新候选成功替换当前 selected rotation
- **THEN** 旧 session 不再持有 scheduler、timeline、authoring、sampler 或 UI callback root，且关闭后可回收
