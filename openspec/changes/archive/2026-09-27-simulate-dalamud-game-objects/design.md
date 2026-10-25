## Context

阶段 0/1 之后：模拟环境有一个持有全部可变状态的世界、一个虚拟时钟、一套会随时间演化的动作机制。真实适配器里仍然只有 `MemApiAura` 是被世界驱动的（它读的 `ICondition` 由世界供给）。

本变更的输入是一次逐适配器的分类调查。改造前 14 个适配器里真正在跑生产代码的只有 `MemApiAura` 一个，**能接回真实的（含开窄口子之后的）另有三个**：

| 归属 | 适配器 | 差什么 |
|---|---|---|
| 已跑真代码 | `MemApiAura` | 无 |
| 补齐后可跑真代码 | `MemApiClient` | 对象层（`MemApiClient.cs:39-41` 的 `IsDead`/`HasTarget` 要读 `IObjectTable.LocalPlayer` 的 `CurrentHp`/`TargetObject`） |
| 补齐后可跑真代码 | `MemApiTextures` / `MemApiTexture` | 纹理服务的假实现补齐（`MockTextureProvider.cs:49` 的 `GetWrapOrEmpty` 抛） |
| **开 3 个窄口子后可跑真代码** | `MemApiTarget` | 对象层 + 3 处撞墙成员（`:158-176`）｜其余 16 个成员含全部身位几何 |
| 撞 Lumina 表 | `MemApiData`、`MemApiIcon`、`MemApiCombat`/`Duty`/`Party` 的表查询 | 物理墙 |
| 撞 sealed 量谱类型 | `MemApiJobGauge` | 物理墙 |
| 撞内存 | `MemApiAction`、`MemApiCountdown`、`MemApiCombat`/`Party`/`Target`/`Chat`/`Duty` 的内存分支 | 物理墙 |

同时存在一条自相矛盾（世界有实体 / 对象表恒空）与两处未处理的活雷（`IMemApiIcon` 抛在爆发药下拉上、`IMemApiJobGauge` 一被读就抛）。

## Goals / Non-Goals

**Goals:**

- "换一个环境必须提供什么"有唯一出处，且与模拟器的替换清单机械一致。
- 每个适配器在模拟环境下的归属有判据、有账目、不靠记忆。
- 消除"世界有实体、对象表为空"这个自相矛盾。
- 把能跑真代码的适配器接回来，删掉对应的平行实现——目标是 3 个（`MemApiClient`、`MemApiTextures`、`MemApiTarget`），外加已经在跑的 `MemApiAura`。

**Non-Goals:**

- 不翻三面墙。特别是**不做假 FFXIVClientStructs 内存**（给游戏结构体分配一份镜像让真实适配器照读）：那等于自己重写一遍游戏，struct 布局还跟着客户端版本走，而收益不如把同样的力气投进世界模型或录制回放。
- 不动 `IMemApiAction`/`IMemApiCountdown` 这些撞内存的接口——它们在模拟下永远整体替换。
- 不改线上路径的任何行为。
- 不做录制回放（阶段 3，见 proposal 的 Future 一节）。

## Decisions

### 1. 判据是"每一处读是不是服务 + 标量"，不是"签名里有没有游戏对象"

**选择**：判断一个适配器能否跑真代码，看它**怎么读世界**；只要有一处读落在内存、Lumina 表、或 Dalamud 不可构造的 sealed 类型上，就整体替换。

**为什么不按签名判**：`IMemApiParty` 的成员签名全是 `IBattleChara`，`IMemApiClient` 的签名全是纯值——但前者其实有一半成员只是几何计算，后者反而要读 `IObjectTable`。签名说明的是"调用方拿到什么"，判据要回答的是"实现要不要碰内存"，两者没有对应关系。

**为什么不按"能不能构造"判**：`MockMemApiTarget` 今天给所有几何方法返回常量（`MockMemApiTarget.cs:21-40`），看起来"能跑"，实际上是它把参数全忽略了。忽略参数实现出来的东西不叫"能跑真代码"，叫"另一个假的"。

### 2. 先做清单，再做对象层

**选择**：任务按"清单与补雷"（零风险，纯文档 + 两个 stub）→"对象层与接回"（中风险）排序。

**理由**：前者本身就把目标 3 的"逐步"变成有据可依，且它不依赖任何新代码。如果对象层的成本估算被推翻，本变更可以只落前者，把后者拆成单独一条 change——**这是留给这条 change 的退出条件**，写在任务里。

### 3. 假游戏对象是世界实体的门面，不缓存状态

**选择**：`WorldBattleChara`/`WorldGameObject`/`WorldCharacter`（名字以落地为准）持有 `(世界, objectId)` 一对，每个成员现从世界的实体记录读出来。**不缓存任何字段的副本。**

**理由**：缓存会立刻造出第二个状态源，而"同一批事实只有一个出处"正是这套模拟的立身之本。而且实体记录本身是固定容量数组里的一格，读它比读一个缓存的字段不会更贵多少。

**代价**：`IBattleChara` 一族的成员面很大（`IGameObject` + `ICharacter` + `IBattleChara` 三层），一次要实现完。好在漏成员是**编译期错误**，不会漏到运行期。这些接口随 Dalamud 版本变，`test/AEAssist4.Simulator/AGENTS.md:98`（改造前的位置；本变更把它搬进了 `DalamudMock/AGENTS.md` 的"容易踩的坑"）已经定了应对方式：逐个补齐成员，不用 `dynamic`、反射或空基类绕过。

### 4. 对象层值得做，理由不止"解锁 MemApiClient"

**收益一（当下最实在）**：消掉自相矛盾。模拟环境里的对象表今天对世界一无所知，任何将来读它的代码都会被喂一个假的事实。

**收益二**：`MemApiClient` 接回真实实现，删掉一条平行实现。它的 5 个成员里 `IsDead`/`HasTarget` 正是要对象层的两个。

**收益三（往后）**：对象层是"用 Dalamud 的形状问世界"这件事的地基。录制回放（阶段 3）本身不需要它，但任何将来"想再往回接一个适配器"的尝试都要先有它。

### 5. 只差少数几处读取时，开窄口子而不是再写一份平行实现

**选择**：`IMemApiTarget` 的 3 个撞墙成员（`CanUseActionOn`/`ShieldPercent`/`HasPositional`，`MemApiTarget.cs:158-176`）抽成只返回标量的口子，`MemApiTarget` 整体跑真代码，`MockMemApiTarget` 删掉。

**理由**：`MemApiTarget` 的 16 个非撞墙成员里有全部身位几何（`FrontPosition`/`BehindPosition`/`SidePosition`/`ClosestAttackPosition`/`FlankPosition`，`:53-115`）——那是 ACR 真依赖的逻辑。整体替换意味着这 16 个成员在模拟环境里永远是另一份实现，而今天那份实现给几何方法返回常量（`MockMemApiTarget.cs:21-40`），把"算了"伪造成了一个值。开 3 个标量口子的代价（一层间接调用）换 16 个成员的真实实现，是划算的。

**口子的边界**：只装该环境特有的原始事实，用标量或纯值表达。判定逻辑——尤其几何——留在适配器里。模拟侧回答"这个 BaseId 是不是全方位"，不回答"这个目标有没有身位"。

**为什么同样的事在 `MemApiAction` 上不做**：它有 24 处 `ActionManager.*` 调用，且读的是 `RecastDetail*` 这类指针（`:99-102`、`:139-145`）。抽成标量口子等于把最烫手、最跟着客户端版本走的生产代码重写成另一种形状，而它的模拟侧本来就已经有（而且必须有）一份独立的复唱实现——开这个口子不会消掉任何重复，只会多一层间接。**这条记在这里，是为了让下一个人不必重新推一遍。**

**为什么这仍然算"一次需要说明的决定"**：它给生产路径加了一层间接调用，而这些调用发生在每帧每实体的路径上（`ShieldPercent` 由 `MemApiCombatFrameSnapshotSource.ToSnapshot` 对每个实体调一次，`:384`）。不是分配、不影响 `0.00 B/frame`，但基准要复查一次。

### 6. 模拟实现只有两种合法形态：报不可用，或形状正确的空值

**选择**：撞墙的接口在模拟下的实现，要么报不可用（读不到、失败），要么给一个形状正确、语义诚实的空值（图标 id 返回 0、纹理返回 null、对象表返回空表），让调用方走既有的降级分支。

**理由**：`MemApiInterface/AGENTS.md` 约定 7 已经定了"不要用乐观值伪装可用"。今天 `MockMemApiTextures` 返回 null 让 UI 优雅降级是对的；`MockMemApiData` 抛异常也是对的（它没法说"我没有游戏数据表"）；而 `MockMemApiTarget` 给几何方法返回常量是**不对**的——它伪装了"能算"。所以补 `MockMemApiIcon` 时返回 0 而不是随便一个 id，正是这条的落地。

## Risks / Trade-offs

- **假 `IBattleChara` 一族的成员面可能远超预期**。这是本变更唯一可能失控的地方。缓解：第一件事就是先写出最小的一个 fake 并让它编译通过，用编译错误的数量校准成本；如果远超预期，走第 2 条决定里的退出条件。
- **删掉 `MockMemApiClient` 之后，业务路径第一次真的走 `MemApiClient`**。以前被 Mock 掩盖的差异会浮出来（例如 `ToJobId` 对未知职业返回 null 的路径）。这是本变更想要的效果，但要有心理准备并逐条判断是"暴露了真问题"还是"模拟没配齐"。
- **`IObjectTable` 的语义容易被做浅**。真实的对象表有 `SearchById`、`SearchByEntityId`、索引器、按 `ObjectKind` 分类的枚举（`PlayerObjects`/`CharacterManagerObjects`/……）。只做 `LocalPlayer` 会让 `MemApiClient` 跑起来，但下一个读者会踩空。缓解：把"今天实现了哪些、哪些还是空"写进 `DalamudMock/AGENTS.md` 的表里，不留给下一个人猜。
- **对象层引入 Dalamud 引用之后，`AEAssist4.Simulation` 不再是 Dalamud-free 的**。这是不可避免的（要假的对象就有 Dalamud 的类型），但要在该工程的 `AGENTS.md` 里改掉那条本地约定，并说明"引用 Dalamud 只为实现它的接口，不读它的实现"。
