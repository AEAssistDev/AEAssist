## Why

仓库有三套并行的"说明代码是什么"的材料——每个目录的 `AGENTS.md`、`openspec/specs/` 的能力规格、`docs/` 的架构与作者文档——而它们在最近三轮重构（`83b9a92 ACR深度重构` → `b7c3c7c 去掉一些过度设计的东西` → `323481b 处理了一下多线程问题`）之后都停在旧结构上，且互不一致。

对 `src` 的逐文件核对给出了三组可量化的事实：

- **AGENTS.md**：26 份里只有 7 份可信，13 份需补漏，**6 份形同虚设**（11–21 行，连文件清单都没列全，如 `Framework/Windows/AGENTS.md` 不点名 `MainWindow.cs`/`ConfigWindow.cs`）。另有 13 个有代码的子目录**完全没有** AGENTS.md。最严重的是 `Modules/CombatRoutine/AGENTS.md`：39 行要覆盖 47 个文件，而 `Execution/`、`Hosting/`、`Hotkeys/` 三个子目录整段缺席——恰好是最近三次提交动的区域。
- **规格**：32 份共 2207 行，3 份严重漂移、11 份明显、14 份轻微、2 份无。漂移几乎全部集中在**宿主内部抽象**（`Provenance` token、`OriginFlags`、`CombatFramePhase`、`InvocationLeaseId`、UI mode、`NamedCommandId`），正是被当作过度设计砍掉的那些；而**面向作者的可观测行为契约**（执行窗口、weave 容量、帧/事件批、helper、加载协议、持久化文件）几乎零漂移。结论是明确的：规格的"行为面"维护得很好，**"实现面"一旦被写进规格就再也没回写**。
- **docs**：`architecture.md` 声称"17 个 Dalamud 服务"（实为 16，`CoreEntry.cs:52-68`）、点名了不存在的 `ServiceRegistrar.AddDalamudServices`、Mock 类名停在已被替换的 `MockGameClient/MockGameData`、缺 Contracts/Analyzers/Overlay/Renderer/ACR.Demo 五个项目；ABI 版本在 4 处写成 v8（代码是 v9，`PackageIdentity.cs:11`）；`acr-guide.html` 与 `package-authoring.md` 各自维护同一张每帧管线图且已分叉（html 仍写 `HotkeyKeys`）。

这三者是同一个问题：**没有一份材料以代码现状为准绳，且没有机制阻止它再次脱节**。现在做的成本已经高于当初写。

## What Changes

### 1. 逐模块 `AGENTS.md`：按体量设门槛，补齐与重写

- 重写 `Modules/CombatRoutine/AGENTS.md`（39 行 → 覆盖 47 个文件），并为其下按门槛单独成篇的子目录新建文档。
- 新建 `Modules/AGENTS.md`、`CombatRoutine/{Scheduling,Rotation,Timeline}` 等缺失文档；`Execution`/`Hosting`/`Hotkeys` 这类 3 文件以内的并入父级一节，不再各立一份。
- 补全 13 份"需补漏"（含两处与代码**直接矛盾**的断言：`Framework/Services/AGENTS.md` 的 `MockUiBuilder.WindowHandlePtr == IntPtr.Zero`、`Modules/Home/AGENTS.md` 的"验证密钥默认 123456 存储在 `AuthKey`"）。
- 扩写 6 份形同虚设的，使其至少点名本目录的每个顶层类型。
- 修正仓库根 `AGENTS.md` 对 `AEAssist4.Analyzers` 的错误描述（说成"目前含 AEAS0001"的纯检查工程，实为 7 条诊断 + 3 个源生成器）与 ABI 版本。

### 2. 规格：以行为契约为准，剥掉实现机制

- **删除已消失机制的 Requirement**：`Provenance` token / `OriginFlags` / `PolicyVersion` / `Capabilities`（横跨 `combat-routine-strategy-control` 与 `combat-routine-scheduling`）、`CombatFramePhase`、UI mode、`InvocationLeaseId`、rotation 内嵌 timeline 声明路径（`.Timeline()` 链、`RotationUi` 声明的变量词表、freeze 期 timeline 交叉校验）。
- **批量同步改名**：`AbiMajor 8 → 9`、全部 `*ActionV1` / `TimelinePublicationV1` 去 `V1` 后缀、`ICombatRoutinePackageEntry → IRoutinePackage`、`NamedCommandResult → NamedCommandOutcome`、`CombatFrame → ICombatFrame`、`NamedCommandId`/`NamedPlanId → Binding(BindingKind, Name)`。
- **修正与代码矛盾的断言**：`combat-routine-rotation-loading` 的 ABI 版本、`combat-routine-targeting` 说 `ErrorCode` 是"非本地化字符串"（实为 `enum ErrorCode : byte`）、`combat-routine-combat-snapshot` 的 `Availability.Partial`（不存在）、`combat-routine-package-demo` 点名的 6 个已不存在文件与 key。
- **判据**：只有当一条 Requirement 描述的是**作者或宿主观测到的行为**时才保留；描述宿主内部机制、类型名、调用顺序的一律改写或删除。新写内容只在**行为确实变了**时补入。
- **不以"照代码重新誊写一遍"为目标**——那只是把时钟拨回零。

### 3. docs：重画架构图，改为静态 SVG 内联

- 重写 `docs/architecture.md`（正文按代码现状修正），新增三份离线自包含 HTML 图文档：
  - **整体框架架构图**：三条宿主路径（Loader 跨 ALC 反射 / Simulator 预注册覆盖 / ACR 包 ALC）、DI 组合根与源生成器、MemApi 封装层、六个项目的关系。
  - **CombatRoutine 单帧逻辑时序图**：`App` 优先级管线 → `FrameCoordinator` → `ProcessFrame` 的十个阶段（热键 → 帧发布 → RunFrame → ExecuteFrame → SelectIntent → Commit/Submit），含跳帧、暂停、无 rotation 等旁路。
  - **ACR 架构图**：Contracts ABI 边界、包加载与 break-before-make 重载协议、作者可见面（resolver/plan/UI/hotkey/timeline JSON）与宿主内部面。
- 图**源文件**（`.mmd`）与**渲染产物**（`.svg`）分别入库，HTML 内联 SVG，延续"单文件可拿走、离线可用"的既有约定，同时把每份 3.5MB 降到几十 KB。
- 消除重复：同一张管线图在 `acr-guide.html` 与 `package-authoring.md` 各画一遍、break-before-make 叙述重复 4 处、发布目录约束重复 3 处——保留单一出处并互相引用。
- 全仓 ABI 版本号统一为 v9。

### 4. 顺手清理两处确凿死代码

- 删除 `Modules/CombatRoutine/Execution/CombatActionResult.cs`（全仓零引用）。
- 删除 `CombatRoutineModule.DrawEnumCombo`（私有方法，零调用点）。

**BREAKING**：无。不改任何运行时行为、不改 ABI、不动包加载协议。唯一的行为面变更是删除上述零引用代码。

## Capabilities

### New Capabilities

- `module-documentation`: 每个代码目录的 `AGENTS.md` 的存在门槛（何时该单独成篇）、最低内容要求（必须点名本目录的每个顶层类型与关键约定）、以及"代码变更影响较大时必须同步"的义务。
- `architecture-diagrams`: `docs/` 下架构图文档的载体约定——图源与渲染产物分离、成品离线自包含（内联 SVG、无外部 CDN/网络依赖）、重生成命令、以及"同一张图只在一处出现"的去重要求。

### Modified Capabilities

按漂移严重度分组，全部列出（每份都需要对应的 delta spec 文件）：

**严重**（规格点名的机制在代码里已不存在）
- `combat-routine-strategy-control`: 整条 "Provenance 是固定大小宿主 token" Requirement 指向已删机制；补入 `ExecutionEpoch`/`OwnerSessionKey`/`ControlConsumptionState`。
- `combat-routine-scheduling`: `CombatFramePhase.Execution` 作为逐帧全序 owner 的表述失效（无 phase 枚举，只剩单个 `OnFrameworkUpdate()`）；连带清理引用 provenance 的 scenario。
- `combat-routine-package-demo`: 点名的 6 个文件/key 已不存在（`BardTimeline.cs`、`GcdResolvers.cs`/`OgcdResolvers.cs`/`AlwaysResolvers.cs`、`demo.command.toggle`、`demo.plan.utility`）；"文件按 lane 命名"约定与现状结构不同。

**明显**（主要机制在，但点名类型/版本过时）
- `combat-routine-rotation-loading`: `AbiMajor 8 → 9`（5 个 scenario）、`ICombatRoutinePackageEntry → IRoutinePackage`、`*V1` 后缀。
- `combat-routine-fluent-rotation`: 删除 `Rotation.Timeline(...)` 链式能力与 freeze 期 timeline 交叉校验的描述（现由 JSON 加载期承担）。
- `combat-routine-control-panel`: `ControlValueSnapshot`/`NamedCommandId`/`NamedPlanId`/`InvocationLeaseId` 四个不存在的类型。
- `combat-routine-runtime-control`: `CombatRoutineSnapshot` 的实际字段集与规格要求的 7 类信息不符。
- `combat-routine-targeting`: `SlotAction` 不存在（已被 `ActionKind`/`ActionLane`/`ActionCatalogKey` 取代）；`ErrorCode` 类型断言错误。
- `combat-routine-acr-ui-host`: 已消失的 UI mode 收窄机制与 `_closing` 软标志。
- `combat-routine-hotkeys`: `NamedCommandId`/`NamedPlanId` → `Binding`。
- `combat-routine-encounter-timeline`: `TimelinePublicationV1` 与 `*V1` 后缀；"Contracts fluent builder helper"不存在。
- `combat-routine-trigger-timeline`: `*V1` 后缀；"目标引用在 rotation freeze 时校验"与实现不符（freeze 不校验 timeline）。
- `combat-routine-acr-authoring-context`: `CombatFrame` → `ICombatFrame`、`NamedCommandResult` → `NamedCommandOutcome`；timeline binding 原子发布不存在。
- `acr-authoring-guide`: Plan 状态机的 7 个取值（实为 `Idle/Active/Completed/Aborted/Cancelled`）；`.Resolver` 示例与自身 "no numeric priority" 要求矛盾。

**轻微但有具体矛盾**（单点不一致，delta 已确定）
- `combat-routine-combat-snapshot`: `Availability.Partial` 不存在（只在 `EventLossKind`）。
- `combat-routine-plans`: `PlanStepDeclaration` 多出 `Skip`/`Abort` 两种 outcome。
- `combat-routine-resolver-pipeline`: `ResolverResult` 无 `NoDecision` 诊断 reason 字段。
- `combat-routine-utility-actions`: Sprint/Potion/Item 挂在 `ICombatRoutineHostAbilities` 而非 `RotationContext`。
- `combat-routine-custom-ui`: tab key 前缀 `"bard.tab.debug"` 与代码 `"acr.demo.bard.tab.debug"` 不一致。
- `code-comment-localization`: 明确"领域缩写分节标题豁免"（如 `// ── GCD ──`），消除现有 13 处的歧义。

**待核对，仅在确认存在行为级漂移时才产生 delta**（10 份）
- `combat-routine-action-catalog`, `combat-routine-job-gauges`, `combat-routine-target-memory`, `combat-routine-target-selection`, `combat-routine-preference-settings`, `combat-routine-acr-i18n`, `combat-routine-authoring-diagnostics`, `combat-routine-bard-parity`: 上一轮标记为"轻微"，但**未指出任何具体矛盾**，多为纯实现面差异。按 design.md 决策 1 的判据，这类差异本就不该进规格，故不改写；每份实施时做一次核对，确认无行为级漂移即记录为"无需 delta"。
- `combat-routine-configuration`, `combat-routine-priority-requests`: 上一轮审计未覆盖，实施时先核对再定。

**无漂移，本次不动**：`combat-routine-execution-windows`、`combat-routine-authoring-helpers`。

## Impact

- **代码**：原计划只删两处零引用代码（`CombatActionResult.cs` 整文件、`DrawEnumCombo` 私有方法）。**实施中核对代码现状时又发现 4 个真 bug，经用户裁定一并修复**（详见 `design.md` 的缺陷登记与 `tasks.md` 的 2b/2c 两组）：
  1. **五个每帧服务根本没进 Update 管线**——`[Service]` 源生成器只产出 `AddSingleton<Self>()`/`AddSingleton<IX, Self>()`，而 `App` 按 `IEnumerable<IFrameworkUpdate>` 收集，全仓仅两处手工补了映射。后果包括 `FrameworkDispatcher` 的投递队列永不排空、`MemApiAction.AnimationLock` 恒 0。改成由源生成器自动补，并加回归测试。
  2. **生产上目标记忆永远是空的**——`MemApiCombatFrameSnapshotSource.TryReadUserTargetObservation` 是个恒返回 `false` 的桩，导致 `LastSelected*` 三类目标必然解析失败。
  3. **timeline 触发绑定 `PriorityRequest` 的热键会被静默丢弃**——走的 `Dispatch` 重载只处理 `Command`/`Plan`。
  4. **demo 的 `Timelines/default/bard.json` 从未被加载过**——文件名必须等于 `RotationId`（`demo.bard`）。
  仍不改 ABI、包加载协议与持久化格式。
- **文档**：重写 14 份 + 新建约 7 份 `AGENTS.md`；重写 `docs/architecture.md`；新增 3 份 HTML 图文档与配套 `.mmd`/`.svg`；修正 `acr-guide.html`、`package-authoring.md`、`demo-bard.md`、`release-baseline.md` 中的 ABI 版本与重复内容。
- **规格**：约 30 份 delta spec（3 严重 + 11 明显 + 14 轻微 + 2 待评估）。
- **工具链**：新增一条开发期命令（mermaid → SVG）。仓库不引入 `package.json`，用 `npx` 调用，无构建期依赖；离线环境退化为手工编辑已入库的 SVG。
- **风险**：本变更几乎全是文本，主要风险是"改错了文档而没人发现"。缓解：所有事实性主张以 `路径:行号` 为据；规格改动逐条对照 `src` 核对；验证阶段跑完整构建与测试（应为 0 改动、0 失败）以证明没有误伤代码。
