# 把全部战斗职业的量谱接进帧

## Why

**这是上一轮盘点里唯一"不做就有职业根本不能用"的缺口。** `JobGaugeKind` 里 22 个职业名早就占好了（`CombatFrame/JobGauge/JobGaugeKind.cs`），`JobGaugePayload` 上却只有诗人那一个槽位真的被填；其余职业 `TryReadGauge` 直接返回 false，帧上 `JobGauge` 恒为 null。结果是舞者/武僧/龙骑/黑魔这些职业的循环**整个写不出来**——Wotou 需求文档把它列在 P0（`docs/wotou-acr-requirements.md:62` 的"职业量谱"），并在 §11.2 点名舞者（`:452`，`JobApi_Dancer` 的 `IsDancing` / `CompleteSteps` / `NextStep` / `Esprit` / `FourFoldFeathers`）。

**宿主手里其实早就有这 20 份数据，只是一条线没接。** `Framework/MemApiInterface/GaugeData.cs` 有 20 个量谱 `readonly record struct`，`Framework/MemApi/MemApiJobGauge.cs` 有 20 个属性一条条从 Dalamud `IJobGauges` 读出来——**全仓零消费者**（只有 `[Service]` 注册和两份 AGENTS.md 提到它）。它们写在契约还没有这些类型的时候；现在契约要的正是同一批事实，两层之间已经漂移：`BardGaugeData` 给的是 `LastSong` + `CodaCount`，契约给的是三个 Coda 槽。

**还有三处"看得见但拿不到"。**

1. `GaugeData` 里 `MonkGaugeData.BeastChakra[]` 与 `AstrologianGaugeData.DrawnCards[]` 是数组。直接接进每帧采样就是**每帧两次堆分配**，与"发布路径零分配"直接冲突；必须按 `BardGauge` 把 `Coda[]` 摊成 `Coda1/2/3` 的同一个先例，摊成定长槽。
2. 15 个字段带 Dalamud 枚举（`BeastChakra` / `Nadi` / `Kaeshi` / `DreadCombo` / `SerpentCombo` / `DismissedFairy` / `CardType` / `DrawType` / `CanvasFlags` / `CreatureFlags` / `Sen` / `DeliriumStep` / `SummonPet` / `PetGlam` / `SummonAttunement`）。契约不引用 Dalamud，必须镜像成契约枚举；镜像时还要给游戏侧没有 0 值的枚举补 `None = 0` 哨兵——`MNKGauge.Nadi` 只有 `Lunar = 1` / `Solar = 2`，`default` 的 0 不是合法成员，直接照搬会让"没有命轮"变成一个 `Enum.IsDefined` 不认的值。
3. 老适配器漏了 Dalamud 已经给出来的字段：`DRKGauge.DeliriumComboStep`、`RPRGauge.EnshroudedTimeRemaining`、`MCHGauge.LastSummonBatteryPower`、`PCTGauge.CanvasFlags`/`CreatureFlags`，以及 `SMNGauge` 整套召唤物/属性就绪布尔与 `AttunementType`。**召唤师在老版本里要靠裸结构体指针才读得到这些**（`G:\Work\AEAssist\AEAssist\API\JobApi\JobApi_Summoner.cs` 里手写了 `[StructLayout(LayoutKind.Explicit, Size = 0x10)] struct SummonerGauge` 自己抠偏移）；现在的 Dalamud 已经原生暴露，不用再抠内存。

**老版本的做法（参考，不照抄）。** `G:\Work\AEAssist\AEAssist\API\JobApi\JobApi_<职业>.cs`，一职业一个类、`[Autofac]` 注册，谁用谁 `Core.Resolve<JobApi_Xxx>()`；**没有中心分发，也没有"我是哪个职业"的判定**（ACR 自己知道自己是什么职业，直接点名具体类型）。本仓的契约是值类型、一帧只发布一个职业的量谱，所以组织方式必须不同：**宿主按当前职业分发、一次装成一个闭合载荷**。字段本身沿用老版本那批（那批就是按"循环真的要用什么"挑的）+ Dalamud 新增项。

## What Changes

**A. 契约：20 个职业量谱（纯加法）**

- `CombatFrame/JobGauge/` 下按 `BardGauge.cs` 的先例**一职业一个文件**：20 个 `readonly record struct` + 15 个镜像枚举。数组摊平成定长槽（`BeastChakra1/2/3`、`Card1/2/3`）。枚举带 `[Flags]` 的照带（`SamuraiSen` / `PictomancerCanvasFlags` / `PictomancerCreatureFlags`）。
- `JobGaugePayload` 加 20 个**具名 `init` 属性**（一职业一个可空槽），**主构造器一个字不动**。旧 ACR 编译产物不受影响：它引用不到不存在的成员，`Bard` 还是原来那个位置参数（第 18 条）。
- `BardGauge` 补 `LastSong`（宿主本来就在读，老版本也暴露），同样走具名 `init` 属性而非位置参数。
- `SchemaVersion` 保持 `1`：加槽位不改已有槽位的结构语义，旧宿主给新槽位 null，ACR 按"缺事实即规则不适用"处理。`ValidGauge` 里那条 `SchemaVersion == 1` 不动。

**B. 宿主：把 20 份数据接进帧**

- `IMemApiJobGauge` 的 20 个属性改成**直接返回契约量谱类型**，`GaugeData.cs` 整个删掉。同一批事实不再有两份定义——这是本次最大的一处减法，顺带消掉两处每帧数组分配。`MemApiJobGauge` 在 Dalamud 边界做枚举镜像与数组摊平，并补齐上面列的那些漏掉的字段。
- 新增 `JobGaugeMapping.TryBuild(JobId, IMemApiJobGauge, out JobGaugePayload)`：按职业分发的**纯函数**。抽出来是因为它是本次唯一带分支的新逻辑，纯函数才能在测试里用假 `IMemApiJobGauge` 把 22 条路径全走一遍。`MemApiCombatFrameSnapshotSource.TryReadGauge` 缩成几行调用它。
- `CombatFramePublisher.ValidGauge` 补每个职业的判定，但**只判"MUST 能判对"的东西**：`SchemaVersion`、`Enum.IsDefined(Kind)`、以及"`Kind` 对应的那个槽位非空"。**不发明数值上界**——判定失败是整帧跳过（不是降级），编错的界会让该职业的玩家一帧都发布不出去，而收益只有一个今天并不存在的撕裂读检测。

**C. 派生量进 helper**

`FrameQuery` 补 `CodaCount` / `SenCount` / `BeastChakraCount`：都是从帧内已有事实数出来的量，不占 ABI 字段（第 19 条）。时间轴里手写的那份 `CodaCount` 推导改成复用同一个 helper，同一个量不再有两种算法。

**D. 帧大小：一个要说清的代价**

`JobGaugePayload` 从 40 字节变成 **440 字节**（`Unsafe.SizeOf` 实测），`CombatFrame` 832 → **1232**。代价是真的：每次发布、每次回调视图刷新都多拷约 400 字节。但**当前没有既安全又更小的写法**——帧是值类型、一帧只发布一个职业的量谱、契约又必须闭合：

- 手工写 `[StructLayout(LayoutKind.Explicit)]` 重叠联合体能把它压回 ~72 字节，代价是"读错职业的槽位拿到另一个职业的位模式"从不可能变成可能，而且要在 Contracts 里引入 `unsafe`。
- 拆成"基础字段 + 扩展块"只是把 440 摊到别处，没有净收益。

本次付这 400 字节，并加一条**帧大小上界测试**（1280 字节）把这个决定钉在明处：以后再加字段会红，得有人明确抬预算。实测数值写进 `docs/combat-routine-capacity-and-overflow.md`。

## 明确不做（都记了理由）

- **青魔法师量谱**：游戏没有青魔的量谱分区——Dalamud 没有 `BLUGauge`，`FFXIVClientStructs.FFXIV.Client.Game.Gauge` 命名空间里也没有对应结构；老版本读的是 `ActionManager` 的青魔技能槽（`JobApi_BlueMage.cs`），那是另一件事。`JobGaugeKind.BlueMage` 保持永久 `Unavailable` 并在契约注释里写明原因。
- **时间轴量谱条件泛化**：`bardGauge` 是诗人专用条件类型。把 20 个职业都做成 timeline fact 是另一个面（条件 AST + JSON 格式 + 文档 + 校验），等真的有时间轴需要非诗人量谱条件时再开。
- **模拟器的非诗人量谱场景**：模拟器的量谱来源按 rotation 场景给（`BardScenarioController` 整体替换 `ICombatFrameSnapshotSource`），没有非诗人 rotation 就没有能观察它的场景。Wotou 需求里那条"Simulator 能构造确定性的 BRD/DNC gauge 场景"（`:472`）要等第一个非诗人 rotation 落地时一并做。
- **Dalamud 没暴露的字段**：`PLDGauge` 只给 `OathGauge`（游戏结构里还有 `ConfiteorComboStep` / `ConfiteorComboTimer`）、`GNBGauge.MaxTimerDuration` 来源没标单位、`DNCGauge.Steps` 在 Dalamud 声明成 `uint[]` 而 FFXIVClientStructs 里 `_danceSteps` 只占 4 字节（口径对不上，不猜）。宿主只读 Dalamud，读不到就是读不到，不为了凑字段去抠裸结构体。这三项列进"今天拿不到的"表。

## Impact

- **契约**（`AEAssist4.CombatRoutine.Contracts`）：`CombatFrame/JobGauge/` 加 20 个量谱类型 + 15 个镜像枚举，`BardGauge` 加一个 `init` 属性，`JobGaugePayload` 加 20 个 `init` 属性，`FrameQuery` 加 3 个 helper。ABI 13.1 → **13.2**（加法走 minor）。
- **宿主**：`IMemApiJobGauge` 换返回类型、`GaugeData.cs` 删除、`MemApiJobGauge` 重写映射、新增 `JobGaugeMapping`、`MemApiCombatFrameSnapshotSource.TryReadGauge` 改走分发、`CombatFramePublisher.ValidGauge` 补每职业判定。
- **时间轴**：`TimelineConditionEvaluator.GaugeFact` 的 `CodaCount` 改用 `FrameQuery.CodaCount`（行为不变）。
- **测试**：新增 `JobGaugeMappingTests`（22 条路径 + 未支持职业 + 枚举镜像 + 数组摊平）、`JobGaugePayloadSurfaceTests`（每个 `JobGaugeKind` 都有对应槽位、青魔例外有据）、`CombatFrame` 大小上界；`ContractsSurface.txt` 重新生成；`AbiVersionTests` / `ContractsAbiPhaseOneTests` 的 minor 同步。
- **文档**：`Contracts/AGENTS.md`（`JobGauge/` 那条从"只有诗人"改成 20 个）、`MemApiInterface/AGENTS.md`（`GaugeData.cs` 条目删除并说明改由契约类型承担）、`MemApi/AGENTS.md`（两行适配器说明）、`Targeting/AGENTS.md`（"量谱是按职业逐个开的口子"那条）、`docs/combat-routine-package-authoring.md`（"帧能给你什么"加量谱一节，"今天拿不到的"去掉量谱那一行）、`docs/combat-routine-capacity-and-overflow.md`（帧大小实测）。
