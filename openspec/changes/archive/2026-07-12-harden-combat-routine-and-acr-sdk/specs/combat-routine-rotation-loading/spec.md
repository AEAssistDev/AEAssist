## ADDED Requirements

### Requirement: 本地 ACR 使用固定 DLL 约定加载
宿主 SHALL 将 ACR 根目录下每个一级文件夹视为一个候选 package，并只尝试加载 `{folderName}/{folderName}.dll`。宿主 SHALL 不要求 manifest、文件 hash、声明式 dependency list、签名或安全授权。候选 assembly 中 SHALL 恰好有一个可实例化的 `ICombatRoutinePackageEntry`；普通加载、反射或准备失败 SHALL 清理 candidate 并保留当前 publication。

#### Scenario: 本地 DLL 没有 manifest
- **WHEN** 一个符合目录和 DLL 命名约定的本地 ACR DLL 不包含 manifest
- **THEN** 宿主仍尝试加载它，并根据 entry 准备结果发布或记录普通加载失败

### Requirement: ALC 解析私有依赖并共享宿主类型
每个 candidate SHALL 使用 collectible ALC。它 SHALL 将 `AEAssist4.CombatRoutine.Contracts`、BCL 和宿主共享程序集复用 Default 上下文中的实例，并使用标准 package-local 解析方式加载 ACR 私有 managed/native dependency。关闭 session 时，宿主 SHALL 等待已开始 callback 返回、释放 package root 后再请求 ALC unload。

#### Scenario: ACR 使用私有依赖
- **WHEN** 本地 ACR DLL 引用了 package 目录中的私有 dependency
- **THEN** collectible ALC 能解析该 dependency，且 package 重载关闭后旧 ALC 仍可回收

### Requirement: 生产包会话只有一个所有者
宿主 SHALL 使用同一套生产实现处理 candidate preparation、callback registration、atomic replacement、selection、close 和 collectible unload。旧 publication 卸载时，宿主 SHALL 在释放包引用前清理其 scheduler 状态，包括 resolver cache、named registration、active plan、pending utility 和 attempt。

#### Scenario: 已选中的包被重载替换
- **WHEN** 已选 package 成功重载并替换 publication
- **THEN** active scheduler 不再持有旧 resolver、named flow、plan、attempt 或 callback root

### Requirement: ACR 回调错误不会打断宿主
宿主 SHALL 在 resolver、Enter、Exit、Reset、BattleUpdate、execution-event 和 FullCustom renderer 的回调边界捕获 ACR 异常。宿主 SHALL 保留有限诊断，并按回调类型禁用当前 resolver、结束当前流程或显示 UI fallback；异常 SHALL NOT 离开 `IFrameworkUpdate` 或宿主 ImGui 绘制循环。宿主关闭 active rotation 前 SHALL 尝试调用 Exit。

#### Scenario: 旧 rotation 的 Exit 抛出异常
- **WHEN** 重载时旧 selected rotation 在 Exit callback 中抛出异常
- **THEN** 宿主记录有限生命周期诊断，继续完成可安全进行的清理，且下一帧宿主主循环仍正常运行

### Requirement: 生命周期和热路径代码可直接审查
包加载/关闭、callback lease、每帧调度、frame 双缓冲、attempt/plan 状态和持久化恢复的实现 SHALL 按阶段组织。状态检查、状态写入、诊断记录和资源释放不得压缩在难以审查的单行表达式中。实现 SHALL 为状态转换、异常隔离、释放顺序、buffer 有效期和 recovery fallback 提供简体中文注释；简单赋值和显而易见的 getter 不要求注释。

#### Scenario: Reviewer 阅读 session 关闭代码
- **WHEN** reviewer 查看 package session 的关闭与 ALC unload 实现
- **THEN** 可以从具名阶段和简体中文说明直接确认“拒绝新 callback、等待已开始 callback、释放 package root、请求 unload”的顺序
