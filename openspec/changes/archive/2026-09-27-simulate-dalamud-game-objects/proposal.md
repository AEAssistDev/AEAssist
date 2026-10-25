# 把"环境面"变成清单，并让模拟环境提供 Dalamud 对象

## Why

**前两条 change 之后世界会走时间、动作有后果，但"哪些代码在模拟下是真的"仍然没有出处。** 今天只有一张 7 项的替换清单（`SimulatorWindow.cs:91-98`）：往里加一项或不去加，都没有判据。而替换清单之外的**真实**适配器在模拟进程里是活的：`MemApiAura`、`MemApiCombat`、`MemApiJobGauge`、`MemApiParty`、`MemApiChat`、`MemApiIcon`、`MemApiCountdown`，以及具体类型 `MemApiAction`（它还是 `IFrameworkUpdate`，每帧都在 `MockFramework.TriggerFrame()` 下跑一次 `OnFrameworkUpdate`）。于是"模拟器里跑的是生产代码"这句话，对不同的适配器成立程度完全不同，没人能一眼说出差在哪。

**"逐步模拟 Dalamud 真实环境"这个方向上到底有几条路走得通，从没被量过。** 逐个适配器看过之后，结论比预期窄得多——**14 个适配器里，改造前只有 1 个（`MemApiAura`）在真正跑生产代码**，其余要么被替换、要么撞上下面三面墙（撞墙却仍活在模拟进程里的另记）：

| 墙 | 是什么 | 挡住了谁 |
|---|---|---|
| **Lumina 数据表** | `IDataManager` 后面是 Excel sheet，要游戏数据文件。`MockDataManager` 抛异常不是懒，是没得选（`DalamudMock/MockDataManager.cs:13-23`） | `MemApiData`、`MemApiIcon`，以及所有做表查询的混血适配器 |
| **Dalamud 不可构造的 sealed 类型** | `IJobGauges.Get<T>()` 的 `T`（`PLDGauge` 之类）在进程外造不出来，`MockJobGauges.cs:11` 只能抛 | `MemApiJobGauge` |
| **FFXIVClientStructs 内存** | `ActionManager.Instance()`、`AgentMap.Instance()`、`UIModule.Instance()` 之类，脱离游戏进程读不到 | `MemApiAction`（`ActionManager.*` 调用 24 处）、`MemApiCountdown`（纯内存），以及每个混血适配器的内存分支 |

**同时有一条自相矛盾一直挂着**：世界（从阶段 0 起）持有实体表，而假的对象表说"一个对象都没有"——`MockObjectTable.LocalPlayer` 恒 null、`CreateObjectReference` 恒 null、所有枚举恒空（`DalamudMock/MockObjectTable.cs:12-28`），`MockPartyList` 是空队伍。同一批事实两个答案，而真实适配器要读的时候读到的永远是后一个。

**还有两处"撞墙却没被替换"的活雷**，都是这次调查里顺出来的：

1. `IMemApiIcon` 从没被 Mock。展开设置窗口的爆发药下拉时：`ConfigWindow.cs:100` → `:129` 的 `_icons.GetPotionIconId` → 真实 `MemApiIcon.cs:63`（它调 `:65` 的 Excel 查询；`:62` 的 `GetJobIconIdByJob` 是纯算术，不查表） → `MockDataManager.cs:22` 抛 `NotImplementedException`，异常被 `SimulatorWindow.cs:294-298` 吞掉，那一块界面直接断在半截。文档里"普通模式下界面某块空白往往对应一条被吞掉的 Module error"（`SimulatorWindow/AGENTS.md:99`）说的就是这类。
2. `IMemApiJobGauge` 也没被替换，真实实现在模拟器里是活的，一被读到就撞 `MockJobGauges`。今天没炸只因为没人读它（帧侧的量谱来源早就被整体替换了）——**"今天没炸"不是"安全"**。

**但有一条比"接回 2 个适配器"大得多的口子，这次也量出来了：有些适配器只差少数几处读取。** 逐个读下来，撞墙的位置并不像表面上那么均匀——`MemApiTarget` 的 19 个成员里只有 **3 个**撞墙（`CanUseActionOn` 与 `ShieldPercent` 读内存、`HasPositional` 读表，`MemApiTarget.cs:158-176`），其余 16 个（**包括全部身位几何**：`FrontPosition`/`BehindPosition`/`SidePosition`/`ClosestAttackPosition`/`FlankPosition`）只需要对象层就能跑真代码。为这 3 处开一个只装原始事实的窄口子，就能让 `MemApiTarget` 整体跑真代码、删掉 `MockMemApiTarget` 那份平行实现——而今天那份实现给几何方法返回的是常量（`MockMemApiTarget.cs:21-40`），"算了"是假的。

**这个口子不能无限开，界线要一次说清。** 同样的问题在 `MemApiAction` 上答案是否定的：它有 24 处 `ActionManager.*` 调用，读的是 `RecastDetail*` 这类**指针**（`MemApiAction.cs:99-102`），把它抽成"返回标量的口子"等于把最烫手、最跟着客户端版本走的生产代码重写一遍，为的是让模拟跑真代码——代价与风险都远超收益。所以本变更只对**撞墙处少且返回标量**的适配器开口子，并把"为什么 `MemApiAction` 不开"逐条记档，免得下一个人重新推一遍。

**三面墙本身翻不过去，这一点不变。** 假 FFXIVClientStructs 内存等于自己重写一遍游戏，struct 布局还跟着客户端版本走。所以目标 3 的终点（战斗流程可以完全模拟）主要靠阶段 1 的世界模型，真机保真度靠阶段 3 的录制回放，**不是**靠把 Dalamud 服务层做真。

## What Changes

**A. 环境面清单落成唯一出处**

"换一个环境必须提供什么"写成一份清单：**读世界**（`ICombatFrameSnapshotSource`）、**动作机制**（`IMemApiAction`，读写同一个子系统）、**帧外标量**（`IMemApiAura.IsInCombat`/`IsBetweenAreas`、`IMemApiClient.IsDead`）、**时钟**（`IClock`）。其余 11 个 `IMemApiXxx` 不属于环境面——它们是"游戏能告诉你什么"，在模拟环境下由替身转发世界的读数或报不可用即可。判据是"**这个读数能不能由替身转发**"，不是"会不会随战斗变化"：量谱、队伍、遭遇会随战斗变化，但可以由替身转发，所以不在环境面里。

配一条机械核对的测试：模拟器的替换清单与这份清单必须一致（多一项少一项都红）。清单本身写在 `MemApiInterface/AGENTS.md` 与 `Simulator/AGENTS.md` 各一处，互相指向而不是各写一遍。

**B. 逐适配器归类：一条判据 + 一张表**

判据只有一句话：**一个适配器能不能在模拟下跑真代码，取决于它的每一处读是不是都落在"服务接口 + 标量/纯值"上。** 只要有一处撞上面三面墙里的任意一面，就整体替换该接口——类是整体注册的，没法只换一半。

表里逐个记 14 个适配器的归属与理由（开放类 / 撞哪面墙 / 模拟下是整体替换还是跑真代码）。这张表取代"替换清单靠口口相传"。

**C. 世界支撑的 Dalamud 对象层**

实现由世界实体支撑的假 `IBattleChara`/`IGameObject`/`ICharacter`（全仓第一个），并让它成为有内容的 `IObjectTable`/`IPartyList`/`ITargetManager`。于是"世界里有实体"与"对象表里能查到实体"变成同一个答案。

**D. 接回能跑真代码的适配器**

对象层到位后，`IMemApiClient` 交回真实实现（它只读 `IClientState`/`IPlayerState`/`IObjectTable`，`MemApiClient.cs:39-41` 的 `IsDead`/`HasTarget` 要的正是对象层），删掉 `MockMemApiClient` 这条平行实现。`MockPlayerState` 与 `MockClientState` 改成世界支撑的标量（职业/等级/名字/地图），因为真实适配器读的就是它们。

**E. 撞墙的接口整体替换，补上今天漏的两个，且不用乐观值伪装**

`IMemApiIcon` 补一个模拟实现：图标 id 取不到就返回 0，让 UI 走既有的降级分支（与 `MockMemApiTextures` 返回 null 同一套做法），**修掉爆发药下拉那个断面**。`IMemApiJobGauge` 同样替换（接世界）。所有撞墙的模拟实现 SHALL 报不可用或优雅降级，SHALL NOT 返回一个假的具体值来"看起来能用"——`MockMemApiData` 那句话反过来讲就对了：能真实实现的就真实实现，不能的给形状正确的 stub。

**F. 为"只差少数几处读取"的适配器开窄口子，让它的其余逻辑跑真代码**

先做 `IMemApiTarget`：把 `CanUseActionOn`/`ShieldPercent`/`HasPositional` 变成三处**只返回标量**的口子，`MemApiTarget` 整体跑真代码，删掉 `MockMemApiTarget`。口子只装原始事实（"能不能对目标用这个动作"、"护盾百分比"、"这个 BaseId 是否全方位"），**判定与几何计算留在适配器里**——模拟侧不提供结论，只回答问题。

这条是本变更里唯一一处**动生产代码**的部分，也是唯一一处允许的：它的收益（16 个成员的真实实现 + 少一份平行实现）写得出来。同类口子在 `MemApiAction` 上**明确不开**，理由记档（见上）。这一组带退出条件，见 tasks。

## Capabilities

### New Capabilities

- `combat-simulation-environment`: "换一个环境必须提供什么"的清单，以及"每个适配器在模拟环境下跑真代码还是被整体替换"的判据与账目。

### Modified Capabilities

无。本变更不改既有 capability 的任何要求。

## Impact

- **文档（本变更的主要产出）**：`Framework/MemApiInterface/AGENTS.md` 加"环境面清单"一节；`test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md` 的替换清单改为指向它 + 逐适配器归属表。
- **模拟世界工程**：加对象层（假 `IBattleChara`/`IGameObject`/`ICharacter` + 世界支撑的对象表视图）。**这一步会给 `AEAssist4.Simulation` 引入 Dalamud 引用**（它到今天为止是 Dalamud-free 的，这是第一次）。
- **模拟器**：`MockObjectTable`/`MockPartyList`/`MockTargetManager` 改为世界支撑；`MockPlayerState`/`MockClientState` 改为世界支撑的标量；删 `MockMemApiClient`；新增 `MockMemApiIcon`；新增/替换 `IMemApiJobGauge`。
- **生产代码（仅 F 组，且仅这一处）**：`IMemApiTarget` 的 3 个成员改为走窄口子、`MemApiTarget` 的构造依赖相应调整、新增口子接口与其线上实现。其余一律不动。
- **测试**：新增"替换清单与环境面清单一致"的机械核对；新增对象层断言（世界有几个实体，对象表就能查到几个）；新增 `MemApiClient` 与 `MemApiTarget` 真实实现在世界上的行为断言（含身位几何）。
- **不受影响**：除 F 组那一处之外，线上路径一行不改；`MemApiAction`/`MemApiCombat`/`MemApiParty`/`MemApiChat`/`MemApiDuty`/`MemApiCountdown`/`MemApiData`/`MemApiIcon`/`MemApiJobGauge` 全部不动。

## Roadmap

1. `establish-simulated-combat-world`（阶段 0）：世界与虚拟时钟。
2. `simulate-action-consequences`（阶段 1）：动作产生后果。
3. **本变更**（阶段 2）：环境面清单 + 对象层 + 适配器归属账。
4. `record-and-replay-real-frames`（阶段 3，**尚未开工，只留计划**）：见下。

## Future：阶段 3 的计划（录制与回放）

**为什么它排在最后却可能是收益最高的一条。** 世界模型只能**逼近**真机；录制回放拿到的是真机本身。两者的分工是：回放回答"当时到底发生了什么"，世界模型回答"换个决策会怎样"。

**为什么它的成本意外地低。** 帧已经是纯值、不含任何 Dalamud 引用（`combat-routine-combat-snapshot` 定了这件事），所以录制器不需要碰内存——它只是一个**透传并落盘**的包装，实现 `ICombatFrameSnapshotSource` 与 `IMemApiAction`，把每帧的纯值和每次动作提交按顺序写出去。回放侧是从文件读的同一个接口。两边的形状今天就已经存在，不需要新的抽象。

**要做的事（等开工时再细化成 change）：**

- 线上录制：一个透传包装，按开关启用（默认关闭），逐帧落盘。需要一个格式与版本号（谁拥有兼容性、旧录制能不能被新宿主读）。
- 离线回放：一个读文件的 `ICombatFrameSnapshotSource`，在模拟器与 xUnit 里逐帧重放，可选地断言"当时提交了哪个动作"。
- 两类用例：**真机回归**（把一次真实战斗变成确定性测试，与世界的决策对比，差异就是世界的保真度缺口）与 **ACR 回归**（同一个 ACR 的两个版本对同一份录制给出相同决策）。
- 先要定的三件事：录制格式与版本；录哪些分区（全录还是按需）；录制的开销与开关（线上默认关闭，且要能说清它对每帧的影响）。
- 明确不做：不做"边录制边回放"的混合模式；不做录制内容的压缩与脱敏（先跑通，后优化）。

**预期落点**：新增 capability `combat-simulation-record-replay`；录制器放在线上侧（它必须碰真实环境），回放器放在 `AEAssist4.Simulation`（它与世界模型是替代关系）。
