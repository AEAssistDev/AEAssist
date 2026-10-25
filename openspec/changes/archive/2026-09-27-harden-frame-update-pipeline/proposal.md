# 让每帧链不再被一个服务掐断，并让环境能排除跑不动的每帧服务

## Why

**同一件事修了一半。** `FrameworkDispatcher.OnFrameworkUpdate` 排空投递队列时**逐项** try/catch，注释（`Framework/Services/FrameworkDispatcher.cs:68-69`）写得很清楚："单个回调抛异常不能带走本帧其余工作：以前它会冒泡出 `App.OnFrameworkUpdate`，导致同帧所有后续 `IFrameworkUpdate` 被跳过"。而上一层——`App.OnFrameworkUpdate` 自己——到今天仍然是裸循环（`App.cs:78-83`）：

```csharp
foreach (var update in _updates)
    update.OnFrameworkUpdate();     // 没有 try/catch
```

于是**同一个后果在上一层原样成立**：任何一个每帧服务抛一次，优先级在它之后的每帧服务整帧被跳过。修过的那一半保住了投递队列，没修的那一半还在漏。

**在模拟器里这不是理论风险，是每帧确定发生的事。** `MemApiAction` 是真实的 `IFrameworkUpdate`（优先级 3 `MemApiActionTracking`，`Framework/MemApi/MemApiAction.cs:16`、`:33`），`OnFrameworkUpdate` 里调 `ActionManager.Instance()`——脱离游戏进程这一句自己就抛，代码里 `if (am == null) return` 的兜底根本走不到。后果链条已经写在 `test/AEAssist4.Simulator/DalamudMock/AGENTS.md` 的"容易踩的坑"第一条里：优先级 4（热键）、5（`CombatRoutineFrameCoordinator`，ACR 帧协调）、6（`ModuleManager`）、7（`OverlayService`）**同帧全部被跳过**，异常一路冒到 `SimulatorWindow.OnUpdateFrame` 的 catch，日志表现是每帧一条 `OnUpdateFrame error`。

**这就是三项已落地改造在应用内没有被驱动的原因。** 世界会走时间、动作有后果、对象层有了内容——但这些结论今天**全靠 xUnit 在撑**。`--bard-smoke` 只验证了"渲染、初始化与十个场景的 setup 没崩"：每帧链在优先级 3 就断了，scheduler / timeline / 热键这一段从来没真的跑过。"模拟器里跑的是生产代码"这句话，在每帧链这一层是假的。

**前一条 change 已经把这个坑记档了，并明确说了修法。** `SimulatorEnvironment.Ledger` 里 `IMemApiAction` 那行的 `Caveat` 写着："接口被世界接走了，但真实 `MemApiAction` 的**具体类型**仍是 Core 注册的每帧服务……它的 `OnFrameworkUpdate` 每帧抛异常并掐断整条每帧管线。这是既存缺陷，本变更只记档不修。"同一句在 `DalamudMock/AGENTS.md` 里给出的落点是："修它要先解决'把一个具体类型从 Core 的每帧服务注册里摘掉'，那是一次单独的改动，**别在这里局部打补丁**。"**这份 change 就是那次单独的改动。**

**为什么"从 `IServiceCollection` 里摘掉那个描述符"这条路走不通。** `UpdatePipelineTests.cs:22-24` 记了一条硬约束：为了不构造出第二个实例，生成器一律走"工厂解析已注册单例"的形式（`ServiceRegistrationGenerator.cs:121-122`），而**带工厂的描述符不记录实现类型**（`ImplementationType` 恒为 null）。所以要认出"哪一条 `IFrameworkUpdate` 描述符是 `MemApiAction`"，只能先把实例解析出来看它是什么类型——而解析实例有副作用：`ModuleManager` 的构造函数订阅 `IChatGui.ChatMessage`，`FrameworkDispatcher` 记框架线程 id。在一个临时容器里试解析，等于凭空多出一次订阅和一份用不上的状态。

**所以口子开在收集那一步，而不是在注册那一步。** 环境声明"这个具体类型的每帧服务在本环境里不跑"，`App` 收集时按**实例的实际类型**过滤——实例本来就要解析（`GetServices<IFrameworkUpdate>()` 就会构造它们），过滤不引入第二次构造，也就不碰上面那条约束。

## What Changes

**A. 每帧链的失败隔离（Core）**

`App` 的唯一 `IFramework.Update` 入口 SHALL 逐项调用每帧服务，并把每一项的异常隔离在它自己身上：一个服务抛异常时，本帧其余每帧服务照常执行，异常被记录（带服务类型名）而不是冒泡出循环。与 `FrameworkDispatcher` 排空队列时同一口径（`FrameworkDispatcher.cs:70-78`）、同一种写法。**修的是"同一件事在上一层还缺一半"，不是给模拟器开特例**。

**B. 环境可以排除某个具体每帧服务（Core 的口子 + 模拟器的声明）**

新增一个声明式口子：环境注册"某个具体类型的每帧服务在本环境里不跑"，带理由。`App` 收集每帧服务时按**实例的实际类型**匹配并剔除。默认（线上）没有任何声明，全部照跑——它 SHALL NOT 变成一个可以关掉任意服务的通用后门。

模拟器据此声明排除 `MemApiAction`：它的接口已被世界接走（`IMemApiAction` → `SimulatedCombatWorld`），那个每帧槽在模拟环境里既没有作用、又每帧失败。

**C. 模拟器开始真的跑起生产每帧链**

排除生效之后，优先级 4-7 恢复执行。这会让 `--bard-smoke` 第一次真的经过热键分发与 `CombatRoutineFrameCoordinator`——那正是它被建立起来要验的东西。同时要确认：链跑起来之后**没有第二处撞墙**（`IMemApiParty`/`IMemApiCombat`/`IMemApiChat`/`IMemApiCountdown` 四个"撞墙但今天没有替身"的适配器，`MemApiParty` 的每帧槽现在只置一个脏标，是安全的；其余三个在链上没有消费者，见 design 的核对）。

**D. 归属表里那条 Caveat 改成"已修"**

`SimulatorEnvironment.Ledger` 的 `IMemApiAction` 行、`DalamudMock/AGENTS.md` 与 `test/AEAssist4.Simulator/AGENTS.md` 的"容易踩的坑"第一条、"`--bard-smoke` 的覆盖面止于初始化与渲染"那句，都要跟着改——它们描述的是修之前的状态。

## Capabilities

### New Capabilities

- `framework-frame-update-pipeline`: 全仓唯一每帧链的派发契约——单个服务的失败边界在哪、环境怎么排除一个具体每帧服务、以及这类声明必须与实际注册一致。

### Modified Capabilities

无。本变更不改既有 capability 的任何要求；新增的口子只服务"换一个环境"，不改变线上路径的既有语义。

## Impact

- **Core**：`App.cs`（收集时按排除表过滤、派发时逐项隔离）；新增 `Framework/Lifecycle/IFrameworkUpdateSuppression.cs`。这是本变更唯一动生产代码的地方。
- **模拟器**：`SimulatorEnvironment` 加一张"排除"表，`Apply` 一并注册（仍然只有这一个替换入口）；`SimulatorWindow` 自己的注册路径不动。
- **测试**：`UpdatePipelineTests` 新增"一个服务抛异常不带走后面的"与"排除声明属实"两组断言；`SimulatorEnvironmentTests` 新增"排除表与注册项一致"的机械核对。隔离那一组要能在不初始化 `App` 的前提下断言——`App` 是静态门面，为测试把它初始化起来会污染全局状态（`App.Initialize` 订阅 `IFramework.Update`、装 `CoreLogger`）。
- **文档**：`Framework/Services/AGENTS.md`（更新管线一节）、`Framework/Lifecycle/AGENTS.md`（新口子）、`test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md`（"容易踩的坑"第一条与 `--bard-smoke` 的覆盖面）、`docs/architecture.md`（离线那条接入路径）。
- **不受影响**：线上路径除"一个服务抛异常不再吞掉本帧其余服务"之外一行不改；`ServiceRegistrar`、生成器、`FrameworkDispatcher` 都不动；真实适配器、帧契约也不动。
- **顺带修掉的前一条 change 的欠账**：`MockTargetFacts` 没有被注册进容器（模拟器里 `ITargetFacts` 解析成的是生产实现 `MemApiTargetFacts`），以及机械核对按 `IMemApi` 前缀过滤、看不见这次新加的接口。两条一起修，理由见 design。

## Roadmap

本变更把 `simulate-dalamud-game-objects` 末尾留的那个"单独改动"落地。落地之后，那三项改造才第一次在**应用内**被驱动；它们的 xUnit 结论不变，但 `--bard-smoke` 的覆盖面从"初始化 + 渲染 + 场景 setup"扩到"生产调度链真的跑起来了"。
