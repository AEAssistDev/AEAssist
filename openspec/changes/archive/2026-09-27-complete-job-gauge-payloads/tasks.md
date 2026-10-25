> 落地顺序即依赖顺序。每步结束都应能单独编译通过。契约面改动全部是加法（新类型、新枚举、新具名 `init` 属性、新静态方法），ABI 走 minor 13.1 → 13.2。
>
> **本轮已全部落地**：`dotnet build AEAssist4.sln -c Release` 0 错误；`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` **429 通过 / 0 失败**（此前 414，本次 +15）；`--bard-smoke` exit=0；benchmark `frame publisher` 仍 0.00 B/frame、其余档与基线一致；`openspec validate --strict` 通过。与计划有出入的地方记在文末。

## 1. 契约：镜像枚举与量谱类型

源数据是反射读出来的 Dalamud 与 FFXIVClientStructs 实际取值（不是抄文档），逐条记在这里以便复核。

- [x] 1.1 `MonkGauge.cs`：`MonkBeastChakra : byte { None = 0, OpoOpo = 1, Raptor = 2, Coeurl = 3 }`（源 `BeastChakra`，已有 `None`）；`MonkNadi : byte { None = 0, Lunar = 1, Solar = 2 }`（源 `Nadi` **没有** 0 值，补哨兵）；`MonkGauge(byte Chakra, MonkBeastChakra BeastChakra1/2/3, MonkNadi Nadi, int OpoOpoFury, int RaptorFury, int CoeurlFury, long BlitzRemainingMs)`。
- [x] 1.2 `DarkKnightGauge.cs`：`DarkKnightDeliriumStep : byte { ScarletDelirium = 0, Comeuppance = 1, Torcleaver = 2 }`（源 `DeliriumStep`，**值照抄**：0 在游戏侧同时是"第一步"与"未进入连击"，契约只做镜像、不做解释，注释写明）；`DarkKnightGauge(byte Blood, bool HasDarkArts, long DarksideRemainingMs, long ShadowRemainingMs, DarkKnightDeliriumStep DeliriumStep)`。
- [x] 1.3 `SamuraiGauge.cs`：`SamuraiSen : byte`（`[Flags]`，`None = 0, Setsu = 1, Getsu = 2, Ka = 4`，源 `Sen`）；`SamuraiKaeshi : byte { None = 0, Higanbana = 1, Goken = 2, Setsugekka = 3, Namikiri = 4 }`（源从 1 起，补哨兵）；`SamuraiGauge(byte Kenki, byte MeditationStacks, SamuraiSen Sen, SamuraiKaeshi Kaeshi)`——印用标志位而不是三个布尔。
- [x] 1.4 `ViperGauge.cs`：`ViperDreadCombo`（源 `DreadCombo`，1..6，补 `None = 0`）、`ViperSerpentCombo`（源 `SerpentCombo`，1..6，补 `None = 0`）；`ViperGauge(byte RattlingCoilStacks, byte SerpentOffering, byte AnguineTribute, ViperDreadCombo DreadCombo, ViperSerpentCombo SerpentCombo)`。
- [x] 1.5 `SummonerGauge.cs`：`SummonerPet : byte { None = 0, Carbuncle = 23 }`（源 `SummonPet`）、`SummonerPetGlam : byte`（源 `PetGlam`，0..7）、`SummonerAttunement : byte { None = 0, Ifrit = 1, Titan = 2, Garuda = 3 }`（源 `SummonAttunement`）；`SummonerGauge` 收 `Attunement` / `AttunementRemainingMs` / `SummonRemainingMs` / `AetherflowStacks` / `HasAetherflowStacks` / `ReturnSummon` / `ReturnSummonGlam` / `AttunementType` / `IsBahamutReady` / `IsPhoenixReady` / `IsIfritReady` / `IsTitanReady` / `IsGarudaReady` / `IsIfritAttuned` / `IsTitanAttuned` / `IsGarudaAttuned`。**这些就是老版本要靠裸结构体指针才读到的字段**。
- [x] 1.6 `ScholarGauge.cs`：`ScholarDismissedFairy : byte { None = 0, Eos = 6, Selene = 7 }`；`ScholarGauge(byte Aetherflow, byte FairyGauge, long SeraphRemainingMs, ScholarDismissedFairy DismissedFairy)`。
- [x] 1.7 `AstrologianGauge.cs`：`AstrologianCard : byte { None = 0, Balance = 1 … Lady = 8 }`（源 `CardType`，底层 `int`，契约收窄成 `byte`）、`AstrologianDraw : byte { Astral = 0, Umbral = 1 }`（源 `DrawType`）；`AstrologianGauge(Card1, Card2, Card3, CrownCard, ActiveDraw)`。
- [x] 1.8 `PictomancerGauge.cs`：`PictomancerCanvasFlags : byte`（`[Flags]`，`None = 0, Pom = 1, Wing = 2, Claw = 4, Maw = 8, Weapon = 16, Landscape = 32`）、`PictomancerCreatureFlags : byte`（`[Flags]`，`None = 0, Pom = 1, Wings = 2, Claw = 4, MooglePortrait = 16, MadeenPortrait = 32`）；`PictomancerGauge(byte Palette, byte Paint, CanvasFlags, CreatureFlags)`。
- [x] 1.9 无枚举的十一个职业，一职业一个文件、一个 `readonly record struct`：`PaladinGauge(byte Oath)`、`WarriorGauge(byte Beast)`、`GunbreakerGauge(byte Ammo, byte AmmoComboStep)`、`DragoonGauge(byte EyeCount, byte FirstmindsFocus, bool IsLifeOfTheDragonActive, long LifeOfTheDragonRemainingMs)`、`NinjaGauge(byte Ninki, byte Kazematoi)`、`ReaperGauge(byte Soul, byte Shroud, byte VoidShroud, byte LemureShroud, long EnshroudedRemainingMs)`、`MachinistGauge(byte Heat, byte Battery, bool IsOverheated, bool IsRobotActive, long OverheatRemainingMs, long RobotRemainingMs, byte LastSummonBatteryPower)`、`DancerGauge(byte Esprit, byte Feathers, byte CompletedSteps, bool IsDancing, uint NextStepActionId)`、`BlackMageGauge(byte PolyglotStacks, byte UmbralIceStacks, byte AstralFireStacks, byte UmbralHearts, int AstralSoulStacks, long EnochianRemainingMs, bool IsParadoxActive, bool InUmbralIce, bool InAstralFire, bool IsEnochianActive)`、`RedMageGauge(byte WhiteMana, byte BlackMana, byte ManaStacks)`、`WhiteMageGauge(byte Lily, byte BloodLily, long LilyRemainingMs)`、`SageGauge(byte Addersgall, byte Addersting, bool Eukrasia, long AddersgallRemainingMs)`。
- [x] 1.10 每个新类型逐行展开、每个成员一行中文注释（第 5 + 11 条）。

## 2. 契约：载荷、Bard 补字段、helper

- [x] 2.1 `JobGaugePayload` 加 20 个具名 `init` 属性（`PaladinGauge? Paladin` … `PictomancerGauge? Pictomancer`），**主构造器 `(Kind, SchemaVersion, BardGauge? Bard)` 一个字没动**；文件头注释写明加职业的写法、青魔无分区的原因、以及 `SchemaVersion` 固定为 `1` 的判据。
- [x] 2.2 `BardGauge` 加 `public BardSong LastSong { get; init; }`（宿主本来就在读它，老版本 `JobApi_Bard` 也暴露）。
- [x] 2.3 `FrameQuery` 加 `CodaCount(in BardGauge)` / `SenCount(in SamuraiGauge)` / `BeastChakraCount(in MonkGauge)`：纯函数、零分配。
- [x] 2.4 `PackageIdentity.cs` 的 `AbiMinor` 1 → 2，并加 v13.2 的版本说明。

## 3. 宿主：删掉平行的 DTO 层，把映射做在 Dalamud 边界

- [x] 3.1 `IMemApiJobGauge` 的 20 个属性改成返回契约量谱类型；文件头写明为什么直接用契约类型。
- [x] 3.2 删除 `Framework/MemApiInterface/GaugeData.cs`（20 个 DTO）+ 更新 `MemApiInterface/AGENTS.md`（文件数 18 → 17、顶层类型 43 → 23、约定 1 与 7 改写）。
- [x] 3.3 重写 `MemApiJobGauge`：每个属性直接从 Dalamud 量谱构造契约值。枚举走 `Map*` 纯函数、**不认识的值退化成 `None`**；计时 `Math.Max(0, …)` 钳到非负；数组带长度检查取前 N 个、不足补 `None`。
- [x] 3.4 补齐老适配器漏掉的字段（`DeliriumComboStep`、`EnshroudedTimeRemaining`、`LastSummonBatteryPower`、`CanvasFlags`/`CreatureFlags`、SMN 整套就绪布尔与 `AttunementType`）。
- [x] 3.5 `HasPet` 保留不动（`IBuddyList` 依赖不变）。

## 4. 宿主：按职业分发 + 合法性

- [x] 4.1 新增 `Framework/MemApi/JobGaugeMapping.cs`：`internal static bool TryBuild(JobId, IMemApiJobGauge, out JobGaugePayload)`，一个职业一个分支，默认分支返回 false。
- [x] 4.2 `MemApiCombatFrameSnapshotSource.TryReadGauge` 收缩成 `LocalPlayer` → `ToJobId` → `TryBuild` 三行；采样式参数从 Dalamud 的 `IJobGauges` 换成 `IMemApiJobGauge`。
- [x] 4.3 `CombatFramePublisher.ValidGauge` 改成：`SchemaVersion` + `Enum.IsDefined(Kind)` + 槽位一致性；**不写数值上界**并注明原因；诗人原有的 `Repertoire <= 3` / `SongRemainingMs >= 0` / `SoulVoice <= 100` 保留，另补 `LastSong` 的已定义检查；`ValidGaugeSlots` / `FilledSlotCount` 用 `is not null` 模式（不装箱）。
- [x] 4.4 测试里的假 `IMemApiJobGauge` 放在 `JobGaugeMappingTests` 内（`FakeJobGauge` / `ThrowingJobGauge`），没有进生产程序集。

## 5. 测试

- [x] 5.1 `JobGaugeMappingTests.EveryCombatJobBuildsAMatchingPayload`：21 个职业逐个走一遍（职业列表按 `JobGaugeKind` 成员名解析成 `JobId` 得到），种类一致、只填一个槽位、槽位里的值来自同名源属性；末尾断言个数是 21。
- [x] 5.2 `EveryGaugeKindHasAMatchingPayloadSlot`：每个 `JobGaugeKind` 成员都有同名槽位，**青魔例外且断言它没有槽位**；`JobsWithoutAGaugePartitionReportNoGauge` 覆盖青魔与基础职业/能工采集匠。
- [x] 5.3 `CombatContractsTests` 新增四条：非诗人量谱能发布且帧上读得到、`Kind` 与填了的槽位不符 → 整帧跳过、一份载荷填了两个槽位 → 整帧跳过、青魔种类 → 整帧跳过。既有的 `InvalidBardGaugeSkipsTheWholeFrame` 与 `UnsupportedJobGaugePublishesNullPayloadInsteadOfSkipping` 未改即通过。
- [x] 5.4 `ContractsSurface.txt` 重新生成（1788 → 2181 行）。**逐行核对过关键不变量**：`BardGauge` 的 `ctor(...)` 与 `JobGaugePayload` 的 `ctor(JobGaugeKind, Int32, BardGauge?)` 一字未变——这是"旧 ACR DLL 不受影响"的直接证据。
- [x] 5.5 `AbiVersionTests.CurrentIsMajorThirteenMinorTwo`、`ContractsAbiPhaseOneTests` 的 `AbiMinor == 2`；`JobGaugeKindCoversAllTwentyTwoCombatJobs` 未动（枚举成员一个没加）。
- [x] 5.6 见 5.2（同一个反射断言）。
- [x] 5.7 `ContractsAbiPhaseOneTests.CombatFrameStaysWithinItsSizeBudget`：上界 1280 字节，注释写明这次为什么涨、以及抬预算是一次需要说明的决定。实测 1232。
- [x] 5.8 构建 0 错误；**429 通过 / 0 失败**；`--bard-smoke` exit=0；benchmark `frame publisher` 0.00 B/frame、`full Bard no-decision` 0.01、`idle` 0.01、`weave reservation` 3.15，与基线一致（`priority replacement` 1064.66 vs 基线 1078–1106，该档本身在几百字节量级上浮动）。

## 6. 时间轴与文档

- [x] 6.1 `TimelineConditionEvaluator.GaugeFact` 的 `CodaCount` 改调 `Contracts.Authoring.FrameQuery.CodaCount(in bard)`（行为不变，消掉第二份算法）。
- [x] 6.2 `docs/combat-routine-package-authoring.md`："帧能给你什么"加职业量谱一组；"派生量走 helper"补三个计数 helper；"今天拿不到的"删掉"其余 19 个职业量谱"，换成四项（青魔分区、PLD/GNB/DNC 三项来源没给的字段、诗人之外量谱的时间轴条件）。
- [x] 6.3 `docs/combat-routine-capacity-and-overflow.md`：新增"帧的大小"一节，记 1232 / 440 的实测值、为什么不用手工重叠联合体、以及 1280 的上界测试在哪。
- [x] 6.4 `Contracts/AGENTS.md`：`CombatFrame/JobGauge/` 条目重写（21 份结构 + 青魔例外 + 槽位是具名 `init`）；第 15 条的加法清单补"给闭合载荷加职业槽位"。
- [x] 6.5 `Framework/MemApi/AGENTS.md`（两处依赖列 + 文件清单 15 → 16 并说明 `JobGaugeMapping` 不是服务）、`Framework/MemApiInterface/AGENTS.md`、`Modules/CombatRoutine/Targeting/AGENTS.md`（改掉"按职业逐个开的口子"，换成合法性闸门与"没有分区 ≠ 读不到"两条坑）、`test/AEAssist4.CombatRoutine.Tests/AGENTS.md`（新增 `JobGaugeMappingTests` 条目 + `CombatContractsTests` 补量谱门禁）、`test/AEAssist4.Simulator/DalamudMock/AGENTS.md` 同步。`docs/combat-routine-release-baseline.md` 的 ABI 改 13.2。
- [x] 6.6 `openspec validate complete-job-gauge-payloads --strict` 通过。

## 与计划有出入的地方

1. **量谱载荷的实际尺寸比估计小**：估计 456 / 1248，实测 **440 / 1232**（差异来自后来砍掉了舞者的 `Steps` 摊平槽）。上界测试按实测值定 1280。
2. **异常吞噬从采样器挪进了 `JobGaugeMapping.TryBuild`**。计划里写的是采样器 try/catch；放进去之后"来源抛错 → 这一帧只是没有量谱"变成可测的（`AThrowingSourceReportsNoGaugeAndStillPublishesTheFrame`），而采样器那三行也不用再包一层。
3. **顺带加宽了诗人两个映射函数的认值范围**（计划里没写）。`MemApiJobGauge.MapSong` / `MapCoda` 现在同时认"当前/上次唱过"与"灵泉"两套拼法（源枚举里 `MagesBallad` / `MagesBalladLastPlayed` / `MagesBalladCoda` 是三个不同成员）。原来只认 1/2/3，若来源在灵泉槽里给的是 16/32/64，诗人会永远读到"没有灵泉"。这是**只加不删**的放宽：认不出来的值仍然退化成 `None`。
4. **测试里的假量谱来源没有进生产程序集**：计划 4.4 说"放在测试工程"，实际直接内联在 `JobGaugeMappingTests` 里（它只被这一个文件用）。
5. **模拟器一行没改**是对的：它的量谱来源一直是 `BardScenarioController` 整体替换采样器，本次换的是真实采样器的内脏，对模拟器不可见。计划里那条"非诗人场景后续再开"仍然成立。
6. **帧大小测试放在 `ContractsAbiPhaseOneTests` 而不是新文件**——它和 `JobGaugeKindCoversAllTwentyTwoCombatJobs` 是同一类"契约面常量"的断言，放一起更好找。
