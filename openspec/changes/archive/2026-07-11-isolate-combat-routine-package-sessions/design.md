## 背景

package 是依赖隔离和卸载单元，rotation definition 是选择单元。同一 DLL 可提供多个 definitions，但它们必须随同一个 session 事务发布和关闭。

## 目标 / 非目标

**目标：**

- 定义稳定 identity、唯一 `SessionId` 和 collectible ALC 生命周期。
- 实现事务 publication 与 make-before-break reload。
- 统一 callback registry、`InvocationLease`、revoke、close 和 unload。
- 提供简洁、可观察的 manifest 与诊断结果。

**非目标：**

- 拥有 scheduler drain、FIFO 或工作队列顺序。
- 让 lease 控制 `CombatFrame`。
- 拥有 selection/settings store 或 frame/action 能力。

## 决策

### 1. Package session 是隔离单元

一个 manifest、package entry、宿主生成且不复用的 `SessionId` 和 collectible ALC 构成 session。entry 可在一次事务中提交多个 definitions；任一 definition 无效则候选事务整体失败。稳定 identity 为 `(PackageId, RotationId)`，显示名、文件名、类型名和 `SessionId` 均不参与 identity。不另设 generation。

### 2. Manifest 表达结果而非平台算法

manifest 声明 package identity、kind、entry、definitions、依赖和完整性信息。宿主必须在执行包代码前确认 schema 有效、路径位于 package root、声明文件完整且 contract 可安全共享；具体编码检测、文件打开和程序集身份匹配算法属于实现。managed/native 依赖不得从未批准位置解析。

legacy keys 被解析为到稳定 identity 的迁移结果。重复或歧义映射报告为不可用 mapping，但不阻止 definitions publication；本 change 不读写 store。

### 3. 事务 publication 与 reload

候选 session 私有完成加载、definition 验证、callback 注册和 prepare，然后一次性发布完整不可变 snapshot。reload 期间旧 publication 保持可用；候选失败只关闭候选。候选成功后原子 swap，新读取只见新 snapshot，旧 session 被 revoke 并在已有 invocation 返回后关闭。

### 4. 唯一 callback registry 与 InvocationLease

所有 package callback 只存于唯一宿主 registry 的可撤销 cell。调用前按 callback ID、kind、owner `SessionId`、phase、capability 和 revoke 状态取得 `InvocationLease`，调用后在 `finally` 释放。lease 只保护 callback invocation，不租赁、验证或控制 `CombatFrame`；callback 直接接收当前 frame 并须在返回前完成读取。

callback 异常在边界内映射为宿主纯值；publication 和诊断不得保留异常、delegate、反射对象或 package-defined value。scheduler 只持有 callback ID 并在实际调用时取 lease，其 drain/FIFO 所有权不在本设计内。

### 5. Close、revoke 与 unload

close 幂等：标记 closing、revoke 新 lease、等待当前 lease 返回、释放 callback cells、entry 和 publication 引用，然后调用 ALC `Unload`。callback 内重入 close 延迟到该 session 最外层 invocation 返回。同步 callback 不承诺抢占。

卸载测试以弱引用和宿主计数验证引用已释放；GC/finalizer 循环次数由测试配置决定，不属于产品要求。

## 风险 / 权衡

- make-before-break 会短暂持有两个 ALC，但避免 reload 空窗。
  - **已被后续实现推翻**（现规格见 `openspec/specs/combat-routine-rotation-loading/spec.md` 的 "Strict break-before-make reload"）：空窗被接受。先关后建才能避免新旧会话按名字互删全局注册——同目录重载下，新候选在旧会话还活着时就 `RegisterTranslations(folderName, ...)` / `AddHandler`，而旧会话关闭时按名字反注册，`UnregisterTranslations(folderName)` 会把新包刚注册的翻译整片删掉，`RemoveHandler` 会把新会话刚装上的同名聊天指令一起摘掉。现在快照语义是"完整旧 / 空 / 完整新"三分，中间的空窗口是预期行为不是缺陷。
- 阻塞 callback 会延迟 close；宿主只能 revoke 新调用并等待协作返回。
- 不固化平台算法降低规范复杂度，具体实现仍须通过安全结果测试。

## 迁移计划

1. 建立 package contracts、manifest 验证和 collectible session。
2. 实现多 definition 事务与 make-before-break swap。
3. 实现唯一 registry、lease、close 和 unload 验证。
4. 迁移 Demo，运行测试、构建和 strict validate。
