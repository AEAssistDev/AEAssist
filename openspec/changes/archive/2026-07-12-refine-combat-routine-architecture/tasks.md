## 1. Contracts ABI

- [x] 1.1 发布显式 Contracts ABI 常量和 entry 前版本检查；API 测试验证旧版本在 entry 构造前失败。
- [x] 1.2 将 package/rotation identity 与目录事务 DTO 切换为纯值协议；API 测试验证无 implementation type 或 Core 类型。
- [x] 1.3 定义五类 callback 的精确签名、borrowed lifetime 和封闭结果；contract tests 验证反射表面及过期 context 拒绝。
- [x] 1.4 定义 frame availability、单位、nullable 规则和 profile capacity/overflow DTO；序列化测试验证所有枚举与计数。
- [x] 1.5 定义 player/party/entity/status/gauge/action-state/event/target-memory DTO；测试验证每个 collection 有容量且 action-state 仅接受声明 ID。
- [x] 1.6 定义 attempt、plan、named flow、utility 和 lifecycle 事件/错误码；状态机测试验证 Submitted 与四种 terminal。
- [x] 1.7 删除 FullCustom mode、context、renderer、request 和预算 API；负向 API 测试验证这些符号不存在且 Contracts 无 ImGui 引用。
- [x] 1.8 为全部新增/修改 public API 补齐简体中文 XML；Release Contracts build 以零 XML warning 通过。

## 2. Frame 与适配器

- [x] 2.1 扩展 MemApi 原子采样 player/party/entity/status/gauge/action state、user-target observation 和多源事件；fake 覆盖 unavailable。
- [x] 2.2 实现固定容量双缓冲 frame publisher；测试验证稳定截断 newest、Partial、overflow counter 和同 Update 一致性。
- [x] 2.3 在 candidate prepare 收集去重 action IDs 并拒绝超容量目录；测试验证 production snapshot 不变。
- [x] 2.4 归一并稳定排序唯一 event batch；测试验证序号缺口、传输副本去重和无旁路事件泵。
- [x] 2.5 仅消费真实 user-target observation 更新 target memory；测试区分用户选择、程序设目标、clear 和 territory/session 失效。
- [x] 2.6 添加 frame publisher 预热基准；门禁验证 publication 与无动作 Update 均为 `0 B/update`。

## 3. Package 事务与卸载

- [x] 3.1 实现 `ACR/{folder}/{folder}.dll` 路径校验；测试覆盖空名、分隔符、导航和根外解析。
- [x] 3.2 实现 ALC 名称矩阵：Contracts 返回 Default、BCL 返回 null、宿主保留名显式拒绝、其他依赖 package-local；逐项测试。
- [x] 3.3 将目录内所有 rotation/publication/callback 作为单一 candidate transaction；测试验证一项失败整目录无可见提交。
- [x] 3.4 实现 `ReloadAll` 全部独立 prepare 后一次完整 snapshot swap；并发 reader 测试只观察完整 old/new snapshot。
- [x] 3.5 实现失败目录保留旧值、无旧失败省略、缺失目录删除规则；混合扫描测试验证唯一 commit 结果。
- [x] 3.6 实现 revoke、drain、cancel/cleanup、Exit、release roots、unload 关闭顺序和 callback 内 deferred close；顺序测试逐阶段断言。
- [x] 3.7 添加失败候选及替换/删除 session 的 weak-reference 回收 profile；重试只读 `AEASSIST_UNLOAD_GC_RETRIES`。

## 4. 执行与交付

- [x] 4.1 建立唯一 frame coordinator 全序；集成测试验证 observation、correlation、input/timeline、gate、flow/plan/resolver、submit 顺序。
- [x] 4.2 实现 frozen target 与 live final validation；测试验证 ObjectId zero、PartySlot 换人、距离/视线/action-state 变化均无 fallback。
- [x] 4.3 实现每帧最多一次 game request 和失败终止；测试覆盖解析失败、validation、request false 及下一帧无自动 retry。
- [x] 4.4 实现 attempt correlation 与 exactly-once terminal；测试覆盖多源匹配、冲突、loss、timeout、late/old epoch。
- [x] 4.5 实现 Plan disposition 矩阵；测试分别覆盖 closed-window wait、pre-submit Abort reason、Confirmed advance 和四类 fault Abort。
- [x] 4.6 让 Sprint/Potion/Item 共享 scheduler gate/window/attempt；竞争测试验证无 priority bypass 或独立 queue。
- [x] 4.7 实现 Running/Paused/Disabled/Stopped callback 与 runtime delivery matrix；测试逐 callback kind 验证调用、丢弃和不重放。
- [x] 4.8 实现 stop/restart 与 close 的 lifecycle 顺序；测试验证 Cancelled、Reset、Exit、new epoch、Enter 及每 transition 至多一次。

## 5. Authoring、Timeline 与确定性

- [x] 5.1 原子发布 session-scoped authoring snapshot；测试验证 mutation 下一 frame 可见、typed read 和 stale session。
- [x] 5.2 完整校验 Standard schema 和 named binding；每种非法 key/kind/bounds/reference 测试均拒绝整目录 candidate。
- [x] 5.3 统一 Standard/hotkey/timeline named dispatcher；测试验证 Accepted/Rejected/Unavailable 且无平行 registry。
- [x] 5.4 实现 hotkey 全序与消费/repeat；置换输入集合测试验证 winner 恒定，状态测试覆盖全部 held 清理条件。
- [x] 5.5 实现 strategy replacement/merge 全序与 terminal 单调性；置换测试验证 winner/value/reason 恒定。
- [x] 5.6 实现 timeline activation 容量预留和单次原子 enqueue swap；故障注入测试验证任一 queue 满时零部分入队。
- [x] 5.7 实现 timeline scope/repeat 与七种 variable；测试验证 next-evaluation 可见及 Entity/Transient 在 identity 变化前失效。

## 6. 诊断与 Demo

- [x] 6.1 为每个诊断 partition 实现 profile ring capacity、drop-oldest 和 dropped count；容量测试不保留 package object。
- [x] 6.2 聚合 provider snapshot 并以 `Unavailable(NotPublished|ProviderFault)` 表达缺失；测试验证不调用 package且无 capability/policy 字段。
- [x] 6.3 删除 Core、runtime snapshot、diagnostics 和测试中的 FullCustom/renderer 路径；全仓语义搜索只允许本 change 的 REMOVED/migration 文本。
- [x] 6.4 构建精确 Demo 成品 `Output/ACR/AEAssist.ACR.Demo/AEAssist.ACR.Demo.dll` 与私有依赖；输出清单测试验证无额外 ACR 副本。
- [x] 6.5 实现唯一 `demo.bard` Standard rotation 的精确 resolver、command、Sprint plan 和 execution scalar 行为；单元测试逐项断言输出。
- [x] 6.6 用 production loader/frame/scheduler/authoring 驱动 Demo E2E；验证类型身份、下一 frame mutation、attempt terminal 和 ALC 回收。

## 7. 清理、文档与门禁

- [x] 7.1 删除旧 frame/action/event、死 API、陈旧 UI 标签和 workaround；未使用代码与 forbidden assembly 名称搜索通过。
- [x] 7.2 更新相关 `AGENTS.md` 和 `docs`，全部使用简体中文并包含加载、Update、作者交互 Mermaid 图。
- [x] 7.3 复核复杂生命周期/原子提交/borrowed buffer 的简体中文注释及全部 public XML；文档生成零 warning。
- [x] 7.4 运行 Contracts 与 Demo Release build，验证依赖和精确输出目录。
- [x] 7.5 运行 CombatRoutine 分层 tests 与 `dotnet build AEAssist4.sln -c Release`，任一失败阻断。
- [x] 7.6 运行 CombatRoutine benchmarks，记录 B/frame、mean、p95、p99 并验证 `0 B/update` 门禁。
- [x] 7.7 运行配置化 ALC unload profile，验证 replace/delete/failed candidate 后 host baseline 回零。
- [x] 7.8 运行 `openspec validate refine-combat-routine-architecture --strict` 与跨 artifact 语义搜索，确认 delta/design/tasks 一致。
