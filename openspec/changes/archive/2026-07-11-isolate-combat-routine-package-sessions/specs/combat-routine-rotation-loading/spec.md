## MODIFIED Requirements

### Requirement: ACR folders follow folder-name equals DLL-name rule
加载器仅在 package 目录包含同名 DLL 和 manifest 时 SHALL 考虑该目录。宿主 SHALL 在执行包代码前确认 manifest 有效、声明路径位于 package root 且文件完整。

#### Scenario: Package 文件有效
- **WHEN** 目录包含同名 DLL、manifest 和完整声明文件
- **THEN** package 可进入候选加载

#### Scenario: 路径或完整性无效
- **WHEN** 声明文件越出 package root 或完整性校验失败
- **THEN** 宿主在执行包代码前拒绝候选

### Requirement: ACR loading is isolated per folder
每个已接受 package SHALL 拥有一个 manifest、一个 package entry、一个唯一 `SessionId` 和一个 collectible ALC。entry MAY 在一个事务中声明多个 rotation definitions；稳定 identity SHALL 为 `PackageId + RotationId`。单项失败 SHALL 回滚整个候选，不得部分发布。系统 SHALL NOT 另设 generation。

#### Scenario: 同一 DLL 发布多个 rotations
- **WHEN** entry 声明多个有效且 ID 唯一的 definitions
- **THEN** 宿主以一个 session 和一个不可分割 publication 发布它们

### Requirement: Rotation metadata is available
每个已发布 definition SHALL 以宿主不可变值暴露 metadata，并以稳定 `(PackageId, RotationId)` 关联。metadata SHALL NOT 暴露 implementation type、entry、delegate 或 ALC。

#### Scenario: 显示多个 definitions
- **WHEN** package 发布多个 rotations
- **THEN** 宿主可按稳定 identity 分别显示 metadata

### Requirement: Current rotation can be selected
runtime SHALL 使用稳定 `(PackageId, RotationId)` 表达 rotation。manifest MAY 提供 legacy key mapping；有效 mapping SHALL 作为纯值结果暴露，重复或歧义 mapping SHALL 报告不可用但 SHALL NOT 阻止 package definitions publication。本 change SHALL NOT 读写 selection/settings store。

#### Scenario: Legacy mapping 歧义
- **WHEN** 一个 legacy key 对应多个稳定 identities
- **THEN** mapping 结果报告歧义，definitions 仍可发布

### Requirement: Reload cleans active rotation state
reload SHALL 使用 make-before-break。候选 SHALL 在 current 保持可用时完成准备；候选失败 SHALL NOT 改变 current。成功后宿主 SHALL 原子 swap 完整 publication，revoke 旧 session 的新 lease，并在已有 invocation 返回后关闭旧 session。

#### Scenario: 候选失败
- **WHEN** candidate 加载或 prepare 失败
- **THEN** candidate 被关闭，current publication 连续可用

#### Scenario: 候选成功
- **WHEN** candidate prepare 完成并原子 swap
- **THEN** 读取者只见完整旧 snapshot 或完整新 snapshot

### Requirement: Rotation loading binds authoring services
所有 package callback SHALL 注册到唯一 host-owned registry。调用前 SHALL 按 callback ID、kind、owner `SessionId`、phase、capability 和 revoke 状态取得 `InvocationLease`，并在 `finally` 释放。lease SHALL NOT 租赁、验证或控制 `CombatFrame`；callback SHALL 直接接收当前 frame 并在返回前完成读取。scheduler drain、FIFO 和队列所有权不属于本能力。

#### Scenario: 获取 callback lease
- **WHEN** 宿主调用 package callback
- **THEN** registry 验证 session 所有权与 revoke 状态，调用结束后释放 lease

#### Scenario: Callback 抛出异常
- **WHEN** callback 抛出 package-defined exception
- **THEN** 边界返回宿主纯值失败且不保留异常或 package value

### Requirement: Load diagnostics are retained
宿主 SHALL 以有界纯值记录 candidate、publication、invocation、close 和 unload 结果。记录 SHALL 使用稳定 identity、`SessionId`、phase、reason 和计数，SHALL NOT 保留异常、delegate、反射对象、assembly 或 ALC。

#### Scenario: Reload 失败
- **WHEN** candidate 失败而 current 保持可用
- **THEN** 诊断记录候选原因和 current 未改变

## ADDED Requirements

### Requirement: Manifest validation exposes safe outcomes
manifest SHALL 声明 package identity、kind、entry、definitions、依赖和完整性信息。宿主 SHALL 在执行代码前验证 schema、package-root containment、声明文件完整性和 contract 共享安全，并 SHALL 限制 managed/native 依赖解析到批准来源。公共契约 SHALL NOT 固化 BOM、Windows file handle 或完整 `AssemblyName` 匹配算法。

#### Scenario: 未声明依赖
- **WHEN** package 请求未声明或 package root 外的依赖
- **THEN** 解析失败且不回退到任意系统搜索位置

### Requirement: Package publication is transactional and atomic
候选事务 SHALL 私有保存全部 definitions、metadata 和 callback registrations。任何验证失败 SHALL 整体回滚；成功 commit SHALL 原子发布完整不可变 snapshot，并保持其他 package 不变。

#### Scenario: 单项 prepare 失败
- **WHEN** 多 definition package 中一项无效
- **THEN** 所有候选项回滚，current snapshot 保持完整

### Requirement: Stable identities are independent of sessions
`PackageId` 与 `RotationId` SHALL 构成稳定 identity；`SessionId` SHALL 唯一标识一次加载。文件夹、程序集名、类型名、显示名、版本、顺序和 `SessionId` SHALL NOT 进入稳定 identity。

#### Scenario: Reload 相同 package
- **WHEN** 相同稳定 identity 被新 session 发布
- **THEN** rotation identity 不变，旧 session lease 被 revoke

### Requirement: All package callbacks use one host invocation registry
唯一 registry SHALL 拥有所有 package callback cells 和 lease 状态。close SHALL 立即拒绝新 lease；callback 内请求 close SHALL 延迟清理到该 session 最外层 lease 返回。不得建立旁路 callback registry。

#### Scenario: Callback 内关闭自身 session
- **WHEN** callback 重入宿主并请求 close
- **THEN** 新 lease 被拒绝，清理在最外层 invocation 返回后执行一次

### Requirement: Close releases package roots before unload
close SHALL 幂等地 revoke 新调用、等待已有 lease 返回、释放 callback cells、entry 和 publication 引用，再请求 collectible ALC unload。同步 callback SHALL NOT 被强制抢占。`Unload` 完成调用 SHALL NOT 等同于已同步回收。

#### Scenario: Callback 尚未返回
- **WHEN** close 时仍有活动 lease
- **THEN** session 保持 closing 且资源继续有效，直到 invocation 返回

### Requirement: Collectible unload is verified without fixed product counts
自动化测试 SHALL 使用弱引用和宿主基线计数验证失败候选与被替换 session 可回收。GC/finalizer 重试次数 SHALL 来自测试配置，SHALL NOT 成为产品契约。

#### Scenario: 旧 session 被替换
- **WHEN** 新 publication swap 且旧 invocation 全部返回
- **THEN** 测试最终观察旧 ALC、entry、session 和 callback cell 不再被宿主强引用
