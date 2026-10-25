## MODIFIED Requirements

### Requirement: 本地 ACR 使用固定 DLL 约定加载
宿主 SHALL 只将 ACR 根目录下名称有效的一级子目录作为候选，并只加载其 `{folderName}.dll`；目录名 SHALL 是单一文件名，不得为空、含路径分隔符、导航段或指向根目录外。宿主 SHALL 不要求 manifest、hash、依赖声明、签名或安全授权。候选 assembly 中 SHALL 恰好有一个可实例化的 `ICombatRoutinePackageEntry`；普通加载、反射、准备或目录校验失败 SHALL 只清理该候选并保留当前 publication。

#### Scenario: 候选目录试图越界
- **WHEN** 候选名称包含导航段或其入口 DLL 解析到 ACR 根目录外
- **THEN** 宿主拒绝该候选且不加载任何程序集

#### Scenario: 合法本地 DLL 没有 manifest
- **WHEN** 目录和 DLL 命名符合固定约定且 DLL 不包含 manifest
- **THEN** 宿主仍按 entry 和定义校验准备候选

### Requirement: Reload cleans active rotation state
package 目录 SHALL 是唯一事务边界；目录内全部 rotation definition、callback 与 publication SHALL 原子 commit，任一失败 SHALL 整目录回滚。单 package reload SHALL make-before-break。`ReloadAll` SHALL 先独立 prepare 全部扫描目录且不修改 production，再构造一个完整 snapshot：成功目录使用新 candidate，失败目录保留同目录旧 publication（没有旧值则不发布），缺失目录删除；宿主 SHALL 只执行一次原子 snapshot swap，reader 不得观察逐目录中间状态，随后才关闭被替换或删除的 session。

#### Scenario: 全量重载包含失败候选
- **WHEN** 一个 package 准备失败而另一个 package 准备成功
- **THEN** 失败 package 保留旧 publication，成功 package 被替换，二者互不污染

#### Scenario: ReloadAll 提交期间读取
- **WHEN** 多个目录均准备完成且 reader 与 commit 并发
- **THEN** reader 只观察完整旧 snapshot 或按上述规则构造的完整新 snapshot

#### Scenario: package 目录已删除
- **WHEN** 全量扫描不再发现当前已发布 package 的目录
- **THEN** 新 snapshot 不含该 package，且其 session 按统一关闭顺序释放

### Requirement: ALC 解析私有依赖并只共享稳定边界
每个 candidate SHALL 使用独立 collectible ALC。`Load` 对精确的 Contracts 简单名称 SHALL 返回 Default 实例；对 `System.*`、`Microsoft.*`、`netstandard` 和 `mscorlib` SHALL 返回 `null`；不得从 package 目录加载这些 BCL/runtime 名称。package-local assembly 若声明 `AEAssist4`、`AEAssist4.*`、`Dalamud`、`Dalamud.*` 或伪装成 Contracts SHALL 被显式拒绝且不得 resolver fallback。其余 managed/native 私有依赖才 SHALL 由 `AssemblyDependencyResolver` 从该目录解析。

#### Scenario: ACR 引用 Core
- **WHEN** candidate 依赖 `AEAssist4` Core assembly
- **THEN** 依赖解析失败且 candidate 不影响当前生产 session

#### Scenario: 两个 package 使用不同私有依赖版本
- **WHEN** 两个候选目录各自包含同名依赖的不同版本
- **THEN** 每个 ALC 从自身目录解析版本且不会共享具体实现类型身份

#### Scenario: 请求 BCL assembly
- **WHEN** ALC 收到 `System.Collections` 加载请求
- **THEN** `Load` 返回 null，由运行时解析 Default BCL 类型身份

#### Scenario: package-local DLL 使用宿主名称
- **WHEN** package 目录包含并引用简单名称 `Dalamud` 或 `AEAssist4.Helper`
- **THEN** candidate 以 ForbiddenAssemblyName 失败且当前 publication 不变

### Requirement: 生产包会话只有一个所有者
宿主 SHALL 使用同一生产 owner 处理 candidate preparation、callback registration、atomic replacement、selection、close 与 collectible unload。旧 publication 被替换或删除时，owner SHALL 先阻止其新工作，再清理 resolver cache、named registration、active plan、pending utility、attempt、strategy/timeline binding、authoring publication 和 renderer cell，最后释放 package root。

#### Scenario: 已选 package 被替换
- **WHEN** 新候选成功替换当前 selected rotation
- **THEN** 旧 session 不再持有 scheduler、timeline、authoring 或 UI callback root，且关闭后可回收

### Requirement: ACR 回调错误不会打断宿主
宿主 SHALL 在 resolver、PlanStep、NamedCommand、Enter、Exit、Reset、BattleUpdate 与 execution-event 边界捕获异常并映射为有限诊断。resolver fault SHALL 禁用该 resolver 至 reload 并终止本帧决策；PlanStep fault SHALL Abort 当前 plan；NamedCommand fault SHALL 返回 Rejected；Enter fault SHALL 使 selection 失败并尝试一次 Exit；Reset/Exit fault SHALL 继续 stop/close；BattleUpdate fault SHALL 跳过本帧并禁用该 callback 至 reload；execution-event fault SHALL 丢弃该次通知并继续 attempt 状态机。异常 SHALL NOT 离开 Update。

#### Scenario: Exit 抛出异常
- **WHEN** 重载关闭旧 selected rotation 且其 Exit callback 抛出
- **THEN** 宿主记录封闭原因、继续关闭顺序，下一帧主循环仍运行
