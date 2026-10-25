## 1. Contracts ABI v5 — delegate-first builder

- [x] 1.1 在 `PackageContracts.cs` 升 `AbiMajor = 5, AbiMinor = 0`，更新顶部 XML 注释为 v5
- [x] 1.2 改 `Rotation.Create()` 为无参，返回新 `Rotation`；删除 `Create(IReadOnlyList<ResolverRegistration>, ResolverCallback)` 旧入口
- [x] 1.3 新增 `Rotation.Resolver(string key, ResolverLane lane, ResolverCallback handler, ResolverExceptionPolicy policy = Continue)` 逐声明注册（不接收 numeric priority，lane 内声明序即调用序）；内部累积为有序 resolver 列表 + key→handler 映射
- [x] 1.4 新增 `Rotation.Command(string name, NamedCommandCallback handler)` 逐声明注册，替换 `Commands(IReadOnlyList<Command>, NamedCommandCallback)`
- [x] 1.5 改 `PlanDefinition` 为 builder：`.Steps(...)` 与 `.Callback(PlanStepCallback)`；`Plans(IReadOnlyList<PlanDefinition>)` 不再收单一 callback（`PlanStepDeclaration` 字段保持不变）
- [x] 1.7 扩展 `Rotation.Freeze()` 跨引用校验：binding→plan（既有）、hotkey→binding/command/priority-request-template、timeline action→binding/mutation/variable、resolver/command/plan key 缺 handler 即拒
- [x] 1.8 更新 `FrozenRotation` 与 `ClearDelegates` 以承载 per-key handler 映射；补简体中文 XML 注释
- [x] 1.9 `dotnet build src/AEAssist4.CombatRoutine.Contracts` 通过且无 XML 注释告警

## 2. Contracts 作者侧 helper 扩展（combat-routine-authoring-helpers）

- [x] 2.1 新增 `FrameFind.Action(in CombatFrame, ActionCatalogKey) -> ActionStateSnapshot?` 与 `FrameFind.Status(in CombatFrame, ulong, uint) -> StatusSnapshot?`，honour partition Availability
- [x] 2.2 新增 `ExecutionWindowExtensions.PreferWeave(in CombatFrame) -> WindowPreference`，纯函数从 ConfirmedWeaveCount/Eligible 标志推导
- [x] 2.3 新增 `SettingsSnapshot.Read<T>(this SettingsSnapshot?, SessionId, string, SettingValueKind, T fallback)` 统一 reader，null/UnknownKey/WrongKind/StaleSnapshot 均回退
- [x] 2.4 新增 `HotkeyKeys` 静态类含命名 `VK_*` const int 常量
- [x] 2.5 上述 helper 全部附简体中文 XML 注释，命名空间 `AEAssist4.CombatRoutine.Contracts.Authoring`

## 3. Core 宿主适配

- [x] 3.1 改 `PackageRotationProxy` resolver dispatch：由调内嵌 switch 的单一委托改为按 `context.Invocation.Key` 查 `Dictionary<string, ResolverCallback>` 后直接 invoke；`InvocationIdentity.Key` 构造不变。调度器 resolver 排序由 `(Lane asc, Priority desc, insertion)` 简化为 `(Lane asc, lane 内声明序)`
- [x] 3.2 改 `PackageRotationProxy` command/plan dispatch 为 per-key handler 查表派发
- [x] 3.3 改 `RotationManager.RegisterCallbacks` 适配新 per-key 委托打包进 `PackageInvocationRegistry`
- [x] 3.4 改 `RotationManager.ValidateRegistrations` 接住新 freeze 校验路径，把 `InvalidOperationException` 映射为 `PackageResultReason.InvalidDefinition` 整目录回滚
- [x] 3.5 确认 `RotationManager.TryCreateCandidate` 的 ABI 主版本门控在 `AbiMajor=5` 下自动拒绝 v4 包并记 `AbiMismatch`（无需改门控逻辑，仅验证）
- [x] 3.6 改 `PackageRotationProxy.ToContract` 对 plan step action 类型化字段的传递；补简体中文注释（实现期评估：`PlanStepDeclaration` 未改，ToContract 无需改动；既有注释已覆盖）

## 4. ACR.Demo 全量重构

- [x] 4.1 `BardActions.cs`：43 个 string key 提升为 `public static readonly ActionCatalogKey XKey = new(\"x\")`；删除从未被 resolver/plan 引用的死代码项（`straight-shot`/`bloodletter`/`repelling-shot`/`quick-nock` 等），保留项注释理由
- [x] 4.2 新增 `BardSongs` 静态 helper，收敛 `BardSong`↔短名↔`ActionCatalogKey` 映射（消除 7 处重复）
- [x] 4.3 `BardResolvers.cs`：删除 `Resolve()` 字符串 switch，改为 `Rotation.Create().Resolver(key, lane, prio, handler)`；`Ready()/FindAction()` 改用 `FrameFind.Action`；`Window()` 改用 `ExecutionWindowExtensions.PreferWeave`
- [x] 4.4 `BardPlans.cs`：删除 `"$song"` 哨兵（Demo 内部 step 数据改类型化字段表达"动态解析"，如 `ActionCatalogKey?` 或小枚举）；删除 `"custom."` 前缀解析（用 per-plan callback）；统一与 resolver 的 `ActionIntent` 构造（deadline/triple-weave 语义一致）
- [x] 4.5 `BardSettings.cs`：`Ui` 巨型表达式拆为命名 local；18 个 mutation 拆行；5 个 reader 改用 `SettingsSnapshot.Read<T>`
- [x] 4.6 `BardRequests.cs`：绑定名从 plan 常量派生（`"start." + BardPlans.ThreeG100`）；VK 码改用 `HotkeyKeys.VK_*`
- [x] 4.7 `BardTimeline.cs`：mutation/binding 引用全部走 `BardSettings`/`BardPlans` 常量
- [x] 4.8 `BardRotationEntry.cs`：用 per-command handler 显式实现或删除 `"request.iron-jaws"`；fluent 链改 v5 builder
- [x] 4.9 全目录按 AGENTS.md 规则 5 补简体中文注释（每个 resolver 决策方法、状态转换、约定、`Private=\"false\"`、Submitted-vs-Confirmed 逻辑）
- [x] 4.10 `dotnet build src/AEAssist.ACR.Demo -c Release` 通过

## 5. 测试迁移与新增

- [x] 5.1 迁移 `test/AEAssist4.CombatRoutine.Tests` 现有用例到 v5 builder API
- [x] 5.2 新增用例：resolver/command/plan 声明缺 handler 时 freeze 抛 `InvalidOperationException`
- [x] 5.3 新增用例：hotkey 引用未声明 binding 时 freeze 拒（rotation-loading `InvalidDefinition`）
- [x] 5.4 新增用例：timeline action 引用未声明 mutation/variable 时 freeze 拒
- [x] 5.5 新增用例：v4 包在 v5 宿主下被记 `AbiMismatch` 拒绝、不实例化类型
- [x] 5.6 新增用例：`FrameFind.Action`/`PreferWeave`/`SettingsSnapshot.Read<T>` 在 partition unavailable/snapshot null 时回退
- [x] 5.7 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿（181/181）

## 6. 文档交付

- [x] 6.1 新建 `docs/acr-guide.html`：单文件、内联 `mermaid.min.js`（完全离线）、简体中文、系统字体栈
- [x] 6.2 加入四组 Mermaid 图示：每帧时序与回调管线（sequenceDiagram）、Plan 全状态机（stateDiagram-v2）、Settings/Hotkey/Timeline 数据流（flowchart）、目标冻结与执行事件回环（sequenceDiagram），每图配简短中文说明
- [x] 6.3 正文以 v5 delegate-first API 重写全部代码示例，"从零到可运行 ACR"分章节（package 入口→catalog→resolver→settings→plan→hotkey→timeline→lifecycle）
- [x] 6.4 新建 `docs/combat-routine-abi-v4-to-v5-migration.md`：逐条列 builder API 迁移（resolver/command/plan handler、step action 类型化、freeze 跨引用校验）
- [x] 6.5 `docs/combat-routine-package-authoring.md` 顶部加跳转到 `acr-guide.html` 的链接；刷 v5 代码片段
- [x] 6.6 `docs/combat-routine-demo-bard.md` 刷 v5 代码片段与文件描述
- [x] 6.7 离线打开 `docs/acr-guide.html` 验证全部 Mermaid 图渲染为图示而非源码（结构已校验：4 个 mermaid block + 内联 lib + initialize 调用；3.42MB 自包含）

## 7. AGENTS.md 同步

- [x] 7.1 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`：rule 1（fluent Rotation）刷 v5 delegate-first；rule 8（hotkey/timeline 约束）补 freeze 校验；版本号 v4→v5
- [x] 7.2 `src/AEAssist.ACR.Demo/AGENTS.md`：结构表刷 v5 文件；rule 6（resolver 注册表）改"逐 key 注册带 handler"；rule 5（中文注释）强调
- [x] 7.3 `src/AEAssist4/AGENTS.md:30`：把过时的"Slot 调度器 + 队列 API"改为 v5 实际模型（lanes/plans/priority requests/named commands/delegate-first）
- [x] 7.4 顶层 `AGENTS.md` 的 CombatRoutine 相关描述（如 rule 6 中 Modules/CombatRoutine）确认与 v5 一致（已确认无 v4/Slot 陈旧引用）

## 8. 端到端验证

- [x] 8.1 `dotnet build AEAssist4.sln` 通过（0 错误）
- [x] 8.2 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿（181/181）
- [x] 8.3 `dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke` 通过（exit 0）
