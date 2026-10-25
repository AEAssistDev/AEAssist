# 设计：把全部战斗职业的量谱接进帧

## 背景事实（都是查过的，不是推测）

**契约现状**：`JobGaugePayload` 是 `readonly record struct (JobGaugeKind Kind, int SchemaVersion, BardGauge? Bard)`，40 字节；`BardGauge` 24 字节（`BardSong` + `long` + 4 个 `byte`）。`JobGaugeKind` 22 个成员按声明序取值 0..21，`Bard` 恰好是 14——数值与 `JobId`（ClassJob RowId）无关，契约注释里已经写明。

**帧的路由**：`MemApiCombatFrameSnapshotSource.TryReadGauge` → `CombatFramePublisher` 第 145-151 行调用并按 `ValidGauge`（`:223`）判定 → 第 166-182 行作为第 7 个参数构造 `CombatFrame` → `FrameView.Update`（`Scheduling/FrameView.cs:45`）把它拷进复用视图。`ValidGauge` 失败是 **`Skip(... SkippedInvalidGauge)`：整帧不发布、回调不执行**，不是降级成 null。

**宿主已有的存货**：`MemApiJobGauge`（20 个属性，读 Dalamud `IJobGauges`）+ `GaugeData.cs`（20 个 DTO）**全仓零消费者**。

**数据源口径**：`IJobGauges.Get<T>()` 是 Dalamud 公共 API；老版本用 ECommons 的 `Svc.Gauges`（同一个东西），另外两处抠了裸指针（SMN 自己写结构体、PCT 引 ClientStructs）。本次一律只走 Dalamud。

**尺寸实测**（`Unsafe.SizeOf`，探针项目跑出来的，不是估算）：加之前 `CombatFrame` 832、`JobGaugePayload` 40、`BardGauge?` 32、`EntitySnapshot` 152、`PartyMemberSnapshot` 136；按本设计加满 20 个职业之后 `CombatFrame` 1232、`JobGaugePayload` 440。

---

## Decision 1：分发在宿主，一帧一个职业的闭合载荷

老版本没有分发：一职业一个 `JobApi_Xxx` 类，谁用谁 `Core.Resolve<JobApi_Xxx>()`，ACR 自己知道自己是什么职业。本仓不能照抄，因为契约是**值类型**、帧每帧只发布一份量谱载荷——如果契约按老版本那样"一职业一个可查询入口"，要么给帧加 20 个字段，要么让作者持有宿主对象（违反"契约只放纯值"）。

所以：**宿主读当前职业 → 只取那一个职业的量谱 → 装成一个 `JobGaugePayload`**。`JobGaugeKind` 是载荷的判别式，ACR 用 `frame.JobGauge?.Dancer is { } gauge` 模式读。

代价是宿主每帧要知道"我是哪个职业"。`MemApiCombatFrameSnapshotSource` 已经有 `ToJobId(player.ClassJob.RowId)`（`:421`），不用新增。

## Decision 2：加职业用**具名 `init` 属性**，不用位置参数

`JobGaugePayload` 的主构造器是 `(Kind, SchemaVersion, Bard)`。给它追加 `DancerGauge? Dancer` 这样的**位置参数**会同时改掉构造函数 arity 与生成的 `Deconstruct` 签名——只要某个旧 ACR 包 `new` 过或解构过 `JobGaugePayload`，它就在加载期炸成整目录 `PrepareFailed`（`Contracts/AGENTS.md` 第 18 条，`ContractsSurfaceTests` 钉住）。

所以 20 个新槽位全部写成体属性：

```csharp
public readonly record struct JobGaugePayload(
    JobGaugeKind Kind,
    int SchemaVersion,
    BardGauge? Bard)
{
    // 新增职业走这里：具名 init，不进主构造器。
    public PaladinGauge? Paladin { get; init; }
    // …另 19 个
}
```

**为什么不用 `[StructLayout(LayoutKind.Explicit)]` 手工重叠联合体**（能把载荷压回 ~72 字节）：那会让"`Kind` 是舞者时读 `payload.Paladin`"从**不可能**变成**返回另一个职业的位模式**，还要在 Contracts 里引入 `unsafe`。契约的整个价值就是"类型上不可能拿错"，为了 400 字节放弃它不划算。契约第 13 条（形状是类型不是枚举 + 一串标量）反对的是同一类取舍。

**代价照实记账**：`JobGaugePayload` 40 → 440 字节，`CombatFrame` 832 → 1232（+48%）。这个量在每帧发布与每次回调视图刷新时各拷一次。它不产生分配（`frame publisher` 档实测仍是 0.00 B/frame），但要有一条**帧大小上界测试**把它钉在明处：以后任何一次"顺手加个字段"都会红，必须有人明确抬预算。预算（1280 字节）写在测试里并附来源。

## Decision 3：`SchemaVersion` 保持 `1`

`SchemaVersion` 回答的是"这个载荷的结构契约是哪一版"。本次是**纯加法**：已有槽位的结构语义没变，旧宿主遇到新职业槽位给 `null`，旧 ACR 遇到新宿主的多余槽位自然忽略。所以版本不动，`ValidGauge` 里那条 `SchemaVersion == 1` 也不动（`Targeting/AGENTS.md` 已经警告过"加新职业时别去动这个版本号的含义"）。

真正需要升版本的情形只有"某个职业的槽位结构发生破坏性变化"——而那是第 15 条禁止的，本仓的加法纪律已经把它堵死。也就是说：**在这套加法纪律下这个版本号永远不需要动**。这一点写进契约注释，免得后人以为它是死字段。

## Decision 4：删掉 `GaugeData.cs`，`IMemApiJobGauge` 直接返回契约量谱类型

`GaugeData.cs` 的 20 个 DTO 和契约要的形状是同一批事实，而且**已经漂移**：`BardGaugeData` 给 `Song LastSong` + `int CodaCount`，契约 `BardGauge` 给三个 `BardCoda` 槽。留着它就等于每次加字段要改三处（契约类型、宿主 DTO、映射），并且永远有人只改两处。

依赖方向没问题：`MemApiInterface/AGENTS.md` 约定 3 已经允许接口引用 Core 侧纯值，而 `IMemApiClient.CurrentJob` 返回的 `JobId` **本身就是契约类型**（`Identity/JobId.cs`）——先例早就存在。`MemApiInterface` 仍然只有声明、没有 Dalamud 调用，约定 2 不受影响。

顺带解决的两件事：
- `MonkGaugeData.BeastChakra[]` 与 `AstrologianGaugeData.DrawnCards[]` 是数组，接进每帧路径就是每帧两次堆分配。换成摊平的定长槽后分配没了。
- 老适配器漏掉的字段（`DeliriumComboStep` / `EnshroudedTimeRemaining` / `LastSummonBatteryPower` / `CanvasFlags` / `CreatureFlags` / SMN 的整套就绪布尔与 `AttunementType`）一次补齐。

## Decision 5：枚举镜像的规则

契约不引用 Dalamud，所以 15 个游戏枚举要镜像成契约枚举。三条规则：

1. **值照抄游戏侧**（用反射从 `Dalamud.Game.ClientState.JobGauge.Enums` 读出来的实际值已经逐一核对过），这样镜像关系是可验证的、不必逐成员手写映射。
2. **游戏侧没有 0 值的，补 `None = 0` 哨兵**。`Nadi` 只有 `Lunar = 1` / `Solar = 2`；`Kaeshi` 从 `Higanbana = 1` 起；`DreadCombo` / `SerpentCombo` / `DismissedFairy`（`Eos = 6` / `Selene = 7`）同理。"没有"这件事必须有合法表示，否则 `default` 会变成一个 `Enum.IsDefined` 不认的值，而 `ValidGauge` 正是用 `Enum.IsDefined` 判的。契约里 `BardCoda` 早就是这么做的。
3. **映不认识的值退化成 `None`，不让整帧失败**。宿主侧映射写成 `Map*` 纯函数、`else → None`——这是 `MapSong` / `MapCoda`（`MemApiCombatFrameSnapshotSource.cs:417-418`）已有的先例。理由是不对称：游戏加了新枚举值而契约还没跟上时，退化成 `None` 会让某条规则判断偏保守，而"整个职业一帧都发布不出去"是循环完全停摆。`ValidGauge` 里的 `Enum.IsDefined` 因此不会因为游戏更新而误伤，它只是映射层的回归网。

## Decision 6：合法性判定只判能判对的东西，不发明数值上界

`ValidGauge` 的失败方向是**整帧不发布**。对诗人它现在判 `Repertoire <= 3` / `SoulVoice <= 100`——这两个上界对着游戏是确定的。给 20 个职业各编一套上界（`Kazematoi <= 4`？`Feathers <= 4`？`RattlingCoilStacks <= 3`？）是把内容知识写成代码，而且**编错一个上界 = 那个职业的玩家一帧都收不到**，收益却只有一个今天并不存在的撕裂读检测（宿主侧 `SnapshotGeneration` 恒 0，真正的撕裂检测走 generation，不走字段范围）。

所以新的判定只做三件确定能判对的事：

1. `SchemaVersion == 1`；
2. `Enum.IsDefined(value.Kind)`；
3. `Kind` 对应的那个槽位非空，**且有且只有这一个槽位非空**——前半条抓映射层"忘了填槽"，后半条抓"拿别的职业的数据充数"。两条都是构造上永远不该触发、只在该出缺陷时才亮的网。

诗人原有的两条上界保留（它们已经发布过、没有误伤记录），但**不为新职业扩写**。这个取舍写进 `CombatFramePublisher.ValidGauge` 的注释：谁要加上界，先想清楚编错的代价是"该职业整个不能玩"。

## Decision 7：数组摊平成定长槽；`Steps` 与另两项明确不收录

摊平的先例是 `BardGauge`：Dalamud 的 `BRDGauge.Coda` 是 `Song[]`，契约固定成 `Coda1/2/3`。同样处理：

- `MNKGauge.BeastChakra[]` → `BeastChakra1/2/3`。槽数对着游戏结构（`FFXIVClientStructs` 里 `BeastChakra1/2/3` 三个字节字段 + 一个计数），不是猜的。
- `ASTGauge.DrawnCards[]` → `Card1/2/3`，映射时按 `Length` 取前三个、不足补 `None`。宿主侧带边界检查，所以来源数组真实长度是多少都不会越界。
- `BRDGauge.Coda[]` 已有三个槽，不动。

**明确不收录**（都写在"今天拿不到的"表里，理由是同一个：不为了凑字段去抠裸结构体或猜口径）：

- `DNCGauge.Steps`：Dalamud 声明成 `uint[]`，而 FFXIVClientStructs 里 `_danceSteps` 在偏移 0x0A 只占 4 字节、结构总长 0x10——口径对不上。舞者循环真正要的是 `IsDancing` / `CompletedSteps` / `NextStep` / `Esprit` / `Feathers`（老版本与 Wotou 需求文档都只要这五个），先给这五个。
- `GNBGauge.MaxTimerDuration`：来源没标注单位，契约约定 9 要求所有时间带 `Ms` 后缀且量纲明确，写不出来就不写。
- `PLDGauge` 的 Confiteor 连击：Dalamud 只暴露 `OathGauge`，游戏结构里那两个字段它没给。宿主只读 Dalamud。

## Decision 8：纯函数分发，宿主侧可测

`JobGaugeMapping.TryBuild(JobId job, IMemApiJobGauge source, out JobGaugePayload payload)` 是个静态纯函数，入参只有两个接口。理由：本仓的 mock 层在 `ICombatFrameSnapshotSource` 这一层，真实采样器 `MemApiCombatFrameSnapshotSource` 依赖 `IObjectTable` / `IJobGauges` 等 Dalamud 接口，**在测试工程里构造不出来**（上一轮已经踩过：`5.1` 那条"采样器填值测试"因此做不了）。把 22 条分发改成纯函数之后，"每个职业都装得出合法载荷""青魔/基础职业返回 false""枚举镜像与摊平正确"这几件事全部可以用假 `IMemApiJobGauge` 覆盖，不需要 Dalamud。

`MemApiCombatFrameSnapshotSource.TryReadGauge` 因此收缩成：取 `LocalPlayer` → `ToJobId` → 调 `TryBuild`。

**异常在 `TryBuild` 内部吞掉、返回 false**，不上抛：发布器遇到异常是整帧跳过，那会把别的分区一起丢掉，而"这一项读不到"本来就不该影响整帧（这正是"量谱缺失 ≠ 帧不可信"那条规则的落点）。放在函数内部还顺带让它可测——测试里那个抛错的假来源就是照着这条写的。

`Src/AEAssist4/Modules/CombatRoutine/Targeting/AGENTS.md` 里那条"量谱是按职业逐个开的口子"要跟着改——它描述的正是本次要消掉的状态。
