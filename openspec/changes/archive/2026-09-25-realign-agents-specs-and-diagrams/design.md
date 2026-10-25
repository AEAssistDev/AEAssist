## Context

动机见 `proposal.md`。这里只列影响方案形状的约束。

**三套材料的分工现状是混乱的。** 同一个事实（比如"每帧管线有哪几个阶段"）目前在三处各写一遍：`docs/acr-guide.html:75` 的 mermaid flowchart、`docs/combat-routine-package-authoring.md:39` 的同一张 flowchart（节点一一对应）、`src/AEAssist4/Modules/CombatRoutine/AGENTS.md:15` 的文字版。break-before-make 的重载叙述重复 4 处，发布目录约束重复 3 处。重复本身不是问题，问题是它们各自演化、互相矛盾——`docs/architecture.md` 已被 `src/*/AGENTS.md` 反超，`acr-guide.html` 仍写 `HotkeyKeys` 而代码早已是 `VirtualKeys`。

**规格漂移有一个高度规则的形状。** 逐标识符回查 32 份规格后，漂移几乎全部落在"宿主内部抽象"上：`Provenance` / `OriginFlags` / `PolicyVersion` / `Capabilities` / `CombatFramePhase` / `InvocationLeaseId` / UI mode / `NamedCommandId` / `NamedPlanId`。这些无一例外是 `b7c3c7c 去掉一些过度设计的东西` 与 `83b9a92 ACR深度重构` 砍掉的东西。反过来，**面向作者的可观测行为契约几乎零漂移**：执行窗口公式（`ExecutionWindowGates.cs:13-27` 与 `spec.md:79` 逐项对应）、weave 容量、帧/事件批完整性、`FrameQuery` 的 12 个 helper、七种 AOE 形状、加载协议、持久化文件名——`combat-routine-execution-windows` 与 `combat-routine-authoring-helpers` 两份 132/96 行的规格漂移等级是**无**。

这个对照是整个设计的依据：**规格里写实现机制的部分会漂移，写可观测行为的部分不会。**

**技术栈约束。** Node v22 与 npm 可用（`npm view @mermaid-js/mermaid-cli` → 12.0.0）。仓库当前没有任何 `package.json`，也没有前端构建；文档是纯静态资产。

## Goals / Non-Goals

**Goals:**

- 让 `AGENTS.md`、`openspec/specs/`、`docs/` 三者各自有明确的读者与职责，同一事实只在一处详述。
- 把"会漂移的东西"从规格里移出去，使规格的维护成本降到"只在本变更改变可观测行为时才需要动"。
- 架构图从"源码内联渲染器"转成"可离线打开、体积可接受"的静态资产，同时保证图本身可改。
- 所有事实性主张可核查（附 `路径:行号`），使下一次 review 能用机器核对而不是靠人重读。

**Non-Goals:**

- 不重写代码。除两处零引用删除（见 proposal）外不动 `src`。
- 不把规格扩写成"项目百科"。规格不描述测试策略、目录布局、命名约定——那些属于 `AGENTS.md` 和 `.editorconfig`。
- 不追求把 32 份规格的漂移一次清零。漂移等级"轻微"且上一轮审计未指出具体矛盾的 8 份，本变更只做核对、不做无依据的改写。
- 不引入文档生成工具链（不装 pandoc / docsify / 静态站点生成器）。图用一条 `npx` 命令生成，不新增构建期依赖。

## Decisions

### 决策 1：规格的判据——"实现可换而行为不变"的就不进规格

采纳"行为契约优先"（用户在四个选项中选定）。可操作判据：

> 如果一段描述所指的机制**整个换掉、换成任意其他实现**，而作者/宿主观测到的行为不变，那它不属于规格。

按此判据的三类处置：

| 现有写法 | 处置 | 例子 |
|---|---|---|
| 描述已删除的内部机制 | **整条 Requirement 删除**（用 `## REMOVED Requirements`，附 Reason/Migration） | `Provenance 是固定大小宿主 token`（`combat-routine-strategy-control/spec.md:35`） |
| 描述内部类型名，但行为仍在 | **改写为行为表述**（`## MODIFIED Requirements`） | `CombatFramePhase.Execution 是逐帧全序唯一 owner`（`combat-routine-scheduling/spec.md:10`）→ "宿主 SHALL 每帧按固定顺序运行一次完整决策管线" |
| 纯改名 | **`## RENAMED Requirements`** 或随 MODIFIED 一并改 | `*ActionV1` / `TimelinePublicationV1` 去 `V1`；`ICombatRoutinePackageEntry → IRoutinePackage` |

**为什么不选"代码现状全量回写"**：那会让规格与代码一一对应，于是每次重构都作废十几份规格——这正是本次漂移的成因。**为什么不选"只修硬伤"**：硬伤只是症状，判据不改的话下次重构照样漂。

**代价（明确接受）**：规格会变得比现在"浅"——读规格不再能知道宿主内部怎么实现。这是有意的：想了解实现的人该读 `AGENTS.md` 和代码，规格负责的是"不能随便改的行为"。

### 决策 2：三套材料各写什么——按读者切分，同一事实只详述一处

| 材料 | 读者 | 写什么 | 不写什么 |
|---|---|---|---|
| `src/**/AGENTS.md` | 要改这个目录的人 | 目录内每个顶层类型的职责、本目录特有约定、容易踩的坑、关键调用顺序 | 跨系统的行为契约（引用规格）、架构总览（引用 docs） |
| `openspec/specs/**` | 依赖这个行为的人 | 可观测行为、输入输出、错误条件、可测试场景 | 内部类型名、文件布局、调用顺序 |
| `docs/**` | 使用/集成这个系统的人 | 架构、时序、跨项目关系、图 | 逐类型的职责（引用 AGENTS.md） |

执行规则：**当同一个事实在第二处出现时，第二处只写一行指针。** 已有的重复按此收敛，只在 `docs/` 保留图示版、在 `AGENTS.md` 保留"本目录怎么改"版，两边都链到规格作为行为的唯一出处。

**替代方案**：合并成一份大文档。否决——三份材料的更新频率和读者完全不同，合并后每次改代码都要重读架构总览。

### 决策 3：`AGENTS.md` 的粒度门槛

采用"按体量设门槛"（用户选定）：**文件数 ≥4，或目录内存在 >300 行的文件，才单独成篇。**

按此门槛的落点：

- **单独成篇（新建）**：`Modules/`（父级）、`CombatRoutine/Scheduling/`（12 文件）、`CombatRoutine/Rotation/`（6 文件，`RotationManager.cs` 536 行）、`CombatRoutine/Timeline/`（4 文件）、`CombatRoutine/Authoring/`（4 文件）、`Framework/Async/`、`Framework/Log/`、`Browsingway.Renderer/`、`ACR.Demo/Kit/`。
- **并入父级一节**：`CombatRoutine/Execution/`（1 文件）、`CombatRoutine/Hosting/`（1 文件）、`CombatRoutine/Hotkeys/`（3 文件）、`CombatRoutine/Strategy/`（3 文件）。
- **`CombatRoutine/Targeting/`** 已有文档且 9 文件，保留并补漏。

**为什么不选"每个子目录一份"**：会产出大量 15 行以下、内容只是转发父级的文件——正是本次要清理的"形同虚设"状态。门槛的意义是让"有独立文档"本身携带信息量。

### 决策 4：图用 `.mmd` 源 + `.svg` 产物 + 自包含 HTML

采纳"静态 SVG，内联进自包含 HTML"（用户选定），并补一条：**图源与产物都入库**。

- `docs/diagrams/*.mmd` —— 图的唯一出处，可 diff、可改。
- `docs/diagrams/*.svg` —— 渲染产物，入库，使没有 Node 的环境也能看。
- `docs/*.html` —— 自包含：内联 SVG、内联样式，**无外部 CDN、无网络依赖**（延续 `2026-07-13-acr-authoring-v5-delegate-first` 确立的离线约定）。

生成命令写成仓库里可复制的一行，不装 `package.json`：

```
npx -y @mermaid-js/mermaid-cli -i docs/diagrams/<name>.mmd -o docs/diagrams/<name>.svg
```

**若渲染链路不可用**（Chromium 下载失败 / 离线），退化为手工编辑已入库的 SVG——产物已入库正是为了让这条退路可行。

**代价（明确接受）**：改图要重跑一条命令。换来的是每份文档从 3.5MB 降到几十 KB（现有 `acr-guide.html` 的 3.5MB 中只有约 290 行是真内容，其余是内联的 `mermaid.min.js`）。`acr-guide.html` 自身**本次不迁移**——它已上线且图能用；只在复制的渲染器与新增文档冲突前不动它，留作后续。

### 决策 5：事实主张必须带 `路径:行号`

`AGENTS.md` 里每一句"某某做了什么"的主张，附 `文件:行号`。规格里凡引用代码处的具体数值或公式，同样附出处。

理由不是好看：本次审计能给出可执行的结论，全靠 `路径:行号` 让每条主张都能被回查。没有这个，下一次只能靠人重读 2.16 万行。

**代价**：行号会随时间失效。接受——失效的行号指向改过的代码，正是"这里需要重新核对"的信号，比一句没有出处的断言更好。

### 决策 6：ABI 版本号只在一处写死

`AbiMajor`/`AbiMinor` 是唯一一个"每次 record struct 布局变更都要改"的数字，却散落在 4 处文档里（`acr-guide.html:38`、`release-baseline.md:5`、`demo-bard.md:7`、`src/AEAssist4/AGENTS.md:31`），已经全部过时（代码是 v9，`PackageIdentity.cs:11`）。

规则：**`docs/combat-routine-release-baseline.md` 是唯一写死版本号的地方**，并注明"ABI 布局变更时改这里"；其余文档不写数字，改为一句话指针。

### 决策 7：验证靠"机器核对声明"，不靠人重读

文本变更的风险是"改错了没人发现"。三条低成本机制：

1. **文件清单核对**：实施后对每份 `AGENTS.md` 用它声明的类型/文件清单与 `find`/`grep` 的实际结果做一次 diff，零差异才算过。
2. **悬空标识符扫描**：把本次修改过的文档里出现的所有反引号标识符提取出来，逐个在 `src` 里 grep；零命中即失败。
3. **代码未被误伤的证明**：完整构建 + 全量测试，结果必须与改动前一致（预期 327 通过 / 0 失败），证明这是纯文本变更。

## Risks / Trade-offs

- **风险：规格变浅后"信息丢失"** → 缓解：删除的机制在 delta 里用 `## REMOVED Requirements` 显式记录 Reason，归档时保留在变更历史里；读者仍能从 `AGENTS.md` 找到实现细节。
- **风险：`npx` 拉 Chromium 在企业网络/离线环境失败** → 缓解：`.svg` 产物入库，退化路径是手工编辑 SVG；实施第一步就是验证这条命令真的能跑通。
- **风险：批量改 20+ 份规格时引入新的错误主张** → 缓解：决策 5 的行号要求 + 决策 7 的悬空标识符扫描；且每份 delta 只改审计已确证的条目，不做"顺手重写"。
- **风险：范围过大，中途停下会留下半迁移状态** → 缓解：任务按"每份文档/每份规格自成一个可提交单元"切，任一时刻停下，已完成的单元都是自洽的。
- **权衡：本次不做 `acr-guide.html` 的载体迁移** → 它与 `package-authoring.md` 的重复只做内容去重，渲染器内联的 2.8MB 保留。代价是那个文件继续臃肿；好处是不碰已上线的作者手册，把风险留到下一次单独的小变更。

## Migration Plan

无运行时迁移。文档与规格是纯文本资产，回滚即 `git revert`。

顺序上先做**规格**（决策 1 的判据一旦落地，`AGENTS.md` 和 `docs` 引用的行为描述才有稳定出处），再做 **`AGENTS.md`**，最后做 **`docs` 与图**——图是最下游的产物，它引用的行为描述此时已经定稿。

## 实施中发现的最严重缺陷：五个每帧服务根本没进 Update 管线（**已在本变更内修复**）

> **结论先行**：这个缺陷最初判为"另开变更"，用户改为"本次修掉"，第一版修法（手工补 `TryAddEnumerable`）撞上模拟器的 Mock 替换后回退，最终按"改源生成器"落地。修复内容见本节末尾。

**这是本次核对最有价值的产出，严重程度远超文档漂移。**

`App.Initialize` 收集每帧服务的唯一方式是按接口枚举：`services.GetServices<IFrameworkUpdate>()`（`src/AEAssist4/App.cs:51-53`）。而 `[Service]` 源生成器产出的注册**永远不是** `IFrameworkUpdate`：

- `[Service]` → `services.AddSingleton<Self>()`
- `[Service(typeof(IXxx))]` → `services.AddSingleton<IXxx, Self>()`

生成产物是铁证（`src/AEAssist4/obj/generated/AEAssist4.Analyzers/AEAssist4.Analyzers.ServiceRegistrationGenerator/GeneratedRegistrations.g.cs`，全文 55 行）：里面**一条 `AddSingleton<IFrameworkUpdate, X>()` 都没有**，`FrameworkDispatcher`/`TimerManager`/`ModuleManager` 是裸 `AddSingleton<Self>()`，`MemApiAction`/`MemApiParty` 注册成 `IMemApiAction`/`IMemApiParty`。

全仓只有两处把服务注册成 `IFrameworkUpdate`——`Framework/Di/ServiceRegistrar.cs:44`（`OverlayService`）与 `:46`（`CombatRoutineFrameCoordinator`）。**所以 `App._updates` 实际只有这两个。**

于是以下五个实现 `IFrameworkUpdate` 的服务，每帧回调从不执行：

| 服务 | 声明的 Priority | 停摆的后果 |
|---|---|---|
| `FrameworkDispatcher` | 0 | `OnFrameworkUpdate` 不跑 → `_pending` 队列永不排空 → 从**非框架线程** `await SwitchToFrameworkThread()` 永久挂起（`FrameworkDispatcher.cs:53-60` 只入队，`:62-77` 才是唯一的排空点）。消费者：`Browsingway/DependencyManager.cs:122`、`Modules/Home/HomeModule.cs:188` |
| `TimerManager` | 1 | 定时器不触发 |
| `MemApiParty` | 2 | 队伍缓存不刷新（当前无消费者，暂无可见影响） |
| `MemApiAction` | 3 | **`AnimationLock` 恒为 0**——它唯一缓存的字段（`MemApiAction.cs:38`），其余全部实时读游戏。直接歪掉 `CombatScheduler.CalculateWindow`：`weavesThatFit`（`:326-327`）拿 `AnimationLockMs` 当已消耗，恒 0 会**高估**可插数；`ogcdQueueOpen`（`:342`）要求 `AnimationLockMs <= 0`，恒 0 使其**恒真** |
| `ModuleManager` | 6 | `IModule.Update()` 不被调用（当前无模块覆写它，暂无可见影响，但是个地雷） |

**为什么测试没拦住**：`FrameworkThreadingTests` 是直接 `new TimerManager()` / `new FrameworkDispatcher()` 然后手工 pump 的（`:114`、`:79-80`），从不经过 DI；`ProductionAcceptanceTests.cs:76-88` 只断言类型的接口声明，不看注册。**没有任何测试覆盖 `App` 的 Update 管线的实际内容。**

**成因**：从 `[Update]` 迁移到 `[Service]` 时的遗漏。`FrameworkDispatcher.cs:14-15` 的注释白纸黑字写着"队列只在每帧由 `App.OnFrameworkUpdate` 排空"——这个前提已经不成立了。分析器 `AEAS0006`（"`IFrameworkUpdate` 实现类必须注册服务，由 App 从 DI 容器统一收集进 Update 管线"）描述的正是设计意图，而实现没有兑现它。

**本篇文档变更的处置——注意这里不用"以代码为准"**：本变更的原则是"文档描述与代码不符时以代码为准"，但这一处是**文档与分析器表述的是一条不变量，而代码违反了它**。把文档改成"实际上收不到"会把 bug 固化进文档。因此这四份文档（`src/AEAssist4/AGENTS.md`、`Framework/Services/AGENTS.md`、`Framework/Lifecycle/AGENTS.md`、`Framework/Di/AGENTS.md`）关于"`[Service]` 即可被 App 收集"的表述**保留**，仅加一句指向本缺陷的注记。

**修法比看起来难，试过一版并回退了。** 已实测的结论：

1. **`FrameworkDispatcher` / `TimerManager` / `ModuleManager` 好办**——它们注册成自身（`AddSingleton<Self>()`），补一行 `TryAddEnumerable(ServiceDescriptor.Singleton<IFrameworkUpdate, Self>(sp => sp.GetRequiredService<Self>()))` 即可。**工厂形式是必须的**：换成 `AddSingleton<IFrameworkUpdate, T>()` 会构造出第二个实例，而 `ModuleManager` 在构造函数里订阅 `IChatGui.ChatMessage`、`FrameworkDispatcher` 的框架线程标记只打在被 `GetRequiredService` 解析到的那一个实例上。
2. **`MemApiAction` / `MemApiParty` 会撞上模拟器的替换模式，这是真正的难点**。它们标的是 `[Service(typeof(IMemApiAction))]`，只按接口注册，所以工厂里必须"解析接口再转型"；而模拟器的 `SimulatorWindow.ReplaceSingleton<IMemApiAction>(s, _bardScenarios)` 会把 `IMemApiAction` 整体换成 `BardScenarioController`（`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs:27`，它实现了 `ICombatFrameSnapshotSource` 与 `IMemApiAction`，**但不是 `IFrameworkUpdate`**）。于是 `(MemApiAction)sp.GetRequiredService<IMemApiAction>()` 抛 `InvalidCastException`，挂在 `App.Initialize` 的 `GetServices<IFrameworkUpdate>()` 上，模拟器直接起不来。这个替换是仓库里一等的"深度模拟"机制，不是可以绕开的边角。
3. **顺带实测**：`ServiceDescriptor.Singleton<TService, TImplementation>(factory)` 这个重载**不记录 `ImplementationType`**（读出来恒为 null），所以测试不能靠 `descriptor.ImplementationType` 判断注册了谁，必须真解析容器、拿实例类型比对。我写过一版这样的测试，它在修复生效时通过、把修复 stash 掉后失败（失败原因正确），是一张有效的回归网——随修复一起回退了，可直接复用。

**最终采用的修法（选项 C，改源生成器）**：

`ServiceRegistrationGenerator` 新增"这个类是否实现 `IFrameworkUpdate`"的检测（`ServiceRegistrationGenerator.cs:19,42`，按全限定名字符串匹配，与现有 `ServiceAttr` 的匹配方式一致，仍然不引用 Core），并在 `EmitFrameworkUpdate`（`:121`）里为每个这样的类补一条：

```csharp
services.TryAddEnumerable(ServiceDescriptor.Singleton<IFrameworkUpdate, Impl>(static sp => sp.GetRequiredService<Impl>()));
```

三个配套决定：

1. **工厂必须解析已注册的单例**，不能写成 `AddSingleton<IFrameworkUpdate, Impl>()`——后者会构造第二个实例，而 `ModuleManager` 在构造函数里订阅 `IChatGui.ChatMessage`、`FrameworkDispatcher` 的框架线程标记只打在被解析的那一个上。
2. **只按接口注册的类补成"具体类型自注册 + 接口指向它"**（`MemApiAction` 标 `[Service(typeof(IMemApiAction))]`）。这样管线那条解析具体类型就拿到同一个单例，不必转型——转型正是第一版修法撞墙的地方。模拟器的 `ReplaceSingleton<IMemApiAction>(s, _bardScenarios)` 只换掉接口那条，管线那条仍然指向真实的 `MemApiAction`（它的 `OnFrameworkUpdate` 在模拟器里因 `ActionManager.Instance()` 为 null 直接返回）。
3. **删掉 `ServiceRegistrar.cs` 原有的两条手工 `TryAddEnumerable`**（`OverlayService`、`CombatRoutineFrameCoordinator`），否则与生成物重复、每帧调用两次。

**验证**：新增回归测试 `test/AEAssist4.CombatRoutine.Tests/UpdatePipelineTests.cs`——解析真容器、拿 `GetServices<IFrameworkUpdate>()` 的**实例类型**与程序集内全部 `IFrameworkUpdate` 实现比对（不能看 `ServiceDescriptor.ImplementationType`，工厂形式的重载不记录它）。实测该测试在撤掉修复时失败、加上后通过。构建 0 错误、警告数与基线一致（20）；测试 328 通过 / 0 失败（327 + 新增 1）；`--bard-smoke` 真实退出码 0。

**连带修正的文档**：`src/AEAssist4/AGENTS.md`、`Framework/Di/AGENTS.md`、`Framework/Services/AGENTS.md` 三处在缺陷存在期间被写成了"光有 `[Service]` 不会进管线、还要手工补映射"——修复后这条规则反了，已一并改正。`Framework/Lifecycle/AGENTS.md` 原本就说"实现该接口的类由 App 自动收集"，修复后重新成立，未动。

## 实施中发现的其他真实缺陷（1、2、6 已在本变更内修复，其余待独立变更）

把规格按"以代码为准"重写时，挖出了这批**不是文档漂移、而是代码本身有问题**的条目。其中 1、2、6 已按要求修复并验证，其余只记录、建议各自开独立变更。

### 缺陷 1：timeline 触发的热键 action，若绑定的是 `PriorityRequest` 会被静默丢弃（**已修**）

`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatRoutineService.cs:150-159` 处理 `HotkeyInvocationAction` 时取 `h.Binding` 后调 `BindingDispatcher.Dispatch(Binding, …)`——而该重载只处理 `Command` 与 `Plan` 两种，其余落到 `_ => false`（`Authoring/BindingDispatcher.cs:43-49`）。物理热键的 `PriorityRequest` 走的是**另一个**重载（`Hotkeys/CombatRoutineHotkeys.cs:20`）。

后果：作者在 timeline JSON 里触发一个绑定到 `PriorityRequest` 的热键，不报错、不生效，静默 Rejected。

**修法**：`CombatRoutineService` 的 timeline 派发按物理热键同样的口径分流——热键的 `Binding.Kind` 是 `PriorityRequest` 时，从 `Definition.PriorityRequests` 里按 `SourceKey == Binding.Name` 取模板，走模板重载派发（与 `RotationUiService.cs:291-292` 的判定一致）；其余仍走 Binding 重载。`SettingMutationAction` 与"未声明的 hotkey key"两条早退路径保持不变。

**影响面**：demo 声明了 5 个 `PriorityRequest` 绑定的热键（`BardRequests.cs:35-40`），但 demo 的 timeline 只触发 Plan 绑定的 `hotkey.opener`（`Timelines/default/demo.bard.json:34`），所以这条修复在 demo 上走不到——它影响的是任何在 timeline 里触发 `hotkey.wardens-paean` 之类的 ACR。

**验证缺口（如实记录）**：没有自动化测试覆盖这条路径。测试里只有 `TimelineRuntime` 层面的排队断言（`HotkeyInvocationTests`），服务层的派发分流需要 package 级 harness（带 `RotationUi` 声明的 rotation），当前测试基建没有。**这与缺陷 6 能潜伏至今是同一类问题**——只测到中间层，生产分支没人走。

### 缺陷 2：demo 的 timeline 文件永远加载不到（**已修**）

加载器用 `rotation.Identity.RotationId.Value` 拼文件名（`Scheduling/CombatRoutineService.cs:176`），demo 的 rotation id 是 `demo.bard`（`src/AEAssist.ACR.Demo/Bard/BardRotationEntry.cs:12`），于是它去找 `demo.bard.json`；而仓库里实际是 `src/AEAssist.ACR.Demo/Timelines/default/bard.json`。

后果：这份 timeline 资产是死的，从未被加载过。

**修法**：改资产文件名而不是改 rotation id——文件名必须等于 `RotationId` 是加载器的硬规则，而 `demo.bard` 这个身份还牵着 i18n key 前缀等一串东西。`git mv` 到 `Timelines/default/demo.bard.json`；同步更新 `combat-routine-package-demo` 的 delta（新增一条 `Demo 提供外部 Timeline 示例` 的 MODIFIED，把"文件名必须与 RotationId 逐字相等，拼错只得到 `NotFound` 且不报错"写成显式要求）、`src/AEAssist.ACR.Demo/AGENTS.md`、`Timeline/AGENTS.md`。

**验证**：新增回归测试 `EncounterTimelineLoaderTests.DemoPackageTimelineFileMatchesItsRotationId`——用 `TestPackage.FromDemo()` 定位真实 demo 包，调 `EncounterTimelineLoader.Load`，断言 outcome 不是 `NotFound`/`InvalidJson` 且 `FilePath` 以 `demo.bard.json` 结尾。**实测把文件改回 `bard.json` 该测试失败、改回来通过**，是有效的回归网。

### 缺陷 3：`ErrorCode.SourceUnavailable` 是死枚举成员

`Targeting/ActionTargetResolver.cs:6` 的注释明写"已发布的帧保证采样连贯，因此不存在『分区不可用』分支"；`CurrentTarget` 缺失时返回的是 `TargetMissing`（同文件 :22-23）。`SourceUnavailable`（`Contracts/Rotation/RotationValues.cs:336`）只剩枚举成员，目标解析路径永不产生它，`CombatScheduler.cs:187,766` 对它的比较是死分支。

规格里有两条 scenario 依赖这个不可能发生的状态（`combat-routine-targeting` 的「所需分区不可用」与「Current-target source is unavailable」）。

**本变更的处置**：缺陷 3 不改代码，涉及的 scenario 按"规格以代码为准"改写为 `TargetMissing`，以描述真实行为；缺陷 1、2 已按上面的修法修掉。

### 缺陷 4：加载落地前用户改的热键会被磁盘旧值覆盖

`Authoring/RotationUiService.cs:352` 的 hotkey 恢复分支缺 `_hotkeyDirty` 检查，而同一 if-else 链的其余三支都有（`:329`、`:337`、`:345`）。后果：异步加载完成回填设置时，用户在等待期间改过的热键被磁盘上的旧值盖掉。

### 缺陷 5：规格与代码在"窗口全关时 Always 车道仍跑"上矛盾

（本变更原本把 `combat-routine-execution-windows` 判为"无漂移、不动"，此条由实施阶段的核对推翻该判断。）

该规格的 scenario 断言"`CanSubmitGcd` 与 `CanSubmitOgcd` 均为 false 时本次 Update 不调用动作决策 callback"。但 `Scheduling/CombatScheduler.cs:483-491` 的 `ResolveLanes` **无条件加入 `Always` 车道**——两条窗口都关时 Always lane 的 resolver 回调仍会被调用，窗口只在 `ExecutionWindowGates.Allows` 与提交阶段拦住候选。

后果不只是文档：作者写一个 Always 车道规则，在窗口全关时它仍会执行（只是结果被后续 gate 拒绝）。若该 scenario 是设计意图，这是实现缺陷；若代码是意图，规格要改。**本变更不裁决**，登记待独立变更。

### 缺陷 6：生产上目标记忆永远是空的，`LastSelected*` 三类目标必然解析失败（**已实测确认，已修**）

生产里 `ICombatFrameSnapshotSource` 的唯一实现是 `MemApiCombatFrameSnapshotSource`，而它的 `TryReadUserTargetObservation` 是个恒返回 `false` 的桩：

```csharp
// src/AEAssist4/Framework/MemApi/MemApiCombatFrameSnapshotSource.cs:260
public bool TryReadUserTargetObservation(out UserTargetObservation observation) { observation = default; return false; }
```

链式后果：

1. `Targeting/CombatFramePublisher.cs:95` 的 `if (_source.TryReadUserTargetObservation(out var observation))` 在生产上永远不成立 → 目标记忆从不被写入 → 每帧发布的 `frame.TargetMemory` 恒为空。
2. `Targeting/ActionTargetResolver.cs:38-42` 对 `ActionTargetKind.LastSelectedHostile / LastSelectedPartyMember / Friendly` 读 `frame.TargetMemory`，拿到 null 就 `return TargetResolution.Error(ErrorCode.TargetMissing)`。
3. Demo 诗人的「守护神庇护」「自然之赐」两个热键正是 `LastSelectedPartyMember`（`src/AEAssist.ACR.Demo/Bard/BardRequests.cs:26-27`）——**它们从来就不可能成功**。

**为什么一直没被发现**：测试与模拟器的 `ICombatFrameSnapshotSource` 实现全都返回 `true`（`test/.../HeadlessCombatHarness.cs`、`CombatContractsTests.cs:440`、`ProductionAcceptanceTests.cs:586`、`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs:171`）。也就是说**这个缺口只在真实游戏内可见**，全部自动化验证路径都绕过了它。该成员自 `b1a36d4` 加入后从未实现。

**修法（已落地）**：在 `MemApiCombatFrameSnapshotSource` 里实现，只上报**目标真变了**的那一帧——每帧上报"当前目标"就是规格明令禁止的"当前目标轮询"，那会让宿主为某个动作临时切的目标被记成"玩家选过的"。两点细节：

- **首次观测只播种、不上报**，与同文件 `ReadActionSequence` 的播种语义一致（`MemApiAction.cs:320-327`）：插件刚加载或刚切区域时已经选着的目标，不是"玩家刚刚选中"。
- 分类复用同文件已有的 `GetCategory`（`:305-313`），party member 同时落 party/friendly 由 `TargetMemory.Remember` 保证。

**规格里"宿主程序设目标不得产生 observation"这一条，实现上不需要额外处理**：能程序化设目标的只有 `IMemApiTarget.SetTarget`/`ClearTarget`，而这两个成员**全仓零调用者**——事实上**整个 `IMemApiTarget` 接口在生产里没有任何消费者**（除了它自己的实现 `MemApiTarget.cs` 和模拟器的 Mock，没有一处注入它）。也就是说 `MemApiTarget` 那 212 行是死代码，程序化设目标这条路今天根本不存在。这一点值得单独记一条：如果哪天要启用它，`Origin.Programmatic` 的污染标记必须同时补上，否则那次改动会悄悄破坏目标记忆。

**验证缺口（如实记录）**：仍然**没有**自动化测试覆盖这个适配器。要测就得先有 `IGameObject`/`IPlayerCharacter` 的假实现（仓库里目前一个都没有），并让 `MockObjectTable.LocalPlayer` 可写——那是一笔独立的测试基建投入。所以这次修的是逻辑本身，**不是它被验证了**；这条恰好是缺陷本身能潜伏至今的同一个原因（测试全走 Mock 源，生产分支没人走）。

### 缺陷 7：整套 authoring diagnostics 没有生产接线

`ICombatDiagnosticsProvider` 零实现；`CombatDiagnosticsAggregator`（`Authoring/CombatDiagnostics.cs:137`）在 `src/` 内从未被构造。生产诊断视图只有 `Modules/CombatRoutine/CombatRoutineModule.cs:216` 那一行文本。即 `combat-routine-authoring-diagnostics` 的第一条 Requirement 是**未实现**，不是被推翻——所以规格不动，登记待补。

另有两处字面冲突供登记：`CombatDiagnosticRecord` 没有包会话 key / step key 字段；`Rotation/PackageInvocationRegistry.cs:121` 的 `Record($"SettingFault:{exception.Message}")` 保留了包内字符串，与该规格 Requirement 5 的"SHALL NOT retain … package strings"字面冲突。

### 缺陷 8：可读性 review 契约点名了一个不存在的文件，而守护它的测试是空转的

`test/AEAssist4.CombatRoutine.Tests/Assets/bard-review-contract.json:41` 的 `owner` 是 `src/AEAssist.ACR.Demo/Bard/BardResolverSetup.cs`，实际文件在 `src/AEAssist.ACR.Demo/Bard/Resolvers/BardResolverSetup.cs`（多一层 `Resolvers/`）。

要命的是守护它的测试：`BardReadabilityReviewTests.cs:48` 断言的是 `edit.Owner == "src/AEAssist.ACR.Demo/Bard/BardResolverSetup.cs"`——把 JSON 里的值和一个硬编码的**同一个过期字符串**对照，所以永远通过。这个契约的作用是"告诉做 review 的人该改哪个文件"，现在它指向一个不存在的路径，而测试不会报警。

**本变更的处置**：不改（改 JSON 要同步改测试字面量，且该契约的实际语义"owner 是 BardResolverSetup"没变，只是路径过期）。已登记，随文档一并说明。

### 其余低危发现（登记，不改）

- **无生产消费者的类型**（只有测试在用，`src` 内零引用）：`Timeline/TimelineVariableStore.cs` 的 `ITimelineVariableStore` 是**全仓零引用**（连测试都没用），其实现 `TimelineVariableStore` 仅测试使用；`Targeting/TargetSelector.cs` 的 `TargetSelector`、`Targeting/TargetMemory.cs` 的 `ObserveSelection`、`Authoring/CombatDiagnostics.cs` 整组（`CombatDiagnostics`/`CombatDiagnosticsAggregator`）同样只有测试消费者。
  **`Targeting/FramePublishDiagnostics.cs` 不在此列**——它被 `CombatFramePublisher` 生产使用（此前一轮审计曾误判为死代码，已核实推翻）。
- `Authoring/AtomicJsonStore.cs:30` 的注释把 `Accepted` 标为"（写盘成功）"，但 `QueueSave` 只入队（`:102-114`），真实失败记进 `State` 而不抛。注释与实现不符。
- `Timeline/EncounterTimelineLoader.cs:32` 的 `JsonOptions` 是死字段（实际解析走 `JsonDocument`，`TimelineJsonReader.cs:14`）。
- **又一组零调用者的回调**：`IWebModuleHandler.OnClientConnected` / `OnClientDisconnected`（`Framework/Modules/IWebModuleHandler.cs:10-11`）全仓只有接口声明与 `HomeModule` 的空实现（`Modules/Home/HomeModule.cs:255,257`）；路由层真正暴露的 `WebModuleRouter.ClientConnectionChanged`（`Framework/Web/WebModuleRouter.cs:17`）**也没有订阅者**。
- `Log/CoreLogger.cs:9` 的 `LogLevel` 枚举全仓零使用者——它不是能切的级别开关（真正的级别由 `:36-40` 的 `#if DEBUG` 与 `LoggingLevelSwitch` 决定）。
- `Framework/Modules/AGENTS.md` 曾把外部模块写成可用能力，实际 `ModuleManager.LoadExternalModules`（`Framework/Modules/ModuleManager.cs:104`）零调用点、`ExternalModuleEntry` 只被这段死代码引用，仓库里也没有 `modules.json`。文档已按实况改写。

### 附：一份无法归档的陈旧变更（不阻塞本变更）

`openspec/changes/2026-09-25-remove-session-id-and-strict-reload/` 的 delta 内容**早已同步进主规格**，但它的 ADDED 块 `### Requirement: 入口程序集以流方式加载` 与主规格现有同名 Requirement 冲突，实测归档直接失败（`archive_spec_update_failed`，`No files were changed`）。其 delta 文本也已过时——写的是"加载 SHALL NOT 带 .pdb"，而主规格现文是"pdb 存在就一并读入 + 三种失败退回无符号"。

它当前状态**谁也归档不了**，所以不构成本变更的阻塞，但它是个必须清理的残留。本变更不动它；建议在后续变更里裁定是修正它的 delta 还是整份废弃。

**裁定（本变更归档之后、提交之前）：整份废弃，目录已删除。** 它的 delta 内容逐条都已在主规格里（REMOVED 的目标已不在、ADDED 的已存在），留着只会把过时的 ABI 8 与 pdb 描述当成待办。code + 规格同步都落在了提交 `323481b` 之前的历史里，需要追溯时从 git 取。

## Open Questions

- `combat-routine-configuration` 与 `combat-routine-priority-requests` 两份规格上一轮审计未覆盖，需实施时先核对再决定是否需要 delta。这不改变方案或任务切分——核对是每份规格的固定第一步。
