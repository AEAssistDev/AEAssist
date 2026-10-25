> 落地顺序即依赖顺序。第 1-3 组零风险（纯文档 + 两个 stub），第 4-6 组是主菜。
>
> **退出条件（先看这个）**：第 4 组的第一步是成本校准——先写最小的一个假游戏对象并让它编译通过，用编译错误的数量判断 `IBattleChara` 一族的成员面。若远超预期，**本变更可以只落第 1-3 组**（清单、归属表、补雷），把第 4-6 组拆成单独一条 change。第 1-3 组本身已经满足"逐步模拟有据可依"这个目的。
>
> 三条硬口径：**除第 6 组那一处之外线上路径一行不改**；口子里只装原始事实；模拟实现不返回假的具体值。

## 1. 环境面清单（唯一出处 + 机械核对）

- [x] 1.1 在 `Framework/MemApiInterface/AGENTS.md` 新增"环境面"一节：读世界（`ICombatFrameSnapshotSource`）、动作机制（`IMemApiAction`）、帧外标量（`IMemApiAura.IsInCombat`/`IsBetweenAreas`、`IMemApiClient.IsDead`）、时钟（`IClock`）四项，逐项写清"为什么它在环境面里"。
- [x] 1.2 同节补一段"什么不在环境面里以及为什么"：其余 11 个 `IMemApiXxx` 是"游戏能告诉你什么"，在模拟环境下由替身转发世界的读数或报不可用。（判据用"能不能由替身转发"——原稿写的"不随战斗变化"是错的，量谱/队伍/遭遇恰恰会变，已订正。）
- [x] 1.3 `test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md` 的替换清单改为**一行指针**指向 1.1 那一节 + 本地的逐适配器归属表（第 2 组），不再各写一遍清单。
- [x] 1.4 机械核对测试：把模拟器实际替换的注册项与清单比对，两侧必须一一对应。实现方式自选（读 `SimulatorWindow` 的替换调用列表 + 反射比对，或让替换清单由一个可读的类型/数组表达再断言），**要求是加/删一项就红**，不靠人工比对。

**验收**：故意在替换清单里多注册一项，核对测试变红；撤掉后变绿。

## 2. 逐适配器归属表（判据 + 账目）

- [x] 2.1 在 `test/AEAssist4.Simulator/DalamudMock/AGENTS.md` 新增归属表：14 个适配器逐个一行，列出归属（跑真代码 / 开窄口子后跑真代码 / 整体替换）、依据（撞哪面墙或"每处读都是服务+标量"）、以及整体替换者的降级形态。
- [x] 2.2 表头写清判据本身：**看它怎么读世界，不看签名里有没有游戏对象**；撞任一类就整体替换（内存 / Lumina 表 / 不可构造的 Dalamud 固有类型）。
- [x] 2.3 补一句否决记录：假 FFXIVClientStructs 内存方案为什么不考虑（见 design.md 决定 1）。
- [x] 2.4 补一条"归属表与替换清单不分歧"的核对（与 1.4 同一个测试即可：表里说跑真代码的，替换清单里不许出现）。

**验收**：表里 14 行齐全；每一行的"依据"都能指到具体代码位置。

## 3. 补雷：两处"撞墙却没被替换"

- [x] 3.1 新增 `MockMemApiIcon`（`DalamudMock/`）：所有取图/取 id 的成员返回"取不到"（图标 id 返回 0、纹理返回 null/false），让 UI 走既有降级分支。**理由写进注释**：它背后是 `IDataManager`（Lumina 表），模拟下没有数据源，返回一个编造的 id 比返回 0 更坏。
- [x] 3.2 覆盖回调注册 `MockMemApiIcon`。**这一条修掉的是**：展开设置窗口爆发药下拉时的 `ConfigWindow.cs:100` → `:129` → 真实 `MemApiIcon.cs:62` → `MockDataManager.cs:22` 抛，异常被 `SimulatorWindow.cs:294-298` 吞掉、界面断在半截。
- [x] 3.3 修复后验证"爆发药下拉不再断在半截"。**验证方式是结构性核对 + 断言，不是人工点击**（人工点击没做，见文末 §14）：`MockMemApiIcon.GetPotionIconId` 恒返 0，而 `ConfigWindow.DrawPotionIcon` 在 `iconId <= 0` 时早退——环闭合，`MockDataManager` 那条抛异常的路不再被走到。断言在 `SimulatedObjectLayerTests.MockedIconReportsNothingAvailable`。
- [x] 3.4 `IMemApiJobGauge` 同样补上模拟实现并注册，接世界的量谱状态（帧侧量谱来源本来就是世界，这里只是让接口本身也不再指向会抛的真实实现）。
- [x] 3.5 两处都写进第 2 组的归属表，理由是"撞 Lumina 表"与"撞不可构造的固有类型"。

**验收**：模拟器里爆发药下拉不再中断；`IMemApiJobGauge` 被读到时不抛。

## 4. 世界支撑的 Dalamud 对象层

- [x] 4.1 **成本校准（先做这一步）**：写最小的一个假游戏对象（只实现编译所需成员，成员体一律 `throw new NotImplementedException()`），让它编译通过，数一下有多少成员。成员面远超预期就触发本文开头的退出条件。
- [x] 4.2 实现世界实体支撑的游戏对象三层（`IGameObject` → `ICharacter` → `IBattleChara`）：持有 `(世界, objectId)` 一对，**每个成员现从世界的实体记录读，不缓存任何字段副本**（design 决定 3）。位姿、血量、名字、`BaseId`/`EntityId`/`ObjectKind`、`HitboxRadius`、`IsTargetable`、`OnlineStatus`、`TargetObject` 这些按世界实体填；世界没有的事实报默认值而不是编一个。
- [x] 4.3 `MockObjectTable` 改为世界支撑：`LocalPlayer`、`SearchById`、`SearchByEntityId`、索引器、按 `ObjectKind` 分类的枚举（`PlayerObjects`/`CharacterManagerObjects`/`ClientObjects`/`EventObjects`）从世界实体表来。
- [x] 4.4 `MockPartyList` 改为世界支撑（队伍成员 + 各槽位）。
- [x] 4.5 `MockTargetManager` 的七个槽位改成世界上的"当前目标/焦点目标/鼠标指向"；`SetTarget`/`ClearTarget` 写回世界，让 UI 上的目标切换在帧里看得见。
- [x] 4.6 对象层不是"读的世界快照"而是"世界的视图"：世界推进之后，同一个 objectId 的对象读数跟着变，不需要任何同步步骤（这是 spec 里那条 scenario）。

**验收**：世界配 3 个实体，对象表枚举出 3 个；把其中一个血量归零，经对象表读它已死亡且不可选中。

## 5. 接回真实适配器（对象层的直接收益）

- [x] 5.1 `MockPlayerState` 改为世界支撑的标量（名字、等级、`ClassJob.RowId`、`EntityId`）——真实 `MemApiClient` 读的就是它（`MemApiClient.cs:26-31`）。
- [x] 5.2 `MockClientState` 的登录态与地图改由世界供给（`IsLoggedIn`/`TerritoryType`）。
- [x] 5.3 若 `MemApiTextures` 也要接回：`MockTextureProvider.MockSharedTexture.GetWrapOrEmpty()`（`MockTextureProvider.cs:49`）改成返回自身而不是抛，让真实 `MemApiTextures.GetIcon`（`MemApiTextures.cs:20-22`）能跑通。成本很低，顺手做。
- [x] 5.4 删掉 `MockMemApiClient.cs`，覆盖回调去掉那一条；真实 `MemApiClient` 从此在模拟环境下运行。
- [x] 5.5 跑一遍现有测试与 `--bard-smoke`，逐个判断冒出来的差异是"暴露了真问题"还是"世界的假数据没配齐"（design 的 Risks 里记了这条），把结论写进文末"与计划有出入的地方"。

**验收**：`IMemApiClient` 在模拟环境下的解析结果是 `MemApiClient`（可用 1.4 的核对测试顺带断言）。

## 6. 用窄口子让 `MemApiTarget` 跑真代码（唯一动生产代码的一组）

- [x] 6.1 定义窄口子接口（暂名 `ITargetFacts`，落点与命名以 `Framework/MemApiInterface/` 的既有约定为准）：只装 3 个标量成员——`CanUseActionOn(IGameObject?, uint)`、`ShieldPercent(IGameObject?)`、`IsOmnidirectional(uint baseId)`。**不装结论**：`HasPositional` 由适配器自己按 `IsOmnidirectional` 得出，不把 `HasPositional` 本身放进接口。
- [x] 6.2 线上实现把 `MemApiTarget.cs:158-176` 那三段搬过去（`ActionManager.CanUseActionOnTarget`、`(Character*)ch.Address->CharacterData.ShieldValue`、`BNpcBase.IsOmnidirectional`），行为一字不改。
- [x] 6.3 `MemApiTarget` 改为注入口子、其余成员一字不改；`IMemApiTarget` 接口签名**一个字不改**（口子是实现细节，不是新接口面）。
- [x] 6.4 模拟实现：由世界实体回答三个事实（护盾值从世界实体读；`CanUseActionOn` 与 `IsOmnidirectional` 由场景声明，未声明时报"不知道"而不是猜一个）。
- [x] 6.5 删掉 `MockMemApiTarget.cs`，覆盖回调去掉那一条。
- [x] 6.6 `MemApi/AGENTS.md` 与 `MemApiInterface/AGENTS.md` 的记录：`MemApiTarget` 的依赖列加一条、`IMemApiTarget` 的存量清单一节说明"口子只装原始事实、判定留在适配器里"，并记下**为什么 `MemApiAction` 不开同样的口子**（design 决定 5）。

**验收**：`git diff src/AEAssist4` 只涉及 `MemApiTarget.cs` + 新增的口子接口与其实现 + 两份 AGENTS.md；`IMemApiTarget` 的签名 diff 为空；身位几何在模拟环境下由真实实现算出（7.x 有断言）。

## 7. 测试

- [x] 7.1 归属表/清单一致性核对（1.4 与 2.4）。
- [x] 7.2 对象层：世界配实体 → 对象表枚举得到同一批；血量归零 → 已死亡 + 不可选中；世界推进后同一 objectId 读数跟着变。
- [x] 7.3 真实 `MemApiClient` 在世界上的行为：登录/未登录、职业已知/未知（`ToJobId` 的 null 分支，`MemApiClient.cs:34-37`）、`IsDead` 随世界血量变。
- [x] 7.4 真实 `MemApiTarget` 在世界上的身位几何：给定实体位置与朝向，`FrontPosition`/`BehindPosition`/`SidePosition`/`ClosestAttackPosition`/`FlankPosition` 的返回值与手工算的期望一致；`HasPositional` 在声明为全方位/非全方位两种输入下都给出正确结论。
- [x] 7.5 未经声明时口子报"不知道"而不是猜；`MockMemApiIcon` 的所有取图路径返回"取不到"。
- [x] 7.6 `dotnet test test/AEAssist4.CombatRoutine.Tests` 全绿。
- [x] 7.7 `--smoke` 与 `--bard-smoke` 退出码 0；爆发药下拉按 3.3 的写法验证（结构性核对 + 断言，人工点击没做）。

## 8. 文档与图

- [x] 8.1 `test/AEAssist4.Simulation/AGENTS.md`：改掉"本工程不引用 Dalamud"那条本地约定，说明现在引用 Dalamud **只为实现它的接口、不读它的实现**；补对象层一节（点名每个假对象类型）。
- [x] 8.2 `test/AEAssist4.Simulator/AGENTS.md` 与 `DalamudMock/AGENTS.md`：覆盖回调清单、`MockDalamudHost` 的表、文件清单逐个同步（删 `MockMemApiClient`/`MockMemApiTarget`，加 `MockMemApiIcon` 与 `IMemApiJobGauge` 的模拟实现）。那条"Mock 必须跟着 Dalamud 版本走、逐个补齐成员"（改造前在 `../AGENTS.md:98`，本次搬进 `DalamudMock/AGENTS.md` 的"容易踩的坑"）在对象层之后更要紧，补一句指向对象层。
- [x] 8.3 `docs/architecture.md`：游戏数据访问层一节补"环境面"，并说明"哪些适配器在模拟下跑真代码"有账可查。
- [x] 8.4 `docs/framework-architecture.html` + `docs/diagrams/framework-architecture.mmd`：游戏数据访问层那一段补环境面与对象层的两个节点；重新渲染（命令见 `docs/architecture.md:24-28`）。
- [x] 8.5 `docs/combat-routine-simulator-fixtures.md`：补一句"对象表/队伍列表反映世界的实体"，以及"撞墙接口的降级形态"。

## 9. 验证（发布门禁口径）

- [x] 9.1 `dotnet build AEAssist4.sln -c Release` 0 错误。
- [x] 9.2 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿。
- [x] 9.3 `--smoke` 与 `--bard-smoke` 退出码 0。
- [x] 9.4 benchmark 复查：`frame publisher` 档仍应为 `0.00 B/frame`；记录第 6 组那层间接调用对相关档的影响（不是分配，若某档明显变慢要说明）。
- [x] 9.5 `openspec validate simulate-dalamud-game-objects --strict` 通过。
- [x] 9.6 `git diff --stat src/AEAssist4` 只涉及 6.1-6.3 与 6.6 列的那些文件——出现别的生产文件就说明越界了。

## 与计划有出入的地方

### 1. 成本校准（4.1）：**53 个成员**——第一次量出来的 47 个是错的

先说结论：`IBattleChara` 一族的成员面是 **53 个**（`IGameObject` 22 + `ICharacter` 19 + `IBattleChara` 9 +
`IPlayerCharacter` 2 + `IEquatable<IGameObject>.Equals` 1）。**退出条件不触发**（53 远谈不上"远超预期"），
第 4-6 组照原计划落地。

**为什么第一次量出来只有 47。** 第一版校准只往 `AEAssist4.Simulation.csproj` 加了对 `Dalamud.dll` 的引用，
于是编译器把六个签名里出现 `RowRef<>` 的成员（`ClassJob`/`OnlineStatus`/`CurrentMount`/`CurrentMinion`/
`CurrentWorld`/`HomeWorld`）**静默跳过**了——它报的是 CS0012"`RowRef<>` 定义在未引用的程序集里"，
而那条错误被 CS0535 的过滤条件挡掉了，于是"少了一个引用"表现成"少报六个成员"。补上 `Lumina.dll` 之后
53 个一次性全报出来。**下次做同类校准，先确认报错过滤条件不会把编译器的"我量不了这一条"当成"这条不用实现"。**

顺带两条只有实机才能知道的：`IStatusList` 在这个 Dalamud 版本里**不存在**；`IBattleChara.StatusList`
返回的是具体类 `StatusList`，而它只有 `(nint)` 与 `(void*)` 两个**非公开**构造函数。

### 2. 接回真实适配器后暴露出的差异（5.5）：几乎没有，而"几乎没有"本身有解释

`MemApiClient`、`MemApiTextures` 一接回来，全套测试第一次跑就全绿（448 → 448），`--smoke`/`--bard-smoke`
退出码也是 0。逐条追下来原因是**它们本来就没有消费者走到那几步**：

- `IMemApiClient` 的消费者拿到的值与 `MockMemApiClient` 给的一样——因为两边读的都是同一个世界，而模拟侧
  唯一"替"过的就是那几个世界读数本身。这次接回删掉的是一份平行实现，不是一段行为。
- `IMemApiTarget` 在本仓**18/19 个成员没有调用点**（`MemApiInterface/AGENTS.md` 的存量清单早就记着），
  所以它从替身换成真实实现，生产路径上看不出变化。
- `--bard-smoke` 覆盖不到这条链（见第 12 条）。

真正找出差异的地方是**断言**，而且两条都是"生产实现本来的行为"，不是接线错误：

1. **`MemApiTarget.TryFindByName` 会跳过 `ObjectKind.BattleNpc`**（`MemApiTarget.cs:139`）——它找的是友方目标。
   我先写的断言是"按名字能找到训练假人"，结果找不到。这条已经钉进 `SimulatedObjectLayerTests`，免得下一个人
   当成"对象层没接上"。
2. **`MemApiTarget.FlankPosition` 选中的侧翼点不保证比目标中心离玩家更近**——两个候选点到目标的距离都等于
   玩家到目标的距离（是那个圆上的点），三角形可以是钝角。我先写的"更近"断言失败，改成断言**方向**（与目标
   朝向的夹角严格落在 90° 与 180° 之间）——那才是这条方法的性质。

另外为了让真实 `MemApiTarget` 的行为与替身逐条对上，对象层必须遵守两个约定，都是**逆映射**而不是新事实：
`EntityId == (uint)ObjectId`（真机上 `EntitySnapshot.ObjectId` 填的就是 `gameObject.EntityId`），
以及"非敌对 → `ObjectKind.Pc`"（真实采样器的方向是"`BattleNpc` → 敌对"，见 `MemApiCombatFrameSnapshotSource.cs:418-425`）。

### 3. `StatusList` 给不出来：对象层唯一一处必须抛的成员

Dalamud 的 `StatusList` 只有两个**非公开**构造函数，进程外构造不出来。任务是"世界没有的事实报默认值"，
但 `IBattleChara.StatusList` 的类型标注是**非空**，返回 null 会让调用方在更远的地方接到 NRE，所以它
**明确抛** `NotSupportedException` 并指向帧的 `StatusSnapshot`——这是 spec 里"报不可用"那一档，不是"编一个值"。
`ICustomizeData` 是另一回事：它是接口、能实现（36 个 byte/bool 成员），所以给全零而不是抛。

### 4. `Address` 报 0 这件事不是可选项

对象层的 `Address` 只能报 0（模拟环境没有游戏内存）。这让"`CanUseActionOn`/`ShieldPercent` 必须走窄口子"
从"设计偏好"变成"必须"——它们会拿这个 0 去解引用。第 6 组据此落地，没有回旋余地。

### 5. `InStoryline` 读 `OnlineStatus.RowId`，而 `default(RowRef<T>)` 会 NRE

这条是试出来的：`RowRef<T>` 的 `RowId` 是**存储字段**，但 `default` 的实例读它会抛
(`Object reference not set to an instance of an object`)。好消息是可以 `new RowRef<T>(null!, rowId, null)`
——脱离 `ExcelModule` 也读得出正确的行号（`.Value` 才需要数据表）。所以对象层的 `ClassJob`/`OnlineStatus`
报的是**真的行号**，`MemApiTarget.InStoryline` 因此给出 false 而**不是抛**。这条计划里没有，现在钉在
`SimulatedObjectLayerTests` 里。

### 6. `MockTextureProvider.GetWrapOrEmpty` 的"返回自身"改了形，而且收益是零可见的（5.3）

`ISharedImmediateTexture` 与 `IDalamudTextureWrap` 是两个不同的接口，"返回自身"做不到，所以新写了一个
`MockTextureWrap`（0×0、空句柄）。**而且这条的可见收益是零**：唯一的纹理消费者
`ConfigWindow.DrawPotionIcon` 在 `iconId <= 0` 时就返回了，而 `MockMemApiIcon` 正好返 0——所以真实
`MemApiTextures` 跑起来之后一张图也不会被画。做它的价值是"少一份平行实现"（那正是本变更的目标 3），
不是"修掉了什么"。**不要以为它修了爆发药图标的显示**：图标显示需要一份真的贴图数据，那是模拟环境没有的东西。

### 7. `MockTargetManager` 只做三个槽位，其余四个明确抛（对 4.5 的解释）

任务说"七个槽位改成世界上的当前/焦点/鼠标指向"——但世界只有这三条事实。我给世界加了焦点与鼠标指向
两个字段（它们是新的**事实**，不是新替身），其余四个（上一个目标、软目标、GPose 目标、名牌鼠标指向）
选择**读报 null、写明确抛**。没有给世界凭空补四个字段，也没有让写静默成功：静默吞掉一次写会让调用方
以为目标切换成功了，那比不支持更坏。

### 8. 世界新增的公开面比计划里写的多

计划只提了"对象层接世界"。实际还加了：`Party`（队伍表视图）、`IsSourceLost`、`IsLoggedIn`/`SetLoggedIn`、
`FocusTargetObjectId`/`MouseOverTargetObjectId` 与两个 setter，以及窄口子的两组声明表
（`DeclareOmnidirectional`/`TryReadOmnidirectional`、`DeclareActionUsableOnTarget`/`TryReadActionUsableOnTarget`）。
都是"对象层或口子要读的那条事实"，`.Reset()` 会把它们全部清掉。

### 9. `ITargetFacts` 的签名里没有"不知道"这一档，所以未声明时是**抛**

任务的措辞是"未声明时报'不知道'而不是猜一个"。但口子的返回类型是 `bool`/`uint`，表达不了"不知道"——
所以模拟侧的形态只能是抛 `NotSupportedException`，消息里点名"用 `world.DeclareXxx(...)` 声明它"。
这是 spec 里"报不可用"那一档的落地：抛出来一眼看得出是场景没声明，猜一个值要人肉比对才发现。

### 10. `MockMemApiIcon.GetJobIconIdByJob` 跟着真实实现给真值（对 3.1 的窄化）

任务说"所有取图/取 id 的成员返回取不到"。职业图标 id 是例外：它就是 `jobId + 62000`
（`MemApiIcon.cs:61`），纯算术，不碰数据表——没有理由在模拟环境下给出与真实实现不同的答案。所以只有
`GetPotionIconId`/`GetActionTexture`/`GetIconTexture`/`TryGetTexture` 报"取不到"。

### 11. `SimulatorWindow` 的 `ReplaceSingleton<TService, TImpl>` 重载被删掉了

替换现在只由 `SimulatorEnvironment.Apply` 做。留着那个泛型重载等于给"绕过两张表手工注册"留了一条路，
而机械核对盯的正是这件事——删掉它，那条路就不存在了。

### 12. `--bard-smoke` 的覆盖面没有变化，但这次它"有账可查"了

每帧链仍然在优先级 3 被既存缺陷（真实 `MemApiAction` 的具体类型仍是 Core 注册的每帧服务）掐断，
所以 `--bard-smoke` 的结论还是止于"初始化 + 渲染 + 十个场景的 setup"（与变更 2 的第 10 条同因）。
**本变更没有修它**，但把它从"文档里的一段警告"变成了**归属表里的一行**：`IMemApiAction` 那一行的
Caveat 写明"接口被世界接走，具体类型仍是活的服务"，另有四个适配器（`MemApiCombat`/`Party`/`Chat`/`Countdown`）
标成"撞墙但今天没有替身"。修它要先解决"把一个具体类型从 Core 的每帧服务注册里摘掉"，那是一次单独的改动。

### 13. 顺带的两处一致性修复

- `docs/architecture.md` 里"模拟器换的 MemApi 是那五个 Mock / `BardScenarioController` 驱动 9 个场景"
  那两句已经与代码不符（前者少了两个、后者场景数早就变成 10），一并改成指向清单与归属表。
- 架构图这次按 `<svg>`/`</svg>` 定边界内联回 HTML（变更 2 记下的那个坑），内联后 `<div>` 计数 53/53、
  `<svg>` 1/1，没有留下尾巴。

### 14. 3.3 的"手动验证爆发药下拉"我没有做——它是结构性成立的，但我没有点过

3.3 要求手动验证"打开宿主设置窗口、展开四种主属性的药水下拉、界面不中断"。**我没有做这一步的人工点击**：
这台机器上无人值守，我没有办法在模拟器窗口里展开一个 ImGui 下拉框。能说的是两条更弱的证据：

1. **结构上它已经不可能走到抛异常那条路了**：`ConfigWindow.DrawPotionIcon` 的第一句是
   `if (iconId <= 0 || _textures.GetIcon(...) is not { } icon) return;`（`ConfigWindow.cs:130-131`），
   而 `MockMemApiIcon.GetPotionIconId` 现在恒返 0——这一条有断言钉着（`MockedIconReportsNothingAvailable`）。
2. **窗口本身的 `Draw()` 是被跑到的**：`--smoke` 渲染第一帧时会调 `SimulatorWindow.DrawConfigWindow()` →
   生产 `ConfigWindow.Draw()`，退出码 0。没被覆盖的只是"下拉展开后那一小块内容"。

**所以 3.3 这一格是"按结构推断 + 断言钉住"而不是"我点过了"**，谁有机会跑一遍交互模式时顺手确认一下即可。

### 15. 一个**既有的**偶发失败：`SteadyStatePublishingDoesNotAllocate` 在整套跑时约 1/5 概率红

**这条必须写下来，不能只报"全绿"。** 第一次 Release 全量跑是 469/469；第二次用 `--no-build` 跑，
`SimulatedCombatWorldTests.SteadyStatePublishingDoesNotAllocate` 报 `Expected: 0, Actual: 736`；
单独跑这条 3/3 通过，之后再整套跑 3/3 通过。所以是**约五分之一概率的偶发**，不是稳定失败。

它的成因与这次的改动无关，但**可能被这次改动放大了**：那条断言是
`Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() 在这 64 帧里的差值)`——它量的是**整个线程**
在这个窗口里的分配量，而 xUnit v3 在这个线程上跑别的测试、tiered JIT 在这个线程上编译别的方法，
都会往这个窗口里记账。**发布路径本身在这个变更里一行没动**（帧来源还是世界的 `Span` 回填，逐条核对过），
新加的 21 条测试让同一线程上的并发放大，撞上窗口的概率跟着变大。

**我没有改那条断言的严格度**：Tests 的 `AGENTS.md` 明说"很多断言是反着写的，删掉测试比写错测试更容易让
门禁失效"，把"稳态零分配"改成"允许一点点"正是那种会让门禁失效的改法。要修的正确方向是让测量不被别的
线程干扰（例如在测量窗口里把这条测试挪到独占的 collection、或者改成断言"每帧增量的最小值是 0"），
那是**一次单独的、需要说明的改动**，不该顺手塞进本变更。谁下次看到它红，按这条排查即可。

### 验证

- `dotnet build AEAssist4.sln -c Release`：**0 错误**（31 条 warning 全部是既有测试文件里的 xUnit 分析器提示，新写/改过的文件 0 条）。
- `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release`：**469 通过 / 0 失败**（阶段 1 基线 448 + 新增 21：环境核对 8 + 对象层与真实适配器 13）。
- `--smoke` 与 `--bard-smoke`：退出码 0。
- benchmark：`frame publisher` 仍为 **0.00 B/frame**（405.13 ns/op，本轮两次采样 405~415，与阶段 1 的 407.41 在噪声内）——窄口子那层间接调用没有带来可测量的变化，也没有分配。
- `openspec validate simulate-dalamud-game-objects --strict`：valid。
- `git diff --stat src/AEAssist4`：本变更只动了 `MemApiTarget.cs` + 新增的 `ITargetFacts.cs`/`MemApiTargetFacts.cs` + 两份 AGENTS.md；`IMemApiTarget.cs` 的 diff **为空**（签名一字未改）。另有三个文件（`MemApiAura.cs`、`MemApiParty.cs`、`IMemApiAura.cs`）是**本变更之前就存在的**未提交改动，与本次无关。

### 补记（由 `harden-frame-update-pipeline` 修正）：`MockTargetFacts` 当时没接上线

**3.2 与 6.1 的 `[x]` 当时不成立。** 那两条说"覆盖回调注册 `MockMemApiIcon`"与"新增 `MockTargetFacts` 作为窄口子的模拟侧"。`MockMemApiIcon` 确实注册了；`MockTargetFacts` **没有**——`SimulatorEnvironment.Apply` 只遍历 `Face`（有 `Provider` 的项）与 `Ledger`（有 `Substitute` 的项），两处都不含 `ITargetFacts`，而 Core 注册的是生产实现 `MemApiTargetFacts`（`[Service(typeof(ITargetFacts))]`）。实测确认：模拟器容器里 `ITargetFacts` 解析成的是 `AEAssist4.Framework.MemApi.MemApiTargetFacts`。

后果：`MemApiTarget` 确实跑了真代码（这一半是对的），但那三处窄口子读的是**生产实现**——`IsOmnidirectional` 撞 `MockDataManager.GetExcelSheet` 抛 `NotImplementedException`、`CanUseActionOn` 拿 `Address == 0` 去调 `ActionManager.CanUseActionOnTarget`。也就是说 Req5.1「读不到的读数报读不到」在模拟器里不成立：报出来的是数据管理器抛异常（会被帧级 catch 吞掉），而不是 `MockTargetFacts` 那句能指点下一步的 `NotSupportedException`。今天没炸只因为没有仓库内调用方调 `HasPositional`/`CanUseActionOn`。

**机械核对为什么没抓到**：`SimulatorEnvironmentTests.RegisteredServiceTypes()` 当时按 `IMemApi` 前缀过滤（外加 `ICombatFrameSnapshotSource`/`IClock` 两个特例），而 `ITargetFacts` 一条都不占——它恰好掉在视野外。这是**核对口径**的问题，不是漏写一条断言的问题：过滤条件只要是白名单/前缀，新接口就会继续掉出去。修法是比对容器里的**全部**注册项（那个辅助方法建的是空集合 + `Apply`，本来就全都出自表里），已由 `harden-frame-update-pipeline` 落地，并同时把 `ITargetFacts → MockTargetFacts` 收进新的 `Ports` 表。

**留一句话给下一个人**：`RunsRealAfterNarrowPort` 这个归属成立的前提是**口子有模拟侧实现并且真的接上了**。归属表说"三处读取由 `ITargetFacts` 回答"——那句话在 `Ports` 表出现之前只是意图。
