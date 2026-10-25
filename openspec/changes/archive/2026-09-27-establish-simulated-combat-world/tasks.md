> 落地顺序即依赖顺序。每步结束都应能单独编译通过。
>
> 三条硬口径，每一步都别破：**线上路径一行不改**；模拟世界不读墙钟；发布路径稳态零分配。
>
> 一句话验收：现有 429 个测试保持全绿，`--bard-smoke` 退出码 0，并且新增的"推进世界 → 时间真的走"断言通过。

## 1. 工程骨架

- [x] 1.1 新建 `test/AEAssist4.Simulation/AEAssist4.Simulation.csproj`：`TargetFramework=net10.0-windows`、`Platforms=x64`、`ImplicitUsings`、`Nullable`，**不设 `OutputPath`**（纯库工程与 Contracts/Analyzers/Tests/Benchmarks 同类，根 `AGENTS.md:45`）。引用 `src/AEAssist4` 与 `src/AEAssist4.CombatRoutine.Contracts`。**先不引用 Dalamud**——世界在这一步只需要 Core 的 `IClock`/`IMemApiXxx` 与 Contracts 的帧纯值；给 Dalumud 的引用等 `simulate-dalamud-game-objects` 需要时再加。
- [x] 1.2 加进 `AEAssist4.sln`（`dotnet sln add`），确认 `dotnet build AEAssist4.sln` 仍然 0 错误。
- [x] 1.3 `AEAssist4.Simulator.csproj` 与 `AEAssist4.CombatRoutine.Tests.csproj` 各加一条对 Simulation 的 `ProjectReference`。
- [x] 1.4 新工程 `AGENTS.md`（首版）：点名顶层类型（`SimulatedCombatWorld`、`VirtualClock`、场景 setup 类型），写清"本工程不许读墙钟""本工程不引用 Dalamud"两条本地约定，以及"它是模拟器与测试共用的世界"这个定位。`module-documentation` 要求每条事实性主张带 `文件:行号`，首版先带已有的。

**验收**：`dotnet build AEAssist4.sln` 0 错误；新工程出现在 `AEAssist4.sln` 里。

## 2. 虚拟时钟

- [x] 2.1 `VirtualClock.cs`：`internal sealed class VirtualClock : IClock`，字段只有一个 `long _elapsedMs`，`ElapsedMs => _elapsedMs`，`Advance(long deltaMs)` 拒绝负值并返回推进后的值。
- [x] 2.2 推进的入口只有一个：`SimulatedCombatWorld.Advance(long deltaMs)`，它先推虚拟时钟、再按 delta 更新世界（这一条在第 4 组之后才真有内容，本步先只推时钟）。`Advance` **不是**每帧自动调的——渲染帧数与模拟时间无关。
- [x] 2.3 明确写进注释：本类是全仓唯一**不需要** AEAS0008 白名单的时钟实现，因为它一行取时间的 API 都没有（它被推进，而不是去问时间）。

**验收**：`Advance(5000)` 之后 `ElapsedMs` 增加 5000；连续渲染 100 帧而不调 `Advance` 时读数不变（测试见 7.1）。

## 3. 世界的状态

- [x] 3.1 `SimulatedCombatWorld.cs` 状态骨架，全部**固定容量预分配**，不用 `List<T>`：实体表、队伍表、状态表、动作状态表各按 `CombatFramePublisher` 的默认容量（实体 256 / 队伍 8 / 状态 512 / 动作状态 256，`Targeting/CombatFramePublisher.cs:59`）；标量部分：header（territory/runtimeSessionId）、玩家快照、当前目标、量谱载荷、遭遇快照、是否读图。
- [x] 3.2 `setup` 入口：场景能一次性设置上面这些初值（`SetPlayer`/`SetEntities`/`SetParty`/`SetStatuses`/`SetGauge`/`SetEncounter`/`SetLoss` 之类），**只做赋值，不做战斗规则**——规则是下一条 change 的事。
- [x] 3.3 `IsBetweenAreas` 之类帧外标量的背后状态也放在世界上（见第 5 组）。

**验收**：世界可以被 setup 成任意一组初值并原样读回；字段顺序与 `CombatFramePublisher.ConfigureActions` 声明的槽位顺序一致（第 4 组会用到）。

## 4. 快照回填

- [x] 4.1 `SimulatedCombatWorld` 实现 `ICombatFrameSnapshotSource`（接口定义在 `Modules/CombatRoutine/Targeting/CombatFramePublisher.cs:7-40`），逐分区回填：`ReadHeader` / `ReadPlayer` / `TryReadCurrentTarget` / `TryCopyEntities` / `TryCopyParty` / `TryCopyStatuses` / `CopyEvents` / `TryReadGauge` / `TryReadEncounter` / `TryCopyActionStates` / `TryReadUserTargetObservation` / `OnPublished`。
- [x] 4.2 `MonotonicTimeMs` 返回虚拟时钟的 `ElapsedMs`（**不是**另起一个 `_nowMs`）。`SnapshotGeneration` 先恒 0（与真实适配器一致）。
- [x] 4.3 `SourceLoss` 语义原样保留：来源整体不可用时 `ReadPlayer()` 返回 `null`、各 `TryCopy*` 返回 `false` 且 `count = 0`、`TryReadGauge`/`TryReadEncounter` 返回 false、`CopyEvents` 报 `EventLossKind.Unavailable`。**不得**填乐观默认值。逐条对照 `BardScenarioController.cs:140-208` 的现有行为，不要漏一个分区。
- [x] 4.4 `CopyEvents` 沿用现有形状：序号推进才产出 `RequestAccepted`（`BardScenarioController.cs:200-220`），`OnPublished` 才清待投递事件（`:222-223`）——跳帧下帧重发。这条是本步最容易写坏的地方，写之前先读 `SimulatorBardScenarioTests.ActionEventSurvivesAFrameThatGetsSkipped`。
- [x] 4.5 发布路径稳态零分配：回填只用 `Span` 与预分配数组，不新建 `List`、不装箱、不 `string` 拼接。

**验收**：`CombatFramePublisher` 用它当来源能正常发布帧；`SourceLoss` 下 `TryPublish` 返回 false。

## 5. 帧外标量接世界；既有假数据搬家

- [x] 5.1 帧外标量的接法分两种，各自理由写进注释：
  - `IMemApiAura`（`IsInCombat`/`IsBetweenAreas`）**保持真实适配器**——它只读 `ICondition`（`MemApiAura.cs:11`），把 `MockCondition`（`DalamudMock/MockCondition.cs:12`）的两个 flag 改成读世界，真实适配器就自动跟着战斗走了。这是"世界支撑的标量 + 真实现"这个形状的第一个样板。
  - `IMemApiClient`（`IsDead`/`HasTarget`/`LocalPlayer`/`CurrentJob`）本步**仍由 `MockMemApiClient` 承担**，只把 `IsDead` 改成读世界。理由：真实 `MemApiClient` 的 `IsDead` 要读 `IObjectTable.LocalPlayer` 的 `CurrentHp`（`MemApiClient.cs:39`），而假的对象表要等 `simulate-dalamud-game-objects` 才存在。**这条分工要写进注释并在下一条 change 里收口**，别让它变成一个说不出理由的例外。
- [x] 5.2 `MockMemApiClient.cs`：`IsDead` 改读世界；默认初值仍是"诗人 90 级"（`:12`）但职业/等级/名字变成场景可设的。
- [x] 5.3 `MockMemApiDuty`：把"是否在战斗中 / 是否读图 / 副本进行状态"这类**随战斗变化**的部分改成转发世界；`DutyName`/`DutyMembersNumber` 这类静态读数留在原处。
- [x] 5.4 `MockMemApiTarget`：把两个假人改成世界实体表上查询（`EntitySnapshot`/`TargetInfo` 派生），保持"目标 1001/1002"的既有 id 与名字不变（`MockMemApiTarget.cs:10-15`），免得碰坏现有断言。
- [x] 5.5 `MockMemApiData` 与 `MockMemApiTextures` **不动**——它们是静态数据，按设计决定 6 不进世界。
- [x] 5.6 逐条更新 `DalamudMock/AGENTS.md` 与 `../AGENTS.md` 的两个文件表（`MockMemApiClient` 条目删除、其余条目说明改读世界）。

**验收**：世界 setup 成"战斗中"时，帧外 `IMemApiAura.IsInCombat()` 返回 true，与帧里的 `EncounterSnapshot.InCombat` 一致。

## 6. 场景降级为 setup；装配收口

- [x] 6.1 `BardScenarioController` 瘦身：保留 `Attach`/`Select`/`ProcessInteraction` 与面板要用的计数（`ActionRequests`/`LastActionId`/`LastOperation`），把 `ICombatFrameSnapshotSource` 的实现整个搬走（第 4 组已在新家）。它的 `Select` 改为"给世界做一次 setup"，不再自己造数据；`Advance`（`:116`）改成转发 `world.Advance`，**不保留第二个 `_nowMs`**。
- [x] 6.2 `SimulatorWindow.OnLoad` 的覆盖回调（`SimulatorWindow.cs:89-99`）改注册世界：`ICombatFrameSnapshotSource` 指向世界；新增 `IClock` → `VirtualClock`。`IMemApiAction` 本步仍指向 `BardScenarioController`（动作机制是下一条 change 的事）。
- [x] 6.3 `MockFramework`（`DalamudMock/MockFramework.cs:22-24`）的 `LastUpdate`/`UpdateDelta` 改由虚拟时钟供给，去掉 `DateTime.Now` 与硬编码 16ms。`TriggerFrame` 的排队语义**一个字不动**（`MockFramework.cs:47-58` 那条历史回归注释仍然成立）。
- [x] 6.4 `SimulatorWindow` 的 Bard 面板加一个"推进"入口（推进量可选，默认 100ms），让交互模式下时间真的能走；`--bard-smoke` 的遍历改成"切换场景 → 推进一步 → 渲染"，跑完 10 个场景后退出。

**验收**：交互模式下点推进，帧时间戳跟着走；`--bard-smoke` 退出码 0。

## 7. 测试

- [x] 7.1 新增世界单测（放 `test/AEAssist4.CombatRoutine.Tests/`，与其余用例同工程）：
  - 未推进时读数不变；`Advance(5000)` 后帧时间戳恰好 +5000；
  - 推进量与渲染帧数无关；
  - `SourceLoss` 下每个分区都报失败而不是空集合（逐分区断言，别只断言玩家）；
  - 时间真的走到能让 `GcdCycleTracker` 前进：推进 30 秒后周期号 > 10（**这是本变更最核心的一条断言**，它现在恒为 0）。
- [x] 7.2 `SimulatorBardScenarioTests.cs:148-175` 的 `CountdownCombatAoePartyAndSourceLossAreCoherent` 改成对世界断言；`:13-37` 的枚举断言保留（仍然 10 个场景）；`MonotonicTimeMs > 10_000`（`:35`）的基准按新初值重定。
- [x] 7.3 `dotnet test test/AEAssist4.CombatRoutine.Tests` 全绿（基线 429）。
- [x] 7.4 `dotnet run --project test/AEAssist4.Simulator -- --smoke` 与 `--bard-smoke` 退出码 0。

**验收**：`429 + 新增` 通过 / 0 失败；两条 smoke 都是 0。

## 8. 文档与图

- [x] 8.1 `docs/architecture.md`：`项目组成` 表加一行（`test/AEAssist4.Simulation`，纯库）；"三条接入路径"第二条补一句"世界由模拟器与测试共用"；`设计原则` 的"可测试性"一条补模拟世界的定位。
- [x] 8.2 `docs/diagrams/framework-architecture.mmd` 加节点与边，重新渲染：`npx -y @mermaid-js/mermaid-cli -i docs/diagrams/framework-architecture.mmd -o docs/diagrams/framework-architecture.svg`，再更新 `docs/framework-architecture.html` 内联的 SVG。命令与规矩见 `docs/architecture.md:24-28`。
- [x] 8.3 `test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md`：架构图、覆盖回调清单（7 项 → 新清单）、"容易踩的坑"里删掉"时间冻结"这条隐含前提、补"世界在 `AEAssist4.Simulation`"。
- [x] 8.4 `docs/combat-routine-simulator-fixtures.md`：补"场景是 setup 不是数据源"一节；顺手订正 `:9-20` 的场景表——它只有 9 行，实际 10 个（`BardScenarioController.cs:13-26` 的 `Demo2`，`SimulatorBardScenarioTests.cs:16-29` 断言 10 个）。

## 9. 验证（发布门禁口径）

- [x] 9.1 `dotnet build AEAssist4.sln -c Release` 0 错误。
- [x] 9.2 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿。
- [x] 9.3 `--smoke` 与 `--bard-smoke` 退出码 0。
- [x] 9.4 `dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks`：`frame publisher` 档仍应为 `0.00 B/frame`（模拟世界的回填不改真实发布路径，这一档本就不该动；动了说明改串了）。
- [x] 9.5 `openspec validate establish-simulated-combat-world --strict` 通过。
- [x] 9.6 复核一遍"线上路径一行不改"：`git diff --stat src/AEAssist4` 应当只有**零改动**（本变更只动 `test/` 与文档）。

## 与计划有出入的地方

1. **`MockMemApiTarget` 的目标 id 从 1001/1002 变成世界里的实体 id（任务 5.4）**。任务写的是"改成世界实体表上查询，**保持**既有 id 1001/1002 不变"——这两件事做不了一起：世界里的敌对实体是 7（以及 Area/SettingsHotkeyTimeline 场景的 8、9），"从实体表查"就只能报 7/8/9，要报 1001/1002 就得另存一份，正是这条 change 要消掉的"同一批事实两个答案"。先 grep 全仓确认没有断言依赖那两个 id（`MockMemApiTarget.cs` 是 `1001` 的唯一出现处）再改。**名字保住了**：世界多存一个显示名，场景 setup 仍然给 "Training Dummy"。`SetTarget`/`ClearTarget` 也顺势改成写回世界——它是"当前目标"这个事实的写侧，留着不写就是半个事实。
2. **玩家等级统一成 90、两个 id 并成一个（任务 5.2）**。以前帧里的玩家快照说 100 级（`BardScenarioController` 的常量），`MockMemApiClient` 说 90 级；帧里的 ObjectId 是 1，客户端报的 EntityId 是 `0x10000001`。身份收口到世界之后只能各选一个：等级选 90，因为模拟器另外两处（`MockPlayerState.Level`、客户端的默认值）都是 90，而 `PlayerSnapshot.Level` 在全仓没有读者（grep 确认）；id 只留一个（`SimulatedPlayer.ObjectId`），因为真实环境里这两处读的本来就是同一个游戏实体 id（`MemApiCombatFrameSnapshotSource.cs:53` 读 `IBattleChara.EntityId`，`MemApiClient.cs:26` 读 `IPlayerState.EntityId`），而 `IMemApiClient.LocalPlayer` 在全仓也没有读者。消掉的是既存不一致，不是引入新的。
3. **世界多了一个 `SimEntity`（任务 3.1 / 4.1）**。`EntitySnapshot` 没有名字字段，而"按 Dalamud 的形状问世界"（对象表、目标表）要能答名字。所以实体表存 `SimEntity(EntitySnapshot Snapshot, string Name)`，`SetEntities` 收 `ReadOnlySpan<SimEntity>`，`TryCopyEntities` 只抄 `Snapshot`。名字由场景声明，不是替身自带的常量。
4. **虚拟时钟起点是 0（任务 3.2 / 7.2）**。原来的 `_nowMs` 初值是 10_000（一个没有含义的魔数）。虚拟时钟从 0 开始、切场景推 100ms，所以 `SimulatorBardScenarioTests` 的 `MonotonicTimeMs > 10_000` 换成了更强的断言：**每次切场景恰好 +`DefaultAdvanceMs`**。
5. **`MockFramework.LastUpdate` 用固定纪元（任务 6.3）**。`DateTime` 这个签名表达不了"虚拟时间"。取 `DateTime.UnixEpoch + 虚拟毫秒`，不引入任何墙钟读取，且全仓无人读它（grep 确认只有 `MockFramework` 自己定义）。`UpdateDelta` 改成"上一次 `TriggerFrame` 到这一次之间模拟时间走了多少"。
6. **计划外发现：`MemApiAction` 每帧抛异常，掐断整条每帧管线（既存缺陷，本变更不修）**。`--bard-smoke` 的日志里每帧一条 `OnUpdateFrame error: Address for ActionManager.Instance is null`。查下来：真实的 `MemApiAction` 是 `IFrameworkUpdate`（优先级 3），`OnFrameworkUpdate` 里那句 `ActionManager.Instance()` 在模拟器进程里**自己就抛**，代码里 `if (am == null) return` 的兜底根本走不到；而 `App.OnFrameworkUpdate`（`src/AEAssist4/App.cs:78-83`）逐个调用每帧服务时没有逐项 try/catch，于是优先级 3 之后的服务（热键、`CombatRoutineFrameCoordinator`、`ModuleManager`、`OverlayService`）同帧全部被跳过。**这不是本变更引入的**：`git stash` 回到改动前的代码跑同一个 `--smoke`，日志里是同一条异常。也没有修——修它要么改 `App.OnFrameworkUpdate`（撞"线上路径一行不改"），要么在模拟器里决定"这个真实适配器不该跑"，而后者正是 `simulate-dalamud-game-objects` 的"环境面清单"要回答的问题。**后果照实说**：今天 `--bard-smoke` 验证的是"初始化与渲染没崩"，**不是**"生产调度链跑起来了"。
7. **任务 8.3 说的"删掉时间冻结这条隐含前提"没有落点**：`Simulator/AGENTS.md` 的"容易踩的坑"里本来就没有这一条。改成新增一条"模拟时间不会自己走"——那是本变更引入的新行为，读文档的人会踩。第 6 条也一并记进了 `DalamudMock/AGENTS.md` 的坑与两处"验证"小节。
8. **顺手订正了分析器条数的文档漂移（不在任务清单里）**。根 `AGENTS.md:36`、`docs/architecture.md:39`、`framework-architecture.mmd` 都写"7 条诊断（`AEAS0001`–`AEAS0007`）"，实际是 8 条（`AEAS0008` 禁在 Core 里直接取时间，`src/AEAssist4.Analyzers/NoDirectClockAnalyzer.cs:27`）。它就落在我这次要改的那张表与同一个图上，带着一个已知错的数字走没有意义。

