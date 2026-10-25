## 1. Contracts、身份与 manifest

- [x] 1.1 建立不引用 Core 实现的 package contract assembly，定义 manifest、entry、definition、稳定 `PackageId + RotationId`、`SessionId` 和宿主纯值结果。
- [x] 1.2 实现 manifest 前置验证，保证 schema、package-root containment、文件完整性和 contract 共享安全；不把 BOM、Windows handle 或完整 `AssemblyName` 匹配算法写入公共契约。
- [x] 1.3 实现 managed/native 受限解析并添加越界、未声明依赖和 contract 冲突测试。
- [x] 1.4 产出 legacy key 到稳定 identity 的可观察 mapping；测试歧义 mapping 不阻止 definitions publication。

## 2. Session 事务与 reload

- [x] 2.1 实现宿主生成且不复用的 `SessionId` 和 collectible ALC，不增加 generation。
- [x] 2.2 实现多 definition 候选事务；任一项失败时整体回滚，成功时原子发布完整 snapshot。
- [x] 2.3 实现 make-before-break reload；候选失败保留 current，成功 swap 后新读取只见新 snapshot。
- [x] 2.4 添加同 DLL 多 definitions、单项失败、候选失败保旧和成功无空窗测试。

## 3. Callback、关闭与卸载

- [x] 3.1 实现唯一 host-owned callback registry 和 `InvocationLease`，按 callback kind、`SessionId`、phase、capability 与 revoke 状态验证。
- [x] 3.2 确认 lease 不控制 `CombatFrame`，callback 直接接收当前 frame 且不跨 Update 保留其引用，所有后续 callback 入口不得旁路保存 delegate。
- [x] 3.3 将 callback 异常映射为宿主纯值，确保 registry、publication 和诊断不保留可回收对象。
- [x] 3.4 实现幂等 close、重入 deferred close、revoke、释放 callback/entry/publication 引用和 ALC unload；不拥有 scheduler drain/FIFO。
- [x] 3.5 用弱引用与基线计数测试候选和旧 session 可回收；回收循环次数放入测试配置。

## 4. 迁移与验证

- [x] 4.1 迁移 Demo 到 manifest、唯一 package entry 和稳定 rotation identities，删除旧反射入口。
- [x] 4.2 运行相关 contract、manifest、transaction、reload、invocation 和 unload 测试及 `dotnet build AEAssist4.sln`。
- [x] 4.3 运行 `openspec validate isolate-combat-routine-package-sessions --strict`。
