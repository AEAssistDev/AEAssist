# 建立模拟战斗世界与虚拟时钟

## Why

**模拟器的时间是停的，所以它跑过的是 10 张快照，不是 10 段战斗。** `BardScenarioController.Advance()`（`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs:116`）全仓零调用者，时间只在切换场景时跳一次 +100ms（`:63`）；`SimulatorWindow.OnUpdateFrame`（`:118-130`）每帧只调 `TriggerFrame()` 与 `ProcessInteraction()`。后果沿调度链一路传下去：

- `AttemptLedger.Expire` 按 `DeadlineMs <= nowMs` 判定（`Modules/CombatRoutine/Scheduling/AttemptLedger.cs:86-89`）——`nowMs` 不动，**超时永不触发**，attempt 只能靠事件确认。
- `PlanStateMachine` 的步骤 deadline 与 `_stepTickMs` 差值同理（`Scheduling/PlanStateMachine.cs:50-73`）。
- `GcdCycleTracker.Advance` 要求投影结束时刻前移 >250ms 才 +1（`Scheduling/GcdCycleTracker.cs:16-45`）——**GCD 周期号恒为 0**。
- `CombatFramePublisher` 的窗口 `windowStart == windowEnd`（`Targeting/CombatFramePublisher.cs:98`）。

**世界没有主人，所以"让它动起来"无从下手。** 今天会随战斗变化的状态散在 6 个替身类里，且全是编译期常量：`MockMemApiClient`（诗人 90 级，`:12`）、`MockMemApiDuty`（恒在副本/Boss/8 人，`:9-15`）、`MockMemApiTarget`（两个假人，`:10-15`）、`MockMemApiData`（5 瓶药，`:10-17`）、`MockMemApiTextures`（恒 null）、`BardScenarioController`（按 `Scenario` 枚举查表，`:142-185`）。没有任何一处是"战斗现在是什么样"的持有者。

**帧外的三个标量走的是另一条分支。** `MockCondition` 的所有 flag 恒 false（`DalamudMock/MockCondition.cs:12`），于是真实适配器 `MemApiAura.IsInCombat()` 恒 false，而它是 `CombatRoutineService.cs:118` 的热键门控输入——**同一批事实在帧里和帧外有两个答案**。

**还有一条既存的规格义务没被满足。** `combat-routine-package-demo` 要求 "Simulator fixtures SHALL deterministically provide Bard gauge, statuses, action replacement/cooldowns/charges, entities/hitboxes, party, countdown/encounter, and event history"。今天的 fixture 对 cooldowns/charges 给的是常量（`IsActionOffCooldown => true`、`GetCooldownMs => 0`、`MaxCharges => 1`，`BardScenarioController.cs:242-251`）——名义上提供，实际没有任何"复唱状态"可言。

**为什么现在做。** Wotou 验收基准（`docs/wotou-acr-requirements.md:1097` 起）里"Proc/Aura 和 gauge 实时变化"、"战斗开始时只启动一次"、"死亡、停手和 Rotation 切换明确取消"这几条，都要求世界会随时间变。本变更把这个世界立起来并让时间开始走；让动作产生后果是下一条 change（`simulate-action-consequences`）。

## What Changes

**A. 新建模拟世界工程（纯库）**

- `test/AEAssist4.Simulation/`，`net10.0-windows`、`Platforms=x64`、纯库**不设 `OutputPath`**（与 Contracts/Analyzers/Tests/Benchmarks 同类，见根 `AGENTS.md:45`）。引用 Core 与 Contracts，**暂不引用 Dalamud**——世界在第一步只需要 Core 的 `IClock`/`IMemApiXxx` 与 Contracts 的帧纯值。
- `SimulatedCombatWorld`：模拟环境下唯一持有可变状态的地方。状态放固定容量数组（实体、队伍、状态、动作状态），按 `Span` 回填，稳态零分配。
- `VirtualClock : IClock`：`ElapsedMs` 只在 `Advance(deltaMs)` 时变。
- `ICombatFrameSnapshotSource` 的实现从 `BardScenarioController` 移到世界上；`SourceLoss` 的"整体报不可用"语义原样保留（返回 null / `false` + `count = 0`，不填乐观值）。

**B. 既有假数据搬进世界**

`MockMemApiClient`/`MockMemApiDuty`/`MockMemApiTarget`/`MockMemApiData` 里**属于战斗状态的那部分**改成转发世界的读写（是否在战斗中、是否读图、是否死亡、实体表、队伍）。属于静态数据的部分（技能名/物品名字典、5 瓶药、图标）留在原处不动——那些不随战斗变化，不该进世界。

**C. 帧外标量改由世界回答**

`MockCondition` 的 in-combat / between-areas 与玩家死亡改读世界。这让 `MemApiAura`（真实适配器，`MemApiAura.cs:16-22`）在模拟器里第一次给出跟随战斗的答案，热键门控与执行门与帧同源。

**D. 场景从数据源降级为 setup**

`BardScenarioController` 保留为场景选择器与交互面板（`Select`/`ProcessInteraction`/`Attach` 不动），但它的帧读数改为转发世界。场景只做两件事：给世界做一次 setup、驱动一次交互。

**E. 时基统一到一处**

`MockFramework.LastUpdate` 不再用墙钟 `DateTime.Now`（`DalamudMock/MockFramework.cs:22`）、`UpdateDelta` 不再硬编码 16ms（`:24`），改由虚拟时钟供给。于是模拟进程里只有三个时基中的**一个**（另两个是 `_nowMs` 常量与 `Clock` 的 QPC）。

## Capabilities

### New Capabilities

- `combat-simulation-world`: 模拟环境下"战斗状态由谁持有、时间由谁推进、帧内外读数从哪里来"的契约。

### Modified Capabilities

- `framework-monotonic-clock`: "帧时间轴内一律用帧携带的时间戳"这条要求正文写死了 `MemApiCombatFrameSnapshotSource` 是唯一生产点，模拟环境下这个生产点是模拟世界。改的是"每个环境恰好一个生产点"的表述，要求名与两条既有 scenario 逐字保留，只加一条模拟侧的 scenario。

## Impact

- **新工程**：`test/AEAssist4.Simulation/`（csproj、`SimulatedCombatWorld`、`VirtualClock`、`AGENTS.md`）。
- **工程引用**：`AEAssist4.Simulator.csproj` 与 `AEAssist4.CombatRoutine.Tests.csproj` 各加一条对 Simulation 的引用。
- **模拟器**：`SimulatorWindow.OnLoad` 的覆盖回调（`:89-99`）里，`ICombatFrameSnapshotSource` 改为指向世界；`MockFramework` 与 `MockDalamudHost` 接虚拟时钟；`MockCondition` 与三个 `MockMemApi*`（`Client`/`Duty`/`Target`）改读世界（`Data`/`Textures` 是静态数据，不动）。
- **测试**：`SimulatorBardScenarioTests`（`test/AEAssist4.CombatRoutine.Tests/SimulatorBardScenarioTests.cs:13-175`）改成对世界断言；新增世界自身的单测（状态读写、span 回填、推进）。
- **文档**：`docs/architecture.md` 的工程表（`src/` 下仍是 8 个，`test/` 侧由 3 个变 4 个；那张表共列 11 → 12 行）与三条接入路径里的第二条；`test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md`；`docs/framework-architecture.html` + `docs/diagrams/framework-architecture.mmd`（工程关系图）。
- **不受影响**：线上路径一行不改。真实适配器、`ServiceRegistrar`、Core 内部结构都不动。

## Roadmap

本变更配套两条后续 change：

1. `simulate-action-consequences`（阶段 1）——提交动作产生后果，复唱/GCD/充能/状态/血量按虚拟时间推进。
2. `simulate-dalamud-game-objects`（阶段 2）——世界支撑的 Dalamud 对象层，按"读世界的方式"决定每个适配器在模拟下跑真代码还是整体替换；末尾留阶段 3（录制与回放）的 Future 计划。
