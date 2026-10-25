## Context

CombatRoutine 当前是 ABI v4，由 `AEAssist4.CombatRoutine.Contracts`（独立、无 Core 依赖）与 Core 内 `Modules/CombatRoutine/` 的宿主运行时组成。加载链路稳固：`RotationManager` 用可回收 ALC 加载内部 ACR DLL → 校验 assembly 级 `[CombatRoutinePackage]` ABI 版本 → 反射构造唯一 `IRoutinePackage` → `Rotation.Create(...)` fluent 链 → `Rotation.Freeze()` 校验 → `PackageRotationProxy` 适配宿主 `IRotation`，所有回调经 `PackageInvocationRegistry` 的 lease/close 门控。

ACR 作者侧的系统性坏味道根因在 v4 的注册模型：

- `Rotation.Create(IReadOnlyList<ResolverRegistration> resolvers, ResolverCallback resolve)` 把"声明哪些 resolver"（`resolvers` 是 key 数据）与"如何派发"（`resolve` 是单一委托，内部按 `context.Invocation.Key` 写字符串 `switch`）拆成两个无编译期关联的字符串世界。`Freeze()` 仅校验 key 唯一/非空，不校验"每个 key 都有 handler"，改名即静默永远 `NoDecision`。
- `Commands(IReadOnlyList<Command> commands, NamedCommandCallback callback)` 同病。Demo 中名为 `"request.iron-jaws"` 的 command 被声明但 callback 从未处理（`BardRotationEntry.cs:19`），静默 no-op。
- `Plans(IReadOnlyList<PlanDefinition> plans, PlanStepCallback callback)` 单回调模型迫使 Demo 用 `"custom."` 前缀字符串解析 step（`BardPlans.cs:50`）和 `"$song"` 哨兵（`BardPlans.cs:60,93`）这种无文档的微型 DSL。
- `Freeze()` 的跨引用校验只覆盖 binding→plan，不覆盖 hotkey→binding、timeline action→binding/mutation/variable。绑定名 `"start.opener.3g100"`、mutation key `"burst.on"` 在 Demo 5+ 处裸引用。
- 43 个动作 string key 全是裸字符串而 `uint` ID 却是 `const`；歌曲短名 `"wanderer"/"mage"/"army"` 在 7 处重复；每作者必抄 5 个 setting reader、`Window()`、`Ready()/FindAction()` 帧扫描。
- 全目录零简体中文注释，违反自身 `AGENTS.md` 规则 5。

利益相关方：仓库内仅 `AEAssist.ACR.Demo` 一个 ACR（已通过 glob 确认），无第三方 v4 包迁移负担；`test/AEAssist4.CombatRoutine.Tests` 与 `test/AEAssist4.Simulator` 直接消费 Contracts。

约束（来自各 AGENTS.md）：Contracts 不引用 Core/Dalamud/ImGui；`PackageInvocationRegistry` 的 lease/close 协议、唯一动作提交路径、session 隔离、可回收 ALC、目标冻结语义不可变；公开成员必须有简体中文 XML 注释。

## Goals / Non-Goals

**Goals:**
- 用一次破坏性 ABI v5 升级根治"声明与派发两套字符串世界"，使 resolver/command/plan 的每个声明在注册时就携带非空 handler，宿主按 key 查表派发，作者侧不再写字符串 `switch`。
- 收紧 `Freeze()` 跨引用校验，让 hotkey/timeline 对 binding/mutation/variable 的引用错误在加载期（而非运行期静默）暴露。
- 在 Contracts 内提供作者侧纯扩展 helper，消除每作者必抄样板。
- 全量重构 ACR.Demo 到 v5：const 化所有 key、收敛重复映射、删除死代码与隐式 DSL、修复未处理 command、按 AGENTS.md 规则 5 覆盖简体中文注释。
- 交付离线自包含 `docs/acr-guide.html`（内联 mermaid.min.js），含四组 Mermaid 图示。

**Non-Goals:**
- 不改 `PackageInvocationRegistry` 的 lease/close 门控协议、`CombatScheduler` 的 per-frame 仲裁顺序、目标冻结与唯一提交语义、session 隔离与可回收 ALC 行为。
- 不引入源生成器或 Roslyn 分析器做跨文件 const 校验（v5 用 freeze 期运行时校验 + Demo 约定 const 字段达到等价效果，复杂度更低；源生成器留作未来增量）。
- 不改变 `ActionCatalogKey` 的 struct 形状（仅提升文档约定与 Demo 用法）。
- 不重构作者 UI schema、timeline condition AST 或 strategy control 模型。
- **不引入自由 ImGui 作者 tab（General/Dev）**——延续 v4 的封闭 Standard UI 决策。production ACR 对自由 ImGui tab（更新日志/说明页、调试面板、自定义编辑器如拖拽排序）的需求由后续独立 change `acr-authoring-tabs-and-localization` 处理；初步方向：Contracts 增 `.AuthoringTab(key, labelKey, kind, Action)`（`Action` 无参，Contracts 不引用 ImGui），ACR 直接引用 `Dalamud.Bindings.ImGui` 在 draw 内调用，宿主在渲染期调用并经既有异常隔离门控。
- **不引入 ACR i18n 注册机制**——当前 `UiControl.LabelKey` 声明为"宿主本地化"，但 ACR 无注册通道，ACR 专属 key（如 `bard.use_potion`）实际回退为 key 本身。由同一后续 change 处理；初步方向：宿主加载期扫描 ACR 内嵌 `loc/{lang}.json` 资源合并进统一 loc 字典，键冲突时发出告警（防覆盖）。
- 不为仓库外的未知 v4 包提供兼容 shim；v4 包在 v5 宿主下被显式拒绝并记入 `AbiMismatch` 诊断。

## Decisions

### D1：delegate-first `Rotation` builder（resolver 逐 key 注册带 handler，声明序即优先级）

`Rotation.Create()` 改为无参并返回新 `Rotation`；resolver 改为逐声明注册，每声明必须携带非空 `ResolverCallback`，且**不再显式声明 `Priority`**——同一 lane 内的调用顺序即为声明顺序：

```
Rotation.Create()
  .Resolver("gcd.dots",    ResolverLane.Gcd, (frame, ctx) => MaintainDots(frame))   // 先尝试
  .Resolver("gcd.filler",  ResolverLane.Gcd, (frame, ctx) => SelectFiller(frame))   // dots NoDecision 才到这
  ...
```

宿主侧 `PackageRotationProxy` 的 resolver dispatch 由"调一个内嵌 switch 的大委托"改为"按 key 查 `Dictionary<string, ResolverCallback>` 后直接 invoke"。`InvocationIdentity.Key` 仍逐次构造为被调用的 resolver key，trace 行为不变。`ResolverContext.Invocation.Key` 在每个 handler 调用内恒等于其注册 key（编译期可推断，作者无需再读 key 分派）。调度器对 resolver 的排序由 v4 的 `(Lane asc, Priority desc, insertion order)` 简化为 `(Lane asc, lane 内声明顺序)`——lane 顺序固定为 `[Always, Gcd, Ogcd]`。

**为什么去掉显式 `Priority`：** builder 链的调用次序天然就是作者意图的优先级；显式 `Priority` 与声明序并存会产生"数字大的赢还是先写的赢"的二义，且让作者多写一个无意义的数字。声明序是单一、确定、无 tie-break 的排序键，符合"我按想要的尝试顺序列出来"的心智模型。需要重排时移动一行 `.Resolver()` 即可，对 builder 调用流是自然的。`ResolverExceptionPolicy` 保留为可选命名参数（默认 `Continue`），因为它表达的是异常语义而非顺序。

**替代方案与为什么不选：**
- *源生成器从 `ResolverRegistration` 列表生成 dispatch switch*：要求作者写部分类并加 attribute，对作者心智负担更高，且源生成器在 Contracts（独立 ALC）中实现与宿主冻结语义耦合复杂。delegate-first 把"handler 绑定"前移到注册点，无需代码生成。
- *保留单 `ResolverCallback` 但 freeze 时反射校验"每个 key 都被 switch 覆盖"*：反射无法可靠判断 switch 覆盖率（动态分支），不可行。
- *保留显式 `Priority` 字段*：与声明序重复表达同一意图，引入 tie-break 二义，去掉后 API 更瘦、心智更直。

### D2：逐 command 注册，消除"声明但未处理"

`Rotation.Command(string name, NamedCommandCallback handler)` 取代 `Commands(IReadOnlyList<Command>, NamedCommandCallback)`。每个 command 强制携带非空 handler，"声明但未处理"在 API 层消失。Demo 的 `"request.iron-jaws"` 静默 no-op bug 因此不可能再发生。

### D3：`PlanDefinition` 携带自己的 `PlanStepCallback`

`PlanDefinition` 增 builder 形式：`.Steps(...)` 与 `.Callback(PlanStepCallback)`。每个 plan 携带自己的 step 回调，消除"单回调内按 plan key 再 switch"以及 Demo 中 `"custom."` 前缀解析的必要。`PlanStepDeclaration` 字段不变——step 的实际动作始终由 callback 返回的 `ActionIntent` 决定（既有语义），`"$song"` 哨兵的消除在 Demo 侧完成：Demo 内部 step 数据结构用类型化字段（`ActionCatalogKey?` 或小枚举）表达"动态解析"，不再用字符串哨兵。这样 Contracts 不为装饰性字段（host 不消费的声明型 action）增加 ABI 表面积。

**替代方案：** 给 `PlanStepDeclaration` 加 `ActionCatalogKey? Action` 字段——已否决：callback 仍需返回完整 `ActionIntent`（含 target/window/deadline/lane/kind），host 不消费声明型 action，该字段运行时是装饰性的；且 `"$song"` 属动态解析，静态字段解决不了。Demo 侧用类型化内部数据即可根治哨兵。

### D4：`Freeze()` 跨引用校验扩展

在 `Rotation.Freeze()` 与宿主 `ValidateRegistrations` 增加校验路径：

- 每个 `RotationHotkey.Binding.Name` 必须命中已声明 Plan binding / Command / PriorityRequestTemplate 集合。
- 每个 timeline action 的 named plan/command 名、`SettingMutationActionV1` key、`TimelineVariableMutationActionV1` 变量名必须命中已声明集合。
- 每个已声明 resolver key / command name / plan key 必须附带非空 handler（D1/D2/D3 的补充保险）。

任一失败抛 `InvalidOperationException`，被 `RotationManager.TryCreateCandidate` 转为 `PackageResultReason.InvalidDefinition` 整目录回滚。这与既有 `bindings.Any(x => !plans.Any(plan => plan.Key == x.Request.PlanKey))` 校验同构，只是把"已声明集合"扩到更多 destination。

### D5：Contracts 内作者侧 helper 扩展（非破坏）

新增 `AEAssist4.CombatRoutine.Contracts.Authoring` 命名空间下的静态扩展类（extension methods，不污染核心类型）：

- `FrameFind.Action(in CombatFrame frame, ActionCatalogKey key) -> ActionStateSnapshot?`：替代每作者手写 O(n) 扫描。
- `FrameFind.Status(in CombatFrame frame, ulong targetObjectId, uint statusId) -> StatusSnapshot?`。
- `ExecutionWindowExtensions.PreferWeave(in CombatFrame frame) -> WindowPreference`：把 Demo `BardResolvers.Window()` 的通用逻辑上提。
- `SettingsSnapshotExtensions.Read<T>(this SettingsSnapshot? snapshot, SessionId session, string key, SettingValueKind kind, T fallback)`：替代 5 个近重复 reader。
- `HotkeyChord` 的虚键（VK）常量：`VK_J = 74` 等，替代裸数字。

这些是 `this` 扩展方法，不改变既有 ABI 类型形状，编译为 v5 Contracts 的一部分。

### D6：ABI 主版本升至 5，门控复用既有机制

`CombatRoutineContracts.AbiMajor = 5, AbiMinor = 0`。`RotationManager.TryCreateCandidate` 的 ABI 校验（`Major == host.Major && Minor <= host.Minor`）自动拒绝 v4 包并记 `PackageResultReason.AbiMismatch`，无需改门控逻辑。新增 `docs/combat-routine-abi-v4-to-v5-migration.md` 逐条列出 builder API 迁移。

### D7：ACR.Demo 全量重构

- `BardActions`：43 个 string key 提升为 `public static readonly ActionCatalogKey XKey = new("x")`，跨文件统一引用；删除从未被 resolver/plan 引用的死代码项（`straight-shot`/`bloodletter`/`repelling-shot`/`quick-nock` 等），保留项在 AGENTS.md 注明保留理由。
- `BardResolvers`：删除 `Resolve()` 字符串 switch，改为 D1 的逐 key 注册；歌曲短名 `"wanderer"/"mage"/"army"` 收敛到单一 `BardSongs` 静态映射（含 `BardSong`↔短名↔`ActionCatalogKey`）；`Ready()/FindAction()` 改用 `FrameFind.Action`；`Window()` 改用 `ExecutionWindowExtensions.PreferWeave`。
- `BardPlans`：删除 `"$song"` 哨兵（用 D3 的 typed `ActionCatalogKey?`）；删除 `"custom."` 前缀解析（用 D3 的 per-plan callback）；统一 resolver 与 plan 的 `ActionIntent` 构造（deadline/triple-weave 语义一致）。
- `BardSettings`：`Ui` 巨型表达式拆为命名 local；18 个 mutation 拆行；reader 改用 D5 的 `SettingsSnapshot.Read<T>`。
- `BardRequests`：绑定名从 plan 常量派生（`"start." + BardPlans.ThreeG100`）；VK 码改用 D5 常量。
- `BardTimeline`：mutation/binding 引用全部走 `BardSettings`/`BardPlans` 常量。
- `BardRotationEntry`：用 D2 的 per-command handler 显式实现或删除 `"request.iron-jaws"`。
- 全目录按 AGENTS.md 规则 5 补简体中文注释。

### D8：`docs/acr-guide.html` 离线自包含

单 HTML 文件，内联 mermaid.min.js（约 +2.8MB）实现完全离线渲染，避免 CDN 依赖。覆盖四组 Mermaid 图示：帧时序与回调管线（sequenceDiagram）、Plan 全状态机（stateDiagram-v2）、Settings/Hotkey/Timeline 数据流（flowchart）、目标冻结与执行事件回环（sequenceDiagram）。正文以 v5 delegate-first API 重写所有代码示例，无字符串 switch。现有 `docs/combat-routine-package-authoring.md` 顶部加跳转链接，`docs/combat-routine-demo-bard.md` 刷 v5 代码片段。

## Risks / Trade-offs

- **[v5 一刀切拒绝所有 v4 包]** → 仓库内仅一个 ACR，已确认。仓库外未知 v4 包会被 `RotationManager` 记 `AbiMismatch` 失败记录，不崩溃、不半加载。Migration 文档逐条给出迁移路径。
- **[delegate-first 略增注册期分配]** → 每个 resolver/command 多一个委托实例 + dict entry；发生在加载期（非每帧），宿主 dispatch 仍 O(1) 字典查找，可忽略。
- **[HTML 体积 +2.8MB]** → 用户已确认完全离线优先。仓库 git 体积增加可接受；如未来需要可拆分为 CDN + 预渲染 svg 兜底（但当前不实现）。
- **[freeze 期跨引用校验可能漏边]** → 用宿主已有的"已声明集合"枚举逐 destination 比对，与既有 binding→plan 校验同构、同覆盖级别；不引入新的启发式。
- **[`PlanStepDeclaration.Action` 类型变更属破坏性]** → 已否决：经实现期评估，host 不消费声明型 action（callback 全权返回 intent），该字段装饰性；改为只在 Demo 侧消除哨兵，Contracts `PlanStepDeclaration` 字段不变。唯一破坏性面是 `Rotation` builder API、`PlanDefinition` callback 归属与 `ResolverRegistration` 去 Priority。

## Migration Plan

1. Contracts 升 v5（D1-D6）→ 宿主 `PackageRotationProxy`/`RotationManager` 适配 → Demo 全量迁移（D7）→ 测试迁移 → docs（D8）。
2. 验证：`dotnet build AEAssist4.sln`、`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release`、`dotnet run --project test/AEAssist4.Simulator -- --bard-smoke`。
3. 回滚策略：change 未 archive 前，回滚即 revert 该 change 的全部 commits；Contracts/宿主/Demo 同事务，无中间不可用状态。

## Open Questions

- 无。所有取舍在 proposal 阶段已与用户确认（ABI v5 破坏性、Demo 全量重构 + 中文注释、单文件 HTML 完全离线、四组图示）。
