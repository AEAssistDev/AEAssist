## Context

CombatRoutine 已有 collectible package session、单帧 scheduler、冻结目标、authoring、strategy 和 timeline 的局部实现，但公开 Contracts、Core 组合根与 Demo 没有形成同一条可验证的生产路径。当前主要问题不是缺少更多抽象，而是 ABI 暴露了宿主尚未兑现的能力：`CombatFrame` 只有 header 和 entity，动作 attempt 事件未完整投递，authoring/timeline 等服务存在但未绑定活动 rotation，reload 也可能留下已删除目录或旧 session 的引用。

现有 UI 约束互相矛盾：规格称 `FullCustom` 是 raw ImGui ABI，但 Contracts 不依赖也不暴露 ImGui，package 作者又被要求只引用 Contracts、不得引用 ImGui。当前 `DrawFullCustom(InvocationLease, IAcrUiContext)` 只能读取值和发封闭请求，Demo 也没有实际绘制，因此它既不是 raw ImGui，也不是可用的自定义 renderer。继续保留会把不可实现的承诺固化为 ABI。

本变更发生在 Contracts 正式稳定发布前，允许一次性破坏 ABI，不提供兼容层。外部 package 是同进程受信任代码，但依赖边界仍须限制在 Contracts、BCL 和 package 私有依赖；Core、Dalamud、MemApi 实现和宿主具体类型不得成为 package 类型身份的一部分。

## Goals / Non-Goals

**Goals:**

- 用一套可由生产组合根实际驱动的 Contracts 覆盖 frame 决策、authoring 值、named flow、plan、utility 和 execution event。
- 保持每帧单线程、单管线、最多一次动作提交，并在提交前用 live MemApi 对冻结目标和动作状态做最终验证。
- 使 package reload、删除、失败候选和关闭具有明确的事务边界，旧 ALC 可验证回收。
- 让 strategy、timeline、variables、hotkey 和 diagnostics 绑定当前 rotation session；未发布能力返回明确 unavailable，而不是静默跳过。
- 以 Demo 作为只依赖 Contracts 的最小跨层验收包，并按 Contracts、Core、适配器和外部 package 分层测试。

**Non-Goals:**

- 不把本地 package 变成安全沙箱，不增加签名、manifest、hash 或权限声明系统。
- 不引入第二条 scheduler、事件总线、timeline pump 或兼容旧 ABI 的 adapter。
- 不开放任意宿主服务、任意动作提交、GPU/native handle 或通用 UI backend 给 package。
- 不在本变更中提供 raw ImGui 自定义页面；复杂作者 UI 继续由宿主的封闭 schema 和 named flow 表达。

## Decisions

### 1. Contracts 一次性切换为纯值 callback ABI

先在 `AEAssist4.CombatRoutine.Contracts` 中完成一次原子 ABI 切换，再修改 Core 和 Demo。`RotationDefinition` 不再携带实现类型名；entry 以稳定 `PackageId + RotationId` 声明并创建 rotation。删除没有生产调用路径的成员和宿主无法兑现的声明字段，不保留 obsolete wrapper。

`CombatFrame` 扩展为一次职业决策所需的完整只读值：player、party、entity/status、job gauge、action state、execution window、target memory 和唯一的有序 event batch。每个集合和按动作声明的 action-state map 均受 host profile 的明确容量限制；publisher 按稳定键截断 newest、增加对应 overflow counter，并把受影响分区标记 `Partial`，不得无界增长。frame 及借用集合只在直接接收它的 callback 返回前有效；签名固定为 `Resolver(CombatFrame, ResolverContext) -> ResolverResult`、`PlanStep(CombatFrame, PlanContext) -> PlanStepResult`、`NamedCommand(CombatFrame, NamedCommandContext) -> NamedCommandResult`、`Lifecycle(LifecycleEvent, CombatFrame?) -> void` 和 `ExecutionEvent(ExecutionEvent, CombatFrame) -> void`，context 只在该调用内有效。

生命周期与动作结果统一为纯值事件。实际 request 被宿主接受后创建 attempt 并投递 `Submitted`；后续按同一 attempt 恰好一次投递 `Confirmed`、`Rejected`、`TimedOut` 或 `Cancelled` 终态。事件携带稳定身份和固定错误码，不携带 exception、delegate 或宿主对象。

替代方案是渐进增加默认接口成员。拒绝该方案，因为现有默认实现会继续掩盖未接线能力，并延长两个语义版本并存的时间。

### 2. 删除伪 FullCustom，Standard schema 是唯一 package UI 边界

删除 `AcrUiMode.FullCustom`、`DrawFullCustom`、`IAcrUiContext`、renderer key 及相应 Demo。作者 UI 统一由 package 发布纯值 schema，宿主负责 ImGui 渲染；按钮、热键和设置操作只生成封闭的 authoring mutation 或 named command/plan 请求。package 不引用 ImGui，Contracts 也不增加 ImGui 依赖。

这明确解决“raw ImGui”与“无 ImGui 依赖”的矛盾：二者不能由当前 ABI 同时成立。若未来确需 raw ImGui，应作为独立、显式依赖特定 ImGui binding 版本的新 ABI change 设计，并接受类型身份、版本锁定、栈破坏和 ALC 卸载风险；不能复用当前封闭 context 冒充 raw renderer。

替代方案一是让 Contracts 直接引用 ImGui，拒绝原因是它破坏独立 ABI 和 package 依赖边界。替代方案二是自建 ImGui facade/command buffer，拒绝原因是它不是 raw ImGui，维护成本高且当前没有必要。

### 3. Package 只共享 Contracts，其他依赖由 package ALC 私有解析

`PackageAssemblyLoadContext.Load` 只对 Contracts 精确简单名称返回 Default 实例；对 BCL/runtime 名称（`System.*`、`Microsoft.*`、`netstandard`、`mscorlib`）返回 `null` 交给运行时统一。对 package-local 文件声明为 `AEAssist4`、`AEAssist4.*`、`Dalamud`、`Dalamud.*` 或 Contracts 同名伪装程序集显式抛出受控加载错误，禁止 resolver 回退；其余 managed/native 私有依赖才由 `AssemblyDependencyResolver` 在该目录解析。

候选目录严格为 `ACR/{folder}/{folder}.dll`，目录是唯一事务边界：该目录 entry 声明的全部 rotation、callback、authoring 和 runtime binding 要么共同 commit，要么共同回滚，绝不逐 rotation 发布。`ReloadAll` 先对扫描到的每个目录独立 prepare，不改变生产状态；然后构造一个完整 immutable snapshot：成功目录取新 candidate，失败目录取同目录旧 publication（无旧值则省略），缺失目录省略。最后用一次原子引用交换发布该 snapshot，再关闭所有被替换或删除的旧 session。

关闭顺序固定为：从 selection 移除并 revoke 新 lease；等待已进入 callback 返回；取消 attempt/plan/utility/timeline 并清理 scheduler/authoring/UI 引用；若 rotation 已 Enter 且尚未 Exit，调用一次 `Exit`；释放 callback、rotation、entry/publication root；请求 ALC unload。stop 固定为先 revoke 新 execution callback，再取消 owned work 并投递可投递的 Cancelled，随后 `Reset`、`Exit`；restart 建立新 epoch后 `Enter`。callback 内 close 延迟到最外层 lease 返回。

### 4. 一个 frame coordinator 驱动所有生产能力

`CombatScheduler` 保持唯一动作提交 owner；组合根只组装依赖，不复制状态机。每次 Update 使用一个冻结 frame 和一个明确顺序：

1. 采样目标记忆、宿主状态和事件，发布完整 frame。
2. 用 frame event batch 关联已有 Submitted attempt，并投递终态。
3. 应用已排队 authoring/hotkey 请求，运行 timeline observation/activation，生成当前 session 的 strategy snapshot。
4. 根据 disabled、paused、stopped 和 execution window gate 使用规格中的 callback/runtime delivery matrix 决定允许的 package callback。
5. 分发 named flow，推进 active plan，再按稳定顺序运行 resolver。
6. 对至多一个候选冻结目标，并用当前 live MemApi 验证对象仍存在、身份未变、可选中、距离/视线和 actual action state。
7. request 成功时创建 Submitted attempt；任一解析、验证或 request 失败都终止本帧提交，不 fallback、不自动重试。

目标记忆在 frame 采样阶段从生产目标选择来源更新，仅保存用户最后选择的 ObjectId；territory 或 runtime session 改变时清空。`ObjectId == 0` 统一表示没有运行时目标，不能被解析成 self 或当前目标。

多事件源先归一为同一 `CombatEventBatch`，按单调时间和来源序号稳定排序。attempt correlation 只消费提交后序列范围内、身份与动作匹配的事件；模糊或丢失事件不猜测成功，等待 deadline 后超时。

替代方案是让 authoring、timeline 和 scheduler 各自订阅更新或事件。拒绝该方案，因为它会产生顺序竞争、重复采样和无法证明的单帧提交语义。

### 5. Publication 与 runtime 状态按 rotation session 绑定

候选准备时深拷贝并完整校验 authoring schema、resolver、plan、named flow、strategy 和 timeline 定义；任一 key、类型、scope、binding、容量或引用无效则整包 candidate 失败。commit 后这些 publication 都带当前 `SessionId` 和稳定 rotation identity，旧 session 的请求不得命中新 session。

作者值在 rotation commit 后自动发布，恢复数据只有在 schema/version/session 仍匹配时才应用；callback 从当前 frame 对应的不可变 authoring snapshot 读取，不访问 store。未声明的 control、plan、command、strategy 或 timeline 返回明确的 `Unknown`/`Unavailable` 纯值结果。

timeline activation 先验证完整候选，再一次性替换 runtime snapshot。named command/plan 与 Standard UI、hotkey、timeline 共用一个 dispatcher。变量带 scope；entity 值同时记录 territory/runtime session，任一身份改变立即失效。策略 token 的 owner、scope 和 deadline 由 runtime 管理，替换或消费采用稳定顺序。

热键每帧只采样一次。先按实际战斗门控过滤，再按稳定优先级选择冲突 winner；只有被接受的 binding 才消费输入。重复由宿主基于按下/保持状态和单调时钟实现，不保留无法执行的声明字段。

### 6. 诊断只聚合有界宿主值

加载、callback、attempt、plan、timeline、hotkey 和 authoring 各自保留有界纯值状态；每个 partition 使用 profile 固定 ring capacity，满时丢弃 oldest 并增加 dropped count。诊断视图按需组合快照，不建立第二套全局事件日志，也不引用未定义的 capability/authorization 模型；记录只含稳定身份、session、阶段、固定 reason/error code、计数和单调时间。

### 7. Demo 是验收消费者，不是功能特例

Demo 只引用 Contracts，并且成品精确输出为 `Output/ACR/AEAssist.ACR.Demo/AEAssist.ACR.Demo.dll` 与同目录私有依赖。它只发布一个 Standard rotation `demo.bard`：Toggle `use_burst` 为 true、player job 为 Bard、gauge 可用、目标非零且 action state 允许时 resolver 请求具名 Bard action；`demo.command.toggle` 修改后续标量决策，`demo.plan.utility` 执行 Sprint；execution callback 记录同一 attempt 的 Submitted 与 terminal 标量。Core 不添加 Demo 分支或 allowlist。

## Risks / Trade-offs

- [破坏现有 package ABI，旧 DLL 无法加载] → 同步提升 Contracts ABI 版本并 fail-fast 报告明确版本不匹配；仓库内 Contracts、Core、测试和 Demo 在同一提交序列完成切换，不提供兼容垫片。
- [删除 FullCustom 降低任意 UI 表达力] → 保留完整 Standard schema、host preference 和 named flow；未来有真实需求时单独设计显式 ImGui ABI，而不是维持不可用表面。
- [完整 frame 增加复制成本或稳态分配] → 使用宿主拥有的可复用固定容量/双缓冲存储，先做正确性测试，再以预热后的 `0 B/update` benchmark 作为门禁。
- [收紧 ALC 后 package 的偶然宿主依赖停止工作] → 这是预期破坏；增加依赖隔离测试，错误诊断包含缺失程序集名但不保留异常对象。
- [多子系统一次切换造成回归面较大] → 按 ABI、适配器、session、执行、上层能力、Demo 的顺序落地，每一步保持仓库可构建并运行对应层测试。
- [callback 阻塞会延迟关闭] → 不强制抢占同步 callback；先 revoke 新调用并报告 closing，测试阻塞与 callback 内 close，文档明确 package 不得阻塞。
- [事件丢失导致 attempt 无法确认] → 不推断成功；保留 Submitted 至 deadline，再确定性 TimedOut，并在诊断中记录 event loss。
- [live 最终验证与 frame 决策看到不同状态] → 这是有意的安全边界；失败结束本帧且不回退，下一帧由 package 基于新 frame 重算。

## Migration Plan

1. 冻结旧 Contracts 基线，列出所有公开类型和仓库引用；先提交新的纯值 ABI 与 contract tests，明确删除 FullCustom 和 implementation type 等旧表面。
2. 扩展 MemApi 采样接口和测试 fake，完成 frame/event/target-memory publisher；在尚未接入 package 前验证撕裂、缺失语义、事件排序和稳态分配。
3. 收紧 package ALC 与目录发现，重写 candidate transaction、全量 reload 和关闭阶段；用失败候选、删除目录、callback 重入关闭和 weak-reference collection 测试锁定行为。
4. 将 scheduler 切换到新 frame、最终 live 验证和 attempt correlation；一次性删除旧路径，验证单帧一次提交及所有终态。
5. 依次接入 authoring publication、named dispatcher、hotkey、strategy、timeline、variables 和 diagnostics。每接入一层先验证 unavailable 和 stale-session，再验证成功路径。
6. 重写 Demo 和跨层 E2E，更新相关 AGENTS 与简体中文文档，最后运行 strict OpenSpec 校验、Release solution build、全部 CombatRoutine tests、benchmark 和配置化 ALC unload profile。

回滚以提交边界为单位：在新 ABI 尚未发布前可整体回退到旧 Contracts/Core/Demo 组合，不允许只回退其中一层。若切换后出现生产阻断，回滚完整插件发布物及 Contracts 版本；不得通过重新开放 Default ALC 回退或临时双轨 scheduler 绕过问题。持久化 authoring/timeline 文件在新 schema 验证失败时保留原文件、使用默认值启动，因此回滚不需要重写用户数据。

## Open Questions

无。Contracts 使用显式 ABI 常量并在 entry 创建前校验；字段、容量、事件映射与失败处置均由 delta specs 和实现 profile 锁定。
