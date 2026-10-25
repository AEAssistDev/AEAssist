## ADDED Requirements

### Requirement: 契约演化只做加法
`AEAssist4.CombatRoutine.Contracts` 由宿主 ALC 按 simple name 共享**唯一类型身份**，因此已编译的 ACR DLL 在运行期绑定到的就是宿主的当前契约；ABI 版本只用于日志诊断，不构成加载门禁。契约 SHALL 因此只允许**加法**演化：新增类型、新增枚举值、新增静态方法与重载、给宿主实现而作者只消费的接口（`ICombatFrame` / `ICombatRoutineHostAbilities` / `ICallbackContext` 等）加成员、给作者只读的形状加具名 `init` 属性，SHALL NOT 要求 ACR 状态类实现新的接口成员。

契约 SHALL NOT：删除或修改任何既有公开成员的签名；改动 delegate 的 `Invoke` 签名；给作者实现的接口（`IRoutinePackage` / `ICombatRoutinePackageHost` / `ICustomUiTab`）增加抽象成员；改动作者会构造的值的**主构造器**；改动既有枚举成员的值。给作者只读的形状补字段 SHALL 用不进主构造器的具名 `init` 属性，使旧的构造函数与生成的 `Deconstruct` 签名保持不变。

仓库 SHALL 用一条可执行的表面快照测试守住这条规则：它反射契约程序集的公开成员（含 record 生成的 `Deconstruct`、`Equals`、`PrintMembers`、相等运算符）并与入库的基线逐行比对。删除、改签名或改动主构造器 SHALL 使该测试失败；纯加法 SHALL 要求显式更新基线，使"扩大了 ABI 面"这件事在 diff 里可见。ABI 版本号 SHALL 与之对应：加法升 minor，删改升 major；`ContractsAbiVersion.IsSupportedBy` 的 `Major` 相等且包 `Minor <=` 宿主 `Minor` 语义即表达"旧包在新宿主上照跑、按新契约编译的包要求新宿主"。

#### Scenario: 加法改动后旧包照常加载
- **WHEN** 宿主把新契约（新增类型、枚举值与作者只读形状上的具名 init 属性）与一份按旧契约编译的 ACR DLL 一起加载
- **THEN** 旧包照常完成加载与回调派发，其未引用的新成员不产生任何影响；ABI 版本差异最多写一条 Warning

#### Scenario: 破坏性改动被表面快照阻断
- **WHEN** 有人删除一个公开成员、改动签名，或把某个作者只读形状的具名 init 属性挪成主构造参数
- **THEN** 表面快照测试失败并指出具体缺了哪一行（含"主构造器变了所以 `Deconstruct` 跟着变"这种形态），改动必须在同一提交里被显式确认

#### Scenario: 给作者实现的接口加成员被判定为破坏
- **WHEN** 有人给 `IRoutinePackage` 这类由 ACR 实现的接口增加抽象成员
- **THEN** 该改动被视为破坏性演化，必须按 major 升版并在变更说明里登记，因为按旧契约编译的包会在宿主枚举类型时抛 `TypeLoadException` 并导致整目录加载失败
