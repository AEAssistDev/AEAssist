> 落地顺序即依赖顺序。每步结束都应能单独编译通过。Core 的改动只有三处：`App.cs`、新增的 `IFrameworkUpdateSuppression.cs`，以及两个 `internal static` 接缝（见 design 决定 4）。

## 1. Core：每帧链的失败隔离

- [x] 1.1 `App.cs` 新增 `internal static void RunUpdates(IFrameworkUpdate[] updates, Action<IFrameworkUpdate, Exception> onFailure)`：逐项 try/catch，失败交给 `onFailure`。注释写明"与 `FrameworkDispatcher.OnFrameworkUpdate` 同一口径（`FrameworkDispatcher.cs:70-78`）"，以及"抽出来是为了让两条规格义务可断言，`App` 是静态门面，测试里初始化它会污染全局状态"。
- [x] 1.2 `App.OnFrameworkUpdate` 改成调 `RunUpdates`，`onFailure` 传一个静态 lambda 走 `CoreLogger.Error($"Framework update {update.GetType().Name} threw: {exception}")`。**文本必须全英文**：AEAS0001 禁 Core 的字符串字面量含中文（`NoChineseInStringLiteralsAnalyzer.cs`），与 `FrameworkDispatcher.cs:76` 的措辞保持一致。
- [x] 1.3 确认热路径零分配：`onFailure` 用 `static` lambda（不捕获），`RunUpdates` 在无异常时不做任何分配。

## 2. Core：环境声明排除的口子

- [x] 2.1 新增 `Framework/Lifecycle/IFrameworkUpdateSuppression.cs`：`Type ServiceType { get; }` + `string Why { get; }`。注释写清三件事：它只服务"该服务读的东西在本环境里不存在"这一类；匹配按**被收集实例的实际类型**（`ServiceRegistrationGenerator.cs:84-87` 的 self-registration 决定了这一点）；装饰/代理注册会让这条判据失效，届时改判据（design 决定 2 的边界）。
- [x] 2.2 `App.cs` 新增 `internal static IFrameworkUpdate[] CollectUpdates(IEnumerable<IFrameworkUpdate> updates, IEnumerable<IFrameworkUpdateSuppression> suppressions)`：按类型剔除 + `OrderBy(GetUpdatePriority)`。注释写明为什么不在注册那一步摘描述符（`UpdatePipelineTests.cs:22-24` 那条约束：带工厂的描述符不记录实现类型，试解析会触发构造函数副作用）。
- [x] 2.3 `App.Initialize` 改成调 `CollectUpdates(services.GetServices<IFrameworkUpdate>(), services.GetServices<IFrameworkUpdateSuppression>())`；`ToArray` 移进 `CollectUpdates`。

## 3. 模拟器：声明排除 `MemApiAction` 的每帧槽

- [x] 3.1 `DalamudMock/SimulatorEnvironment.cs`：新增 `FrameworkUpdateSuppression` 记录（实现 `IFrameworkUpdateSuppression`），并加第三张表 `Ports`（窄口子的模拟侧绑定，`ITargetFacts → MockTargetFacts`）——见第 6 组，两张表一起加。
- [x] 3.2 `AdapterLedgerEntry` 加可空字段 `IFrameworkUpdateSuppression? Suppress = null`（落地时用的是整个声明记录而不是裸 `Type`：理由要跟着走，分开写会分裂），注释写明"这个适配器的每帧槽在本环境里不跑，值是被排除服务的**具体类型**"。
- [x] 3.3 `Ledger` 的 `IMemApiAction` 行填上 `Suppress: new FrameworkUpdateSuppression(typeof(MemApiAction), …)`（`InternalsVisibleTo("AEAssist4.Simulator")` 已覆盖 internal 可见性，`AssemblyInfo.cs:7`）。把该行的 `Caveat` 从"本变更只记档不修"改成"每帧槽已由排除声明挡在链外"，并指向本 change。
- [x] 3.4 `Apply` 注册三张表：`Face`（有 `Provider` 的）+ `Ledger`（有 `Substitute` 的）+ `Ports`；`Ledger` 里带 `Suppress` 的行各注册一条 `IFrameworkUpdateSuppression`。**注意 `Register` 会先摘掉同 ServiceType 的全部描述符**，所以多条抑制声明不能在一个循环里逐条调 `Register`（后一条会把前一条摘掉）——先摘一次、再逐条 `AddSingleton`（落在 `ApplySuppressions` 里）。

## 4. 测试

- [x] 4.1 `UpdatePipelineTests.AFailingFrameworkUpdateDoesNotSkipTheRest`：三个假的 `IFrameworkUpdate`（正常 → 抛 → 正常），断言三个都被调用、顺序不变、`onFailure` 收到的是"抛的那个 + 异常"。
- [x] 4.2 `UpdatePipelineTests.SuppressedUpdatesAreExcludedAndNothingElseIs`：`CollectUpdates` 传三真 + 一条排除声明，断言被排除的不在结果里、其余都在且优先级顺序不变；再传空排除表断言全部保留。**三个假服务必须各自是不同的类型**——排除按类型匹配，共用一个类会把三个一起排除掉（第一版就是这么红的）。
- [x] 4.3 `SimulatorEnvironmentTests.SuppressionsTargetRegisteredFrameworkUpdates`：拿模拟器容器里 `GetServices<IFrameworkUpdate>()` 的实际类型，断言每条排除声明都命中其中之一（挡"写错类型名，没效果也不报错"）。**落点从 `UpdatePipelineTests` 挪到了这里**——它需要容器，而这个 fixture 就在本类。
- [x] 4.4 `SimulatorEnvironmentTests`：把 `RegisteredServiceTypes()` 的前缀过滤改成**收集容器里的全部描述符**（该方法建的是空集合 + `Apply`，集合里每一条都出自三张表，前缀过滤是多余的），期望集合改成 `SimulatorEnvironment.DeclaredServices`。这条改完抓到了 `ITargetFacts` 未注册（第 6 组修的就是它）。
- [x] 4.5 新增断言：模拟环境的每帧链里含 ACR 帧协调、模块管理、覆盖层，且不含被排除的适配器每帧槽（`SimulatorFrameChainKeepsTheProductionServicesAndDropsTheSuppressedOne`）。
- [x] 4.6（不在计划里）新增反向钉子 `TheSuppressedFrameworkUpdateWouldOtherwiseThrowInThisEnvironment`：断言那个每帧槽在本环境里**确实会抛**。它是"这条排除为什么存在"的可执行形式——该槽哪天变得不抛了，这条会红，那时回头看排除还要不要留。仓库里已有同类反向钉子（`UpdatePipelineTests` 钉着"生成器确实把它注册成了 `IFrameworkUpdate`"）。

## 5. 文档

- [x] 5.1 `Framework/Services/AGENTS.md`：更新管线一节补两条——失败隔离（与 `FrameworkDispatcher` 同口径）、环境可排除具体每帧服务（口子在哪、默认不排除、判据是什么）；优先级表里 `MemApiActionTracking` 那行注明"模拟环境下该槽被排除"。
- [x] 5.2 `Framework/Lifecycle/AGENTS.md`：登记 `IFrameworkUpdateSuppression`，写清它只服务"换一个环境"；补"两个派发口径"一节与约定 5（别靠抛异常传达"这个环境我不该跑"）。
- [x] 5.3 `test/AEAssist4.Simulator/DalamudMock/AGENTS.md`：**"容易踩的坑"第一条改写**成"已修"版，并补一条"日志里出现每帧重复的 `Framework update ... threw` / `OnUpdateFrame error` 就是有新的每帧服务在撞墙"。
- [x] 5.4 `test/AEAssist4.Simulator/AGENTS.md`：`--bard-smoke` 的覆盖面那句改成"扩了一档但要看日志"，并保留"别想大了"的边界（每次切场景只推一格时间）。
- [x] 5.5 `docs/architecture.md`：离线接入路径补"每帧链跑的是生产的派发"；订正 `:61` 那句过期的"这个工程不引用 Dalamud"（`AEAssist4.Simulation.csproj:23-37` 引了 Dalamud 与 Lumina，`test/AEAssist4.Simulation/AGENTS.md` 约定 2 早已改成"引用但只为实现接口"）。
- [x] 5.6 `SimulatorEnvironment.cs`、`SimulatorEnvironmentTests.cs`、两份 `Simulator/AGENTS.md`、`CombatRoutine.Tests/AGENTS.md`、`Framework/Di/AGENTS.md` 里"两张表""四条核对"之类的计数与陈旧说法跟着改。

## 6. 顺带修：`MockTargetFacts` 未接线（前一条 change 的欠账）

- [x] 6.1 加 `Ports` 表并让 `Apply` 注册 `ITargetFacts → MockTargetFacts`。
- [x] 6.2 在仍未归档的 `openspec/changes/simulate-dalamud-game-objects/tasks.md` 的"与计划有出入的地方"末尾补一条：3.2/6.1 的 `[x]` 当时不成立（`MockTargetFacts` 没进注册路径，`ITargetFacts` 实际解析到生产实现 `MemApiTargetFacts`），由 `harden-frame-update-pipeline` 修正；并写明核对为什么没抓到（前缀过滤把 `ITargetFacts` 挡在视野外）。
- [x] 6.3 把 `simulate-dalamud-game-objects` 里"替换清单与环境面清单一致"那条的核对口径记一笔：过滤条件不该是 `IMemApi` 前缀。

## 7. 验证

- [x] 7.1 `dotnet build AEAssist4.sln -c Release` 0 错 0 警。
- [x] 7.2 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64`：**478 通过 / 0 失败，连跑 8 次全绿**（`harden-frame-update-pipeline` 落地时是 473，加上本变更第 5 组补的三条世界测试与 `fix-rotation-snapshot-torn-read` 的一条并发读测试到 478）。（注意 `-p:Platform=x64`：`dotnet build <sln>` 走 `bin/x64/Release`，而 `dotnet test --no-build` 默认读 `bin/Release`，两者不是同一份产物——用错会读到上一次的旧 DLL。）
- [x] 7.3 `dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke` exit 0；**日志 `Output/Release/Simulator/Log/`：`Framework update ... threw` 0 条、`OnUpdateFrame error` 0 条、`ERR` 0 条**——这是"链真的跑起来了"的直接证据。
- [x] 7.4 链跑起来之后没有第二处撞墙：冒烟日志零错误；`IMemApiParty` 的每帧槽只置脏标（`MemApiParty.cs:53`），未被真实调用到 `Build()`。
- [x] 7.5 `openspec validate harden-frame-update-pipeline --strict` 通过。

## 与计划有出入的地方

1. **排除声明的落点是整个记录而不是裸 `Type`**（3.2）。计划里写 `Type? SuppressFrameworkUpdate`，落地时改成 `IFrameworkUpdateSuppression? Suppress`——理由（`Why`）要与被排除的类型待在一起，分开写就会出现"类型在这行、理由在别处"的分裂，而理由正是这个口子唯一的约束。
2. **4.3 挪了落点**（见该条）：它需要容器，落在 `SimulatorEnvironmentTests` 比 `UpdatePipelineTests` 自然。
3. **多加了 4.6 这条反向钉子**（不在计划里）。原计划只断言"排除命中了真实注册的服务"；那条只能证明声明写对了，不能证明这条排除**有必要**。反向钉子补上后半句。
4. **顺手订正了归属表里一个复现不出来的数字**：`IMemApiAction` 那行原写"27 个 FFXIVClientStructs 入口"，实测 `MemApiAction.cs` 里 `ActionManager.*` 调用是 **24 处**（`ActionManager.Instance()` 19 处）。改成可复核的写法。这个数字在前一条 change 的 proposal/design 里也有三处同样的错，**本次没动那三处**（那是它自己的产物），记在这里备查。
5. **顺手修了上一轮审查里记下、但当时没动的几条**（都在本变更的核实范围内发现，改法逐条记在这里）：
   - **世界读条与对象层读条是两个答案**：`WorldObjectReader` 的玩家支把 `IsCasting`/`CastActionId`/`CastRemainingMs` 写死成 `false`/`0`/`null`，而 `SimulatedCombatWorld.ReadPlayer()` 从 `_castingActionId` 算——同一个事实两个答案，且 `WorldBattleChara` 的注释还写着"这里报世界那份"。改成两边都读世界那份（新增 `CastingActionId`/`CastRemainingMs` 两个只读属性，`ReadPlayer` 也改用它，保证只有一处推导）。顺带把玩家支的 `IsTargetable` 从恒 `true` 改成 `!IsDead`，与"血量归零即不可选中"对齐。
   - **`Reset()` 不清 `_pendingAction`**：`CopyEvents` 是它唯一的生产点、`OnPublished` 是唯一的清除点，中间隔一次 `Reset` 时没人清，上一场未投递的 `RequestAccepted` 会落到下一场的第一帧。现在 `Reset` 一并清掉。
   - **`DefaultEncounter` 的 `SyncedLevel = 100`** 与它自己的 `IsLevelSynced = false` 自相矛盾（契约写着"未同步时为 null"）→ 改成 `null`。
   - **`MockClientState.MapId` 拿区域 id 顶替**（两个不同的 id）→ 如实报 0，注释写明"世界没有这条事实，不编一个"。
   - **`TryReadLiveEntity` 缺玩家那一支**：`ActionTargetResolver` 把 `ActionTarget.Self` 解析成 `frame.Player.ObjectId`，而世界的玩家记录是独立的一份——场景没把玩家放进实体表时，"给自己上 buff"会被判成"目标不可选中"。`WorldObjectReader.TryRead` 早就有玩家支，同一个问题两条路两个答案。补上。
   - **世界 `IsReady` 不含动画锁与读条**：真实适配器是 `GetActionStatus(...) == 0` 这个 catch-all，世界少了这两档就会在"自己刚放完一发"时说"还能放"。补上。这条同时让下面那条"动画锁可达"有了意义。
   - **动画锁与咏唱是死路径**：`SimulatedActionSpec.Gcd`/`Ogcd` 两个工厂不暴露 `CastMs`/`AnimationLockMs`（都传 0），`BardDefaults` 没设过，全仓测试也没有一处设过——`simulate-action-consequences` 的 proposal §B/§C 与 `combat-simulation-dynamics` 正文把"动画锁置位/递减""咏唱推进"列为交付行为，而它们跑不到。给两个工厂加了这两个可选参数，并补三条测试（咏唱推进且帧/动作/对象层三处同源、动画锁挡住就绪与提交并按时间放开、帧外标量经**真实** `MemApiAura` 端到端跟随世界）。
   - **`IsUnlocked`/`IsLevelEnough` 与"声明过"同义这件事写进了 `test/AEAssist4.Simulation/AGENTS.md`**（新增约定 7.1）：作者写的"等 CD / 等充能 / 等资源"在模拟器里可达，`IsLevelEnough` 那类恒真——新加就绪读数时先问"世界里有什么数据可依据"。
   - **`proc` 的时点维度**：`combat-simulation-dynamics` 的 Req5 原稿写的是"可复现**序列**"，读起来像有"某个时点触发"，而实现只有无条件替换边、声明只在 setup 阶段做。按实现收窄了 spec 正文与 scenario，并把"真要做时点驱动那是一次独立改动"记进 `simulate-action-consequences/design.md`。
7. **顺手修了两条既存的测试竞态**，它们与本次改动无关但会挡住"全绿"这个验收：
   - `MockPluginInterface.SeedTimeline` 直接 `WriteAllText` 到固定的 `%TEMP%\AEAssist4Sim\Timelines\default\sim-smoke.json`。xUnit 并行跑测试类时多个 `MockDalamudHost` 同时构造就撞"文件正被另一个进程占用"（实测踩到）。改成"写唯一名字的暂存文件 + 覆盖移动"，撞上就当作另一个宿主刚写好同一份内容。
   - `FrameworkThreadingTests.TimerManagerContinuationRunsOnThePumpingFrameworkThread` 靠 `Thread.Sleep(50)` 猜"等待方已经挂上续体了"。机器一忙就输：注册晚于 `clock.Advance(150)` 时 deadline 变成 150+150，而时钟此后再也不动，泵到 5 秒超时也等不到（本次会话里它 5 次里红过 3 次）。把推进移进泵循环——"注册之后的下一次推进必到 deadline"与注册早晚无关，等待方等到的仍然是 150ms 虚拟时间。
