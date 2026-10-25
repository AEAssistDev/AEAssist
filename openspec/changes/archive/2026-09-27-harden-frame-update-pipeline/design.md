## Context

`App` 是全仓唯一的 `IFramework.Update` 入口（`App.cs:56`），每帧按 `Priority` 顺序逐个调 `OnFrameworkUpdate`。这个循环今天没有失败隔离（`App.cs:78-83`）。同在 `Framework/Services/` 下的 `FrameworkDispatcher` 排空自己的投递队列时**有**隔离（`:70-78`），注释里写的理由正是"以前它会冒泡出 `App.OnFrameworkUpdate`，导致同帧所有后续 `IFrameworkUpdate` 被跳过"——同一个后果在上一层原样成立，只是没人回头补。

模拟器把这个缺口变成了每帧的确定行为：`MemApiAction`（真实 `IFrameworkUpdate`，优先级 3）的 `OnFrameworkUpdate` 调 `ActionManager.Instance()`，脱离游戏进程必抛。于是优先级 4-7 整帧被跳过，`--bard-smoke` 只验证了渲染与初始化。前一条 change 已把这个坑记进账目（`SimulatorEnvironment.Ledger` 的 `IMemApiAction` 行 `Caveat`）与文档（`DalamudMock/AGENTS.md` 的"容易踩的坑"第一条），并写明落点是"把一个具体类型从 Core 的每帧服务注册里摘掉，那是一次单独的改动"。本变更就是那次改动。

## Goals / Non-Goals

**Goals:**

- 单个每帧服务失败不再跳过本帧其余服务——线上与离线同一条口径。
- 环境能声明"某个具体每帧服务在本环境里不跑"，带理由，可机械核对。
- 模拟器里优先级 4-7 恢复执行，`--bard-smoke` 第一次真的经过热键分发与 `CombatRoutineFrameCoordinator`。
- 顺带把前一条 change 留下的一处未接线（`MockTargetFacts`）与机械核对的口子补上——见决定 6。

**Non-Goals:**

- 不翻"三面墙"（游戏内存 / Lumina 表 / 不可构造的固有类型）。被排除的只是**已经在撞墙的那个每帧槽**，不是把墙拆了。
- 不动生成器、`ServiceRegistrar`、`FrameworkDispatcher`。
- 不改变线上每个每帧服务**照常执行**这件事；唯一的行为差异是"一个服务抛异常时，本帧其余服务不再跟着陪葬"。
- 不做"某环境跳过某优先级的服务"这类粗粒度开关——排除是按具体类型逐项声明的。

## Decisions

### 1. 口子开在"收集"那一步，不在"注册"那一步

**选择**：环境声明排除，`App` 收集每帧服务时按类型过滤。

**为什么不从 `IServiceCollection` 里摘描述符**：`UpdatePipelineTests.cs:22-24` 已经记了这条约束——生成器为了让"接口"与"具体类型"解析到**同一个实例**，一律发"工厂解析已注册单例"的形式（`ServiceRegistrationGenerator.cs:121-122`），而**带工厂的描述符不记录实现类型**（`ImplementationType` 恒为 null）。要认出"哪一条 `IFrameworkUpdate` 描述符是 `MemApiAction`"，只能把实例解析出来看它是什么类型；而在一个临时容器里试解析会触发构造函数副作用（`ModuleManager` 订阅 `IChatGui.ChatMessage`、`FrameworkDispatcher` 记框架线程 id），凭空多出一次订阅和一份用不上的状态。

**为什么在收集那一步没有这个问题**：`GetServices<IFrameworkUpdate>()` 本来就要构造全部实例（`App.cs:51`）。过滤发生在构造之后、排序之前，不引入第二次构造。代价是"被排除的服务仍会被构造一次"——可接受：它的构造函数只存注入的服务，不读内存（真正会炸的是 `OnFrameworkUpdate`）。

### 2. 按**实例的实际类型**匹配

**选择**：`update.GetType()` 与声明里的 `Type` 相等即剔除。

**理由**：这些类一律 self-registration（生成器对每个 `[Service]` 类发 `AddSingleton<Impl>()`，`IFrameworkUpdate` 描述符再指向它，见 `ServiceRegistrationGenerator.cs:84-87`），所以实例的实际类型就是那个具体类型。这条判据不依赖"描述符记录了什么"，也就不碰决定 1 里那条约束。

**边界**：如果将来某个每帧服务是被装饰/代理注册的，`GetType()` 就不再等于声明里的类型。届时判据要改成 `IsAssignableFrom` 或在声明里改用接口——这条记在这里，免得下一个人重新推。今天 `IFrameworkUpdate` 的七个实现（`FrameworkDispatcher`、`TimerManager`、`MemApiParty`、`MemApiAction`、`CombatRoutineFrameCoordinator`、`ModuleManager`、`OverlayService`）都是直注册。

### 3. 失败隔离开在 `App`，不让每个服务自己 try/catch

**选择**：`App` 在派发处兜底。

**理由**：让每个 `OnFrameworkUpdate` 自己包 try/catch 等于要求每个实现者记得这件事，而漏掉的人不会报错——正是这条缺陷当初长出来的方式。兜底放一处，判据就是"这个循环有没有隔离"。

**口径与 `FrameworkDispatcher` 对齐**：同一种写法（`try` / `catch (Exception)` / `CoreLogger.Error`），理由也同一句。

**记录的措辞用英文**：AEAS0001 禁止 Core 的字符串字面量含中文（`NoChineseInStringLiteralsAnalyzer.cs`），所以日志文本走英文，与 `FrameworkDispatcher.cs:76` 一致。

### 4. 派发与记录分成两步，让两条义务都可断言

**选择**：`App` 里抽两个 `internal static` 方法——

```
CollectUpdates(IEnumerable<IFrameworkUpdate>, IEnumerable<IFrameworkUpdateSuppression>) → IFrameworkUpdate[]
RunUpdates(IFrameworkUpdate[], Action<IFrameworkUpdate, Exception> onFailure)
```

`Initialize` 与 `OnFrameworkUpdate` 各自调它们。

**理由**：规格里两条义务（"后面的照跑"与"失败带得出是哪个服务"）都要有断言兜底，而 `App` 是静态门面——为测试把它 `Initialize` 起来会污染全局状态（订阅 `IFramework.Update`、装 `CoreLogger`），xUnit 又是并行跑测试类的。抽出来的两个方法没有全局状态，可以直接断言。

**为什么 `RunUpdates` 收一个 `onFailure` 回调而不是自己写日志**：它的职责是"跑一遍并把失败隔离出来"，"怎么记录"是调用方的事。这样测试不必造一个捕获 `IPluginLog` 的假实现；生产路径传一个静态 lambda 走 `CoreLogger.Error`，热路径上不分配。

### 5. 排除是声明式的，且不许变成通用后门

**选择**：排除写在 `SimulatorEnvironment.Ledger` 的那一行里（新增一个可空字段 `SuppressFrameworkUpdate`），由 `Apply` 注册成 `IFrameworkUpdateSuppression`。默认（线上）没有任何声明。

**理由**：把"这个适配器的每帧槽要不要关"放在决定"这个适配器怎么归"的同一行里——否则就会出现"账目里说了、表里没说"的分裂，而这类分裂正是上一轮机械核对漏掉 `ITargetFacts` 的原因。字段是**可空的具体类型**，不是布尔开关：写得出类型才关得掉，写错类型会被核对当场报出来（决定 6 的核对）。

**线上不注册任何 `IFrameworkUpdateSuppression`**，所以线上行为只有决定 3 那一处变化。这条要有断言（`CollectUpdates` 传空排除表 → 全部保留、优先级顺序不变）。

### 6. 顺带修 `MockTargetFacts` 未接线，并把机械核对的口子补上

**问题**：`MockTargetFacts` 从未注册进容器。`Apply` 只遍历 `Face`（有 `Provider` 的项）与 `Ledger`（有 `Substitute` 的项），两处都不含 `ITargetFacts`，而 Core 注册的是生产实现 `MemApiTargetFacts`（`[Service(typeof(ITargetFacts))]`）。实测确认：模拟器容器里 `ITargetFacts` 解析成 `AEAssist4.Framework.MemApi.MemApiTargetFacts`。后果是 `MemApiTarget` 那三处窄口子读的是生产实现——`IsOmnidirectional` 撞 `MockDataManager.GetExcelSheet` 抛 `NotImplementedException`、`CanUseActionOn` 拿 `Address == 0` 去调 `ActionManager.CanUseActionOnTarget`——而不是 `MockTargetFacts` 那句能指点下一步的 `NotSupportedException`。前一条 change 的 Req5.1「读不到的读数报读不到」在模拟器里不成立。

**核对为什么没抓到**：`SimulatorEnvironmentTests.RegisteredServiceTypes()` 按 `IMemApi` 前缀过滤，`ITargetFacts` 一条都不占。

**选择**：新增第三张表 `Ports`（窄口子的模拟侧绑定），并把核对改成**比对容器里的全部注册项**——那个辅助方法建的是一个空集合 + `Apply`，所以集合里的每一条都出自这三张表，前缀过滤本来就是多余的。

**为什么塞进这份 change 而不是另开一份**：两件事共用同一条判据（"表里声明的与实际注册的一致"），而这条判据本身要在这份 change 里改一次（新增的抑制声明也得进核对）。分两次改同一段代码，等于让第二次改动去追第一次留下的过滤条件。另外从时机上说：本变更让每帧链**第一次真的跑起来**，`MemApiTarget` 的真实实现从此进入 ACR 的规则求值路径——未接线的窄口子在链跑起来的同一天就不再是纯潜伏了。

**为什么加独立表而不是塞进 `Ledger`**：`Ledger` 的口径是"14 个 `IMemApiXxx` 适配器的归属"，有一条断言钉着它的行数等于 14（`SimulatorEnvironmentTests.EveryMemApiAdapterHasALedgerEntry`）。`ITargetFacts` 不是适配器，它是为适配器开的口子——塞进去会把"归属表"和"口子绑定"两件事混成一件。

## Risks / Trade-offs

- **链跑起来之后可能有第二处撞墙。** 这是本变更最可能翻车的地方。已核对过：`IMemApiParty` 的每帧槽（优先级 2）现在只把一个脏标置位（`MemApiParty.cs:53`），安全；`IMemApiCombat`/`IMemApiChat`/`IMemApiCountdown` 在链上**没有消费者**（`IMemApiCombat` 只有两个扩展方法 `IBattleCharaExtensions.cs:13`、`ICharacterExtensions.cs:10` 用到，而这两个扩展方法全仓零调用者），所以它们虽然仍是"活着的真实实现"，今天不会被链碰到。**缓解**：落地后跑 `--bard-smoke` 并翻日志，确认没有新的每帧异常；有的话按同一条判据再决定"排除"还是"补替身"。
- **隔离可能掩盖真问题。** 一个每帧服务从此可以一直抛而不影响别人——"整帧被跳过"这个响亮的失败信号变成了每帧一条日志。**缓解**：日志按 Error 级写，措辞点名服务类型；`--bard-smoke` 的验证里要包含"日志里没有每帧重复的 Error"。
- **被排除的服务仍会被构造。** 见决定 1。今天这些构造函数都不读内存，所以无害；将来若有每帧服务的构造函数去读内存，这个口子挡不住——那属于"撞墙"的另一种形态，得回到归属表按同一判据处理。
- **`CollectUpdates`/`RunUpdates` 是为可测性抽的接缝。** 收益是两条规格义务都有断言；代价是 `App` 多两个 `internal` 成员。两处都有注释写明为什么抽出来，免得被当成可以随意改的内部细节。
- **`Ports` 是第三张表。** 表多了会让 `Apply` 更长。缓解：三张表各有单一职责（环境面 / 适配器归属 / 口子绑定），且核对是"容器里每一条注册都必须出自某张表"，加表本身不会削弱这条判据。
