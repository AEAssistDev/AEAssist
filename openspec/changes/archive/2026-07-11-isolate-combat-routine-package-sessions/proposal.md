## 原因

当前加载流程未把 package、回调和卸载绑定为一个明确生命周期，reload 失败可能影响现有 publication，跨 ALC 引用也可能阻止回收。

## 变更内容

- **BREAKING**：一个 manifest、package entry、`SessionId` 和 collectible ALC 构成一个 package session，可事务发布多个 rotation definitions。
- rotation 使用稳定 `PackageId + RotationId`；`SessionId` 唯一标识一次加载，不再增加 generation。
- reload 使用 make-before-break，候选成功后原子替换，失败时保留旧 publication。
- 所有 package callback 只通过唯一 host-owned registry 和 `InvocationLease` 调用；lease 仅控制 callback invocation 与宿主能力调用，不控制 `CombatFrame`。
- close 负责 revoke 新调用、等待已有 invocation 返回、释放引用并请求 ALC unload。
- manifest 只规定可观察的安全验证结果，不固化 BOM、Windows handle 或完整 `AssemblyName` 算法。
- legacy mapping 作为可观察迁移输入；歧义只报告结果，不阻止 package publication。
- 回收循环次数属于测试配置，不进入产品契约。

## 能力

### 新增能力

无。

### 修改能力

- `combat-routine-rotation-loading`：stable identity、session、collectible ALC、事务发布、make-before-break reload、统一 callback lease 与关闭卸载。
- `combat-routine-authoring-diagnostics`：仅含宿主纯值的加载、调用、关闭和卸载结果。

## 影响

- 影响 package 发现、发布、reload、callback 所有权和卸载测试。
- Demo 与外部包必须迁移到 manifest/package entry，不保留旧反射入口。
- scheduler drain/FIFO、frame 生命周期、selection/settings store 不属于本 change。
