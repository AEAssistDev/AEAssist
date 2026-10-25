using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Xunit;
// 两个同名枚举的数值不一样，不能混：Contracts 那个是 catalog 声明（Gcd/Ogcd/Item/Potion/Virtual），
// MemApi 那个是提交时告诉宿主的种类（Action/Item/Potion）。本文件里裸的 `ActionKind` 指的是 Contracts 那个，
// 所以下面**只起别名**、不引 `using AEAssist4.Framework.MemApi;`——那个命名空间一进来，裸名就歧义了。
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

public class SimulatedSkillTableTests
{
    [Fact]
    public void ConditionsCarryTheirOperand()
    {
        // 量谱那两条现在是**字段化**的通用条件：`SongActive()` 就是"活动歌字段 ≠ 0"，
        // `ActiveSongIs(x)` 就是"活动歌字段 = x"。职业枚举不再进词汇。
        var songActive = SimulatedSkillCondition.SongActive();
        Assert.Equal(SimulatedConditionKind.GaugeNotEquals, songActive.Kind);
        Assert.Equal(SimulatedGaugeField.ActiveSong, songActive.Field);
        Assert.Equal(0, songActive.Value);

        var song = SimulatedSkillCondition.ActiveSongIs(BardSong.ArmysPaeon);
        Assert.Equal(SimulatedConditionKind.GaugeEquals, song.Kind);
        Assert.Equal(SimulatedGaugeField.ActiveSong, song.Field);
        Assert.Equal((int)BardSong.ArmysPaeon, song.Value);

        Assert.Equal(3861u, SimulatedSkillCondition.OwnsStatus(3861).StatusId);
        var gauge = SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 80);
        Assert.Equal(SimulatedGaugeField.SoulVoice, gauge.Field);
        Assert.Equal(80, gauge.Value);
    }

    [Fact]
    public void SpecDefaultsAreBackwardCompatible()
    {
        var spec = SimulatedActionSpec.Gcd(98);
        Assert.Equal(1, spec.Level);               // 默认 1 = 任何等级都能用，与今天的语义一致
        Assert.Equal(0, spec.ReplacementMinLevel); // 0 = 无条件替换
        Assert.Null(spec.Preconditions);           // null = 无前提
    }

    // 这条只钉**等级门把三个读数整体翻面**（锁定 → 解锁）。名字以前叫
    // `LevelGateMakesLockedDistinguishableFromNotDeclared`，claim 比断言大：三个读在
    // "锁着"与"没这条"两种情形下**同时**是 false，它绿不绿都区分不出来那两件事。
    // "锁着 ≠ 没这条"由 `UndeclaredActionIsNotTheSameAnswerAsLocked`（帧上按 `Availability`
    // + `IsUnlocked` 的组合断言）与 `UpgradeFormIsLockedBelowItsOwnLevel` 负责，不在这里重复。
    [Fact]
    public void LevelGateFlipsTheThreeReadings()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(36975) with { Level = 92 });   // heartbreak-shot

        world.SetPlayerLevel(90);
        Assert.False(world.IsUnlocked(36975));
        Assert.False(world.IsLevelEnough(36975));
        Assert.False(world.IsReady(36975));

        world.SetPlayerLevel(92);
        Assert.True(world.IsUnlocked(36975));
        Assert.True(world.IsLevelEnough(36975));
        Assert.True(world.IsReady(36975));
    }

    [Fact]
    public void LevelUpgradeResolvesOnlyAtOrAboveItsGate()
    {
        var world = new SimulatedCombatWorld();
        // heavy-shot 97 → burst-shot 16495，76 级起
        world.DeclareRange([
            SimulatedActionSpec.Gcd(97) with { ReplacementInto = 16495, ReplacementMinLevel = 76 },
            SimulatedActionSpec.Gcd(16495) with { Level = 76 },
        ]);

        world.SetPlayerLevel(75);
        Assert.Equal(97u, world.CheckActionChange(97));      // 门以下停在原形态

        world.SetPlayerLevel(76);
        Assert.Equal(16495u, world.CheckActionChange(97));   // 到门解析成升级形态
    }

    // "表里有、但还没学会" 与 "不在表里" 必须分辨得开。光断言 `IsUnlocked` 为 false 两者**同时成立**，
    // 把它们塌成一回事照样绿——所以这条也在**帧**上按 `Availability` + `IsUnlocked` 的组合断言，
    // 与 `UndeclaredActionIsNotTheSameAnswerAsLocked` 用的是同一对读数。
    //
    // 比那条多一层：解析**已经**落到升级形态 16495 上了（替换门开着），但那一形态自己的等级门还关着。
    // 也就是"替换门"与"学会门"是两件事，前者开了不蕴含后者满足——低等级下最难看清的正是这一格。
    [Fact]
    public void UpgradeFormIsLockedBelowItsOwnLevel()
    {
        const uint heavyShotId = 97;
        const uint burstShotId = 16495;

        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(burstShotId, canonicalId: heavyShotId) with
        {
            ReplacementMinLevel = 76,   // 替换门：76 起 97 解析成 16495
            Level = 90,                 // 学会门：这个形态自己要到 90 级才算学会
        });

        var entries = new[]
        {
            new ActionSamplerEntry(new("heavy-shot"), heavyShotId, (byte)ActionKind.Gcd, (byte)ActionTargetCompatibility.Hostile, true)
        };
        var states = new ActionStateSnapshot[entries.Length];

        // 76 级：替换门开了，解析落在 16495 上；但 16495 还没学会 → 条目可用（表里有）而没解锁。
        world.SetPlayerLevel(76);
        Assert.True(world.TryCopyActionStates(entries, states, out _));
        var lockedFrame = new CombatFrame() with { ActionStates = states.AsMemory() };
        Assert.Equal(burstShotId, lockedFrame.ActionStates.Span[0].ResolvedId);
        Assert.Equal(Availability.Available, lockedFrame.ActionStates.Span[0].Availability);
        Assert.False(lockedFrame.ActionStates.Span[0].IsUnlocked);
        Assert.Equal(ActionBlockReason.Locked, FrameQuery.ActionBlockedBy(lockedFrame, entries[0].Key));

        // 90 级：学会门也开了，同一个键上的读数整体翻面。
        world.SetPlayerLevel(90);
        Assert.True(world.TryCopyActionStates(entries, states, out _));
        var unlockedFrame = new CombatFrame() with { ActionStates = states.AsMemory() };
        Assert.True(unlockedFrame.ActionStates.Span[0].IsUnlocked);
        Assert.Equal(ActionBlockReason.None, FrameQuery.ActionBlockedBy(unlockedFrame, entries[0].Key));
    }

    // 等级门只决定"这条边走不走"，不改变链的结构：一条互指的边在门以下不会死循环。
    //
    // 环取**奇数**长度（97 → 98 → 99 → 97）：`ReplacementChainLimit` 是 4，与环长互质，于是"门开着"
    // 与"门被忽略"必然落在不同 id 上。偶数环（97 ↔ 98）做不到——4 步正好绕回起点，门开着与门没了
    // 返回同一个值，两条断言在改动前后都绿，等于什么都没钉。
    [Fact]
    public void CyclicEdgesTerminateUnderALevelGate()
    {
        var world = new SimulatedCombatWorld();
        world.DeclareRange([
            SimulatedActionSpec.Gcd(97) with { ReplacementInto = 98, ReplacementMinLevel = 90 },
            SimulatedActionSpec.Gcd(98) with { ReplacementInto = 99, ReplacementMinLevel = 90 },
            SimulatedActionSpec.Gcd(99) with { ReplacementInto = 97, ReplacementMinLevel = 90 },
        ]);

        world.SetPlayerLevel(50);
        var below = world.CheckActionChange(97);
        Assert.Equal(97u, below);   // 门以下一步都不走

        // 门以上会走，然后撞上既有防环逻辑停下。**重点是它终止**（不死循环，调用有返回就是证据）；
        // 最终落在链上哪个 id 由既有防环语义定，所以这里只断言它落在链上——不去钉死那个实现细节。
        world.SetPlayerLevel(90);
        var above = world.CheckActionChange(97);
        Assert.Contains(above, new[] { 97u, 98u, 99u });

        // 但"门开着"与"门以下"必须**不同**：这一条才是钉住门的那一句。判定恒假（门被忽略）或恒真
        // （门恒关）时，上下两个答案都会撞成一个值，这条就红——两种改法都实测过。
        Assert.NotEqual(below, above);
    }

    // 诗人链（`SimulatedActionSpecs.BardDefaults` 的 16495 那条）走的是 `Declare` 里的**规范边**
    // （`CanonicalId → ActionId`，`SimulatedCombatWorld.cs:414`），不是显式边那条分支。所以门必须也落在
    // 规范边上：合成用例里的 `Gcd(97)` 不写门是**刻意**的（它只钉"规范边这条分支会不会走门"本身），
    // 而真表里"每条边都自带门"由另一条不变式测试钉死——`BardDefaults` 的 16495 那条一旦把
    // `ReplacementMinLevel` 拿掉，`EveryBardEdgeCarriesItsOwnGate` 会当场红，诗人链退不回老毛病。
    //
    // 这个合成用例**不需要** `Gcd(97)` 进表：门关着时解析停在 97，而它只看 `CheckActionChange` 的返回值，
    // 不碰"查表查不到"那一步。**真表里低级形态必须进表**——门槛以下解析停在原形态，原形态不在表里的话
    // 帧会把"还没学会"答成 `NotDeclared`（"根本没这东西"），正是本文件不许塌的那一处
    // （`UndeclaredActionIsNotTheSameAnswerAsLocked`）。
    [Fact]
    public void CanonicalEdgeIsGatedByItsLevel()
    {
        var world = new SimulatedCombatWorld();
        world.DeclareRange([
            SimulatedActionSpec.Gcd(16495, canonicalId: 97) with { ReplacementMinLevel = 76 },
        ]);

        world.SetPlayerLevel(75);
        Assert.Equal(97u, world.CheckActionChange(97));      // 门以下停在原形态

        world.SetPlayerLevel(76);
        Assert.Equal(16495u, world.CheckActionChange(97));   // 到门走规范边解析成升级形态
    }

    // design.md 那张三行表的可验收产物，逐行钉在**帧**上（`Availability` + `IsUnlocked` 的组合，
    // 以及作者的 `ActionBlockedBy` 报什么）。
    //
    // 光断言 `world.IsUnlocked(...)` 是不够的：两个情形的**共同**答案就是 false，把"不在表里"与
    // "在表里但等级不够"塌成一回事，那种断言照样绿。分辨它们靠的是帧上这两位的组合。
    [Fact]
    public void UndeclaredActionIsNotTheSameAnswerAsLocked()
    {
        const uint heartbreakShotId = 36975;
        const uint neverDeclaredId = 999999;

        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(heartbreakShotId) with { Level = 92 });

        var entries = new[]
        {
            new ActionSamplerEntry(new("heartbreak-shot"), heartbreakShotId, (byte)ActionKind.Ogcd, (byte)ActionTargetCompatibility.Hostile, false),
            new ActionSamplerEntry(new("never-declared"), neverDeclaredId, (byte)ActionKind.Ogcd, (byte)ActionTargetCompatibility.Hostile, false)
        };
        var states = new ActionStateSnapshot[entries.Length];

        // 第一行：在表里、等级不够 → 条目**可用**（表里有）但没解锁，作者侧报 Locked。
        // 帧是手工搭的：只填动作分区（就是上面 `TryCopyActionStates` 那一套），其余留默认——
        // `ActionBlockedBy` 只看动作条目，索引为空时它会回退线扫。
        world.SetPlayerLevel(50);
        Assert.True(world.TryCopyActionStates(entries, states, out var count));
        Assert.Equal(2, count);
        var lockedFrame = new CombatFrame() with { ActionStates = states.AsMemory() };
        Assert.Equal(Availability.Available, lockedFrame.ActionStates.Span[0].Availability);
        Assert.False(lockedFrame.ActionStates.Span[0].IsUnlocked);
        Assert.Equal(ActionBlockReason.Locked, FrameQuery.ActionBlockedBy(lockedFrame, entries[0].Key));

        // 第二行：从未声明 → 整条报"读不到"，`IsUnlocked` 是"读不到"（null，**不是** false），作者侧报 NotDeclared。
        Assert.Equal(Availability.Unavailable, lockedFrame.ActionStates.Span[1].Availability);
        Assert.Null(lockedFrame.ActionStates.Span[1].IsUnlocked);
        Assert.Equal(ActionBlockReason.NotDeclared, FrameQuery.ActionBlockedBy(lockedFrame, entries[1].Key));

        // 第三行：在表里、等级够 → 解锁，其余判定照常（这一发没在冷却、MP 够 → None）。
        world.SetPlayerLevel(92);
        Assert.True(world.TryCopyActionStates(entries, states, out _));
        var unlockedFrame = new CombatFrame() with { ActionStates = states.AsMemory() };
        Assert.Equal(Availability.Available, unlockedFrame.ActionStates.Span[0].Availability);
        Assert.True(unlockedFrame.ActionStates.Span[0].IsUnlocked);
        Assert.Equal(ActionBlockReason.None, FrameQuery.ActionBlockedBy(unlockedFrame, entries[0].Key));
        // 未声明那一档**不随等级变**：它压根不在表里，90 级也不在。
        Assert.Equal(ActionBlockReason.NotDeclared, FrameQuery.ActionBlockedBy(unlockedFrame, entries[1].Key));
    }

    // 等级覆盖必须在每次 Reset() 之后重新施加——Reset 会把玩家打回默认的 90 级。
    // 漏了这一步不会报错，只是切场景之后静默走另一条分支，所以必须有测试钉住。
    [Fact]
    public void LevelOverrideSurvivesScenarioSelection()
    {
        var controller = new BardScenarioController();
        controller.SetLevelOverride(50);
        // 落值就生效，不等第一次 Select：起手（面板还没选场景）与从不 Select 的路径（--combat-smoke）
        // 都靠这一下，否则 `--level=50` 起手显示 90 级。
        Assert.Equal(50, controller.World.PlayerLevel);

        controller.Select(BardSimulatorScenario.SingleTarget);
        Assert.Equal(50, controller.World.PlayerLevel);

        controller.Select(BardSimulatorScenario.Area);
        Assert.Equal(50, controller.World.PlayerLevel);
    }

    // ── 可用性前提（Task 5）──────────────────────────────────────────

    // 两个量谱：一个无歌，一个 Wanderer's Minuet 在身。`SimulatedCombatWorld.DefaultGauge` 是 private，
    // 测试里自己造——构造形状见 `Contracts/CombatFrame/JobGauge/JobGaugePayload.cs`（主构造器是 Kind/SchemaVersion/Bard）。
    private static readonly JobGaugePayload NoSong =
        new(JobGaugeKind.Bard, 1, default(BardGauge));

    private static readonly JobGaugePayload MinuetUp =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 30_000, 1, 60,
            BardCoda.None, BardCoda.None, BardCoda.None));

    // 工厂的**另一半**契约：只有 `Kind` 对应的那几个字段有意义，其余是 0 / `SimulatedGaugeField.None`
    //（量谱字段现在是"身份 + 显示名"的记录，所以"没用上"表现为 `None`，不再是枚举里的 0）。
    // 而上面那条 `ConditionsCarryTheirOperand` 只钉了"各自的载荷带上了"，没钉"其余的是 0"。
    // 在读到错字段之前没有东西会疼——`ConditionMet` 是读这些字段的第一处代码，所以这条落在这里。
    [Fact]
    public void ConditionFactoriesZeroEveryFieldTheyDoNotUse()
    {
        var songActive = SimulatedSkillCondition.SongActive();
        Assert.Equal(SimulatedGaugeFieldId.ActiveSong, songActive.Field.Id);
        Assert.Equal(0u, songActive.StatusId);
        Assert.Equal(0, songActive.Value);

        var song = SimulatedSkillCondition.ActiveSongIs(BardSong.ArmysPaeon);
        Assert.Equal(0u, song.StatusId);
        Assert.Equal(SimulatedGaugeFieldId.ActiveSong, song.Field.Id);

        var status = SimulatedSkillCondition.OwnsStatus(3861);
        Assert.Equal(SimulatedGaugeField.None, status.Field);
        Assert.Equal(0, status.Value);

        var gauge = SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 3);
        Assert.Equal(0u, gauge.StatusId);
    }

    [Fact]
    public void PreconditionBlocksUseAndNamesItself()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(7404) with {                  // pitch-perfect
            Preconditions = [SimulatedSkillCondition.SongActive()],
        });
        world.SetGauge(NoSong);

        Assert.False(world.IsReady(7404));
        // 别名见本文件顶部：裸的 `ActionKind` 是 Contracts 那个（catalog 声明），
        // 提交时给的是 MemApi 那个（Action/Item/Potion）——所以这里是 `MemApiActionKind.Action`，不是 `.Ogcd`。
        var result = world.TryUseAction(7404, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1));
        Assert.False(result.Succeeded);
        Assert.Contains("前提", world.LastFailureReason);   // 原因要指名，不能是笼统的"不就绪"
    }

    [Fact]
    public void PreconditionSatisfiedLeavesEverythingElseAlone()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(7404) with {
            Preconditions = [SimulatedSkillCondition.SongActive()],
        });
        world.SetGauge(MinuetUp);
        Assert.True(world.IsReady(7404));
    }

    // 空量谱必须判成"不满足"，而且**不能抛**。判定读量谱一律走"先判非空"，因为 `Bard` 是 `BardGauge?`：
    // `_gauge.Bard.ActiveSong` 编译不过（`Nullable<T>` 不提升成员访问），而 `_gauge.Bard!.Value.ActiveSong`
    // 在槽位为空时抛 `InvalidOperationException`——两种都不是"不满足"这个答案。
    // 更要紧的是同口径：ACR 自己读量谱写的是 `frame.JobGauge?.Bard is { } gauge`，模拟器在不同的形状上
    // 给另一个答案就是"同一个问题两个环境两个答案"。三种读量谱的前提一起过一遍，免得只修了其中一条。
    [Fact]
    public void PreconditionsAreUnmetWhenTheGaugeHasNoBardSlot()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(7404) with { Preconditions = [SimulatedSkillCondition.SongActive()] });
        world.Declare(SimulatedActionSpec.Ogcd(7409) with { Preconditions = [SimulatedSkillCondition.ActiveSongIs(BardSong.WanderersMinuet)] });
        world.Declare(SimulatedActionSpec.Ogcd(16496) with { Preconditions = [SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 20)] });
        // Kind 仍是 Bard，但**槽位是 null**（宿主拿不到这一份量谱时的形状）。
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, null));

        Assert.False(world.IsReady(7404));
        Assert.False(world.IsReady(7409));
        Assert.False(world.IsReady(16496));
    }

    // `OwnsStatus` 的**源头那一半**：只有"玩家自己挂上去的"才算自己有。这一条不是锦上添花——
    // ACR 侧的对偶（`FrameQuery.cs:105` 的 `candidate.SourceObjectId == player`）是带源头检查的，
    // 模拟器要是少判这一半就比 ACR **更宽松**：本来不该可用的技能会变成可用，而且没有任何东西会红。
    //
    // 三档都要走一遍。空状态表那两档（`PreconditionFailureNamesItsOperand` 与下面各条）行使到的只有
    // `false`，光靠它们把这一半删掉也照样绿——所以这里必须**造出**"挂在玩家身上"这条状态。
    // 中间与末尾两档还顺带钉住"读不到施加者"（null）不算"自己有"：不知道是谁挂的，就不能当作是自己的。
    [Fact]
    public void OwnsStatusRequiresThePlayerAsTheSource()
    {
        const ulong playerObjectId = 1;   // `SimulatedPlayer.Default.ObjectId`
        const ulong someoneElse = 2;

        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(7409) with { Preconditions = [SimulatedSkillCondition.OwnsStatus(3861)] });

        // 玩家身上有 3861，施加者也是玩家 → 满足（这是唯一会走成 true 的那一档）。
        world.SetStatuses([new StatusSnapshot(playerObjectId, 3861, playerObjectId, 20_000, 1)]);
        Assert.True(world.IsReady(7409));

        // 同一个状态 id、同样挂在玩家身上，但施加者是**别人** → 不满足。
        world.SetStatuses([new StatusSnapshot(playerObjectId, 3861, someoneElse, 20_000, 1)]);
        Assert.False(world.IsReady(7409));

        // 施加者读不到（null）→ 同样不算"自己有"。
        world.SetStatuses([new StatusSnapshot(playerObjectId, 3861, null, 20_000, 1)]);
        Assert.False(world.IsReady(7409));
    }

    // `SongRemainingMs` 是 long，阈值 `Value` 是 int：比的时候把阈值提升，**不许把读数窄化**。
    // 窄化会把超出 int 范围的读数读成负数，"歌还剩很久"这种声明就直接判反了。
    [Fact]
    public void PreconditionComparesSongRemainingInFullWidth()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(7404) with {
            Preconditions = [SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SongRemainingMs, int.MaxValue)],
        });
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1,
            new BardGauge(BardSong.WanderersMinuet, long.MaxValue, 1, 60, BardCoda.None, BardCoda.None, BardCoda.None)));

        Assert.True(world.IsReady(7404));
    }

    // 失败原因要指名**是哪一条前提**（design.md 的可读性要求）：只报笼统的"不就绪"分不出
    // "前提挡的"与"复唱没走完"，而这两件事的处置完全不同。渲染一律带载荷——歌名、状态 id、阈值都要在场，
    // 只打一个数字或者只打一个下标，看的人还得回去翻声明。
    [Fact]
    public void PreconditionFailureNamesItsOperand()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(7404) with { Preconditions = [SimulatedSkillCondition.ActiveSongIs(BardSong.ArmysPaeon)] });
        world.Declare(SimulatedActionSpec.Ogcd(7409) with { Preconditions = [SimulatedSkillCondition.OwnsStatus(3861)] });
        world.Declare(SimulatedActionSpec.Ogcd(16496) with { Preconditions = [SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 80)] });
        world.SetGauge(NoSong);

        Assert.False(world.TryUseAction(7404, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);
        Assert.Contains("ArmysPaeon", world.LastFailureReason);

        Assert.False(world.TryUseAction(7409, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);
        Assert.Contains("3861", world.LastFailureReason);

        Assert.False(world.TryUseAction(16496, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);
        Assert.Contains("80", world.LastFailureReason);
    }

    // ── 诗人技能表的数据（Task 6）────────────────────────────────────
    //
    // 数值来自 web 查证，按来源分档（多源一致 / 单源 / 约定）；分档规则与残留不确定项见
    // `openspec/changes/2026-10-15-simulator-skill-table-and-levels/design.md` 第八节。
    // 真机上这些数值来自 Lumina 的 Action 表（模拟环境里那是物理墙），所以它们只能人工写进表里——
    // 而"等级写错"就是"某个等级下哪些技能可学会"答错，没有第二处读数能纠正它。

    // design 第八节验收口径第 1 条：跑满级 ACR 是主用例，所以 100 级下整套 catalog 必须全部解锁。
    //
    // 这条同时是**低级形态必须进表**的理由：`ResolveActionId` 在替换门以下会停在原形态，原形态不在
    // 表里，帧就会把"这个技能你现在有"答成 `NotDeclared`——那不是"还没学会"，是"根本没这东西"。
    [Fact]
    public void MaxLevelUnlocksEveryCatalogEntry()
    {
        var world = new SimulatedCombatWorld();
        world.DeclareRange(SimulatedActionSpecs.BardDefaults);
        world.SetPlayerLevel(100);

        foreach (var entry in AEAssist.ACR.BardAI.Ai.BardActions.Entries)
        {
            if (entry.CanonicalId == 0) continue;   // 药水条目由 SetPotionItemId 解析，另算
            Assert.True(world.IsUnlocked(entry.CanonicalId), $"100 级下 {entry.CanonicalId} 应当已解锁");
        }
    }

    // 反向的那一半（表 ⊆ catalog）**随手写包一起删掉了**：那条断的是"技能表里每一行都有某个包的
    // catalog 对应"，可旧手写包把 1-100 的全部替换源/工具动作都声明了一遍，AI 包只声明 100 级形态
    // （`heavy-shot` 这类替换源与 `head-graze` 这类它不用的工具动作都不在它的 catalog 里）。技能表是
    // **环境**那一份、按 1-100 替换链声明，条目本来就比单个包的 catalog 多——所以"表 ⊆ catalog"
    // 不再是真命题。真正会漂的方向（catalog 里的 key/id 在表里找不到）由
    // `MaxLevelUnlocksEveryCatalogEntry` 与 `SimulatedActionKeyTableTests` 两处继续钉。

    // 表形状的**可执行不变式**（Task 4 的裁决）。`ResolveActionId` 只按边上的 `ReplacementMinLevel`
    // 判，**不看升级形态自己的 `Level`**；spec `:51` 要求"解析 SHALL NOT 落在当前等级还没学会的形态上"，
    // 今天这条成立**只因为**表里每条链都恰好把两者设成同一个值。`ReplacementMinLevel` 默认 0（=无条件），
    // 于是将来有人只写 `canonicalId:` 不写门，spec 就被静默违反，而没有任何别的东西会红。
    //
    // 所以在这里把"边必须自带门、且门不低于该形态的学会等级"钉成数据断言——不去改 `ResolveActionId`
    // 的理由见那条测试：合成用例故意用不带门的边与锁着的落点，改判定会把它们全打翻。
    [Fact]
    public void EveryBardEdgeCarriesItsOwnGate()
    {
        foreach (var spec in SimulatedActionSpecs.BardDefaults)
        {
            if (spec.CanonicalId == 0 && spec.ReplacementInto == 0)
                continue;

            Assert.True(spec.ReplacementMinLevel != 0,
                $"{spec.ActionId} 带边却没设替换门：0 是无条件，等于把升级形态自己的学会等级绕过去了");
            Assert.True(spec.ReplacementMinLevel >= spec.Level,
                $"{spec.ActionId} 的替换门 {spec.ReplacementMinLevel} 低于它的学会等级 {spec.Level}："
                + "解析会落在当前等级还没学会的形态上（spec `:51`）");
        }
    }

    // 一条边**只有一个源头**：`Declare` 按 `CanonicalId` 建规范边、按 `ReplacementInto` 建显式边，
    // 两边都写会让同一条边有两个可能各自变得不一致的源头。这条不变式此前只写在 `Declare` 的注释里
    // （"仓库里没有一条规格同时带……"），这里把它变成表上的断言，`Declare` 里另有一道当场抛的守卫。
    [Fact]
    public void NoBardRowCarriesBothEdgeKinds()
    {
        Assert.DoesNotContain(SimulatedActionSpecs.BardDefaults,
            spec => spec.CanonicalId != 0 && spec.ReplacementInto != 0);
    }

    // 上面那条断的是**表**；这条断的是 `Declare` 本身对**任何**输入都挡得住（表将来换了也一样）。
    // 两条边共用同一个 `ReplacementMinLevel`，两处都写就是"同一条边两个源头"。
    [Fact]
    public void DeclareRejectsARowCarryingBothEdgeKinds()
    {
        var world = new SimulatedCombatWorld();
        Assert.Throws<ArgumentException>(() =>
            world.Declare(SimulatedActionSpec.Gcd(97, canonicalId: 100, replacementInto: 98)));
    }

    // 裁决 2 的**行为半边**：门以下，低级形态不仅要"行在表里"，而且要**真的查得到**。
    //
    // 行存在（表长断言）与 `Level`（等级表断言）各自都被别的测试钉着，但"这两者合起来在**真实表**上
    // 给出什么答案"此前没有任何测试直接盯着——而这正是 spec 禁止塌陷的那一处：75 级下 97 必须解析成
    // 97 **且** 97 在表里，帧上答 `Available`、作者侧报 `None`（不是 `NotDeclared`，那是"根本没这东西"）。
    // 少了 `Gcd(97)` 那一行，这两个答案里没有一个是对的，而**没有任何东西会红**。
    //
    // `MaxLevelUnlocksEveryCatalogEntry` 盖不到这里：100 级下 97 解析成 16495（替换门开着），
    // 于是 97 这个 id 永远不会被查到——它的 `Level` 缺席与否都答"已解锁"。所以这条必须**在门以下**跑。
    [Fact]
    public void BelowTheGateTheLowLevelFormIsStillDeclared()
    {
        const uint heavyShotId = 97;
        const uint burstShotId = 16495;

        var world = new SimulatedCombatWorld();
        world.DeclareRange(SimulatedActionSpecs.BardDefaults);

        var entries = new[]
        {
            new ActionSamplerEntry(new("heavy-shot"), heavyShotId, (byte)ActionKind.Gcd, (byte)ActionTargetCompatibility.Hostile, true)
        };
        var states = new ActionStateSnapshot[entries.Length];

        // 75 级：Heavy Shot Mastery 的门是 76，所以解析停在原形态上，原形态必须答得出来。
        world.SetPlayerLevel(75);
        Assert.True(world.IsUnlocked(heavyShotId));   // 在表里 + 等级够（Gcd(97) 的 Level 是 1）

        Assert.True(world.TryCopyActionStates(entries, states, out _));
        var belowGate = new CombatFrame() with { ActionStates = states.AsMemory() };
        Assert.Equal(heavyShotId, belowGate.ActionStates.Span[0].ResolvedId);   // 门以下停在原形态
        Assert.Equal(Availability.Available, belowGate.ActionStates.Span[0].Availability);
        Assert.True(belowGate.ActionStates.Span[0].IsUnlocked);
        Assert.Equal(ActionBlockReason.None, FrameQuery.ActionBlockedBy(belowGate, entries[0].Key));

        // 到门翻面：解析成升级形态，仍然 Available——两档都不是 NotDeclared。
        world.SetPlayerLevel(76);
        Assert.True(world.TryCopyActionStates(entries, states, out _));
        var atGate = new CombatFrame() with { ActionStates = states.AsMemory() };
        Assert.Equal(burstShotId, atGate.ActionStates.Span[0].ResolvedId);
        Assert.Equal(Availability.Available, atGate.ActionStates.Span[0].Availability);
        Assert.True(atGate.ActionStates.Span[0].IsUnlocked);
        Assert.Equal(ActionBlockReason.None, FrameQuery.ActionBlockedBy(atGate, entries[0].Key));
    }

    // 五条 trait 驱动的替换链，逐条在**门的两侧**断言一次（design 第八节验收口径第 2 条）。
    //
    // 表的形状（Task 4 的裁决）：一条边**只有一个源头**——升级形态用 `CanonicalId` 指回低级形态，
    // 学会门与替换门都写在升级形态上；低级形态是一条不带边的普通条目。所以这里断言的是
    // "升级形态指回低级 id、它的 `Level` 与 `ReplacementMinLevel` 都等于门"，外加
    // "低级形态自己不带边"——两边都写会让同一条边有两个可能各自变得不一致的源头，那正是要防的。
    [Fact]
    public void BardUpgradeChainsMatchTheSourcedTable()
    {
        AssertUpgrade(97, 16495, 76);    // Heavy Shot Mastery
        AssertUpgrade(100, 7406, 64);    // Bite Mastery（毒）
        AssertUpgrade(113, 7407, 64);    // Bite Mastery（风）
        AssertUpgrade(36974, 16494, 72); // Wide Volley Mastery
        AssertUpgrade(106, 25783, 82);   // Quick Nock Mastery
        AssertUpgrade(110, 36975, 92);   // Bloodletter Mastery

        // 92 级只升级 Bloodletter（Enhanced Bloodletter 只加充能层数），Rain of Death 一直是它自己。
        // 这是**负向断言**——`BardActions.cs` 给它标 `RequiresReplacementResolution` 只是"宿主侧要走
        // `GetAdjustedActionId`"的提示，不等于它有等级升级边。本表的边只从升级形态的 `CanonicalId` 来，
        // 所以"顺手给 117 补一条链"会表现为某一条的 `CanonicalId == 117`，两处一起断言才钉得住。
        Assert.Equal(0u, Spec(117).ReplacementInto);
        Assert.DoesNotContain(SimulatedActionSpecs.BardDefaults, spec => spec.CanonicalId == 117);
    }

    // 等级表逐条钉住（全部**多源一致**）：1 级 Heavy Shot 到 100 级 Radiant Encore。
    // 表长也一并钉：等于这张表的行数，也就是"两个包的 catalog 里那 40 个动作一个不多一个不少"。
    [Fact]
    public void EveryEntryCarriesItsSourcedLevel()
    {
        (uint Id, byte Level)[] table =
        [
            // GCD
            (97, 1), (98, 2), (100, 6), (106, 18), (113, 30), (3560, 56), (7406, 64), (7407, 64),
            (7409, 70), (16494, 72), (16495, 76), (16496, 80), (25783, 82), (25784, 86), (36974, 25),
            (36976, 96), (36977, 100),
            // oGCD
            (101, 4), (107, 38), (110, 12), (112, 15), (114, 30), (116, 40), (117, 45), (118, 50),
            (3558, 54), (3559, 52), (3561, 35), (3562, 60), (7404, 52), (7405, 62), (7408, 66),
            (7541, 8), (7548, 32), (7551, 24), (7553, 10), (7554, 6), (7557, 20), (25785, 90),
            (36975, 92),
        ];

        Assert.Equal(table.Length, SimulatedActionSpecs.BardDefaults.Count);
        foreach (var (id, level) in table)
            Assert.Equal(level, Spec(id).Level);
    }

    // 复唱与充能逐条钉住。这十一条是**真机值（多源一致）**。
    //
    // 其余 oGCD 与道具一律保持 `OgcdRecastMs` / `ItemRecastMs` 这两条**约定**值：仓库里没有数据源
    // （Action 表要经 `IDataManager`，模拟环境里是物理墙），给约定值比编一份"看起来像游戏数据"的假表要好。
    // 复唱/充能：**官方 Job Guide 7.5**（2026-10-20 校对）把以前"没有数据源"的约定档逐条补上了——
// Nature's Minne 120s、Repelling Shot 30s、六个职能技能（Second Wind / Arm's Length 120s，
// Head / Foot / Leg Graze 30s，Peloton 5s）。歌的 120s 与 Pitch Perfect 的 1000ms 是真机实测。
    // GCD 的 2500ms 是 `SimulatedActionSpecs.GcdRecastMs` 的既有约定。
    [Fact]
    public void RecastsAndChargesFollowTheSourcedTable()
    {
        (uint Id, float RecastMs, byte Charges)[] real =
        [
            (101, 120_000, 1),  // raging-strikes
            (107, 120_000, 1),  // barrage
            (110, 15_000, 3),   // bloodletter（带充能）
            (117, 15_000, 3),   // rain-of-death（带充能）
            (118, 120_000, 1),  // battle-voice
            (3558, 15_000, 1),  // empyreal-arrow
            (3562, 60_000, 1),  // sidewinder
            (7405, 90_000, 1),  // troubadour
            (3561, 45_000, 1),  // wardens-paean
            (25785, 110_000, 1),// radiant-finale
            (36975, 15_000, 3), // heartbreak-shot（Bloodletter 的升级形态，充能跟过来）
            (114, 120_000, 1),  // mages-ballad（2026-10-18 真机）
            (116, 120_000, 1),  // armys-paeon（2026-10-18 真机）
            (3559, 120_000, 1), // wanderers-minuet（2026-10-18 真机）
            (7404, 1_000, 1),   // pitch-perfect（2026-10-18 真机）
            (7408, 120_000, 1), // natures-minne（官方 120s）
            (112, 30_000, 1),   // repelling-shot（官方 30s）
            (7541, 120_000, 1), // second-wind（官方 120s）
            (7548, 120_000, 1), // arms-length（官方 120s）
            (7551, 30_000, 1),  // head-graze（官方 30s）
            (7553, 30_000, 1),  // foot-graze（官方 30s）
            (7554, 30_000, 1),  // leg-graze（官方 30s）
            (7557, 5_000, 1),   // peloton（官方 5s）
        ];

        foreach (var (id, recastMs, charges) in real)
        {
            Assert.Equal(recastMs, Spec(id).RecastMs);
            Assert.Equal(charges, Spec(id).Charges);
        }
    }

    // 满级速度→GCD：2500 是 0 加成（面板 420）的基准；真机 1162 实测 2415ms，公式见
    // `SimulatedActionSpecs.GcdMsForSkillSpeed`。这条只钉公式，不把某个人的速度写进默认基线。
    [Fact]
    public void SkillSpeedShortensTheGcdAtLevel100()
    {
        Assert.Equal(2_500f, SimulatedActionSpecs.GcdMsForSkillSpeed(SimulatedActionSpecs.Level100BaseSkillSpeed));
        Assert.Equal(2_415f, SimulatedActionSpecs.GcdMsForSkillSpeed(1_162));
        Assert.Equal(1_932f, SimulatedActionSpecs.CastMsForSpellSpeed(2_000f, 1_162));
    }

    [Fact]
    public void WorldAppliesSkillSpeedWhenDeclaringGcd()
    {
        var world = new SimulatedCombatWorld();
        // 默认量谱带 2 层 Repertoire；先清掉，单测只钉技能速度这一项。
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        world.SetSkillSpeed(1_162);
        world.Declare(SimulatedActionSpec.Gcd(98));

        Assert.Equal(2_415, world.GetRecastTime(98).TotalMilliseconds);
    }

    // 前提逐条钉住（对着客户端说明核过的七条）。
    // 取材规则：**只声明 ACR 自己也判的那些**——真机上没有"能不能放"的门的动作一律不加前提，加了就是无中生有。
    //
    // 这里钉的是**声明本身**，不是判定结果：少挂一条这条动作就比 ACR 更宽松，而且没有任何别的东西会红。
    // `refulgent-arrow` / `shadowbite` 那两条是"鹰眼**或**纷乱箭"——只判鹰眼会让"纷乱箭→辉煌箭"这条
    // 真机联动在模拟器里永远走不到（客户端说明原文："发动条件：鹰眼或纷乱箭状态中"）。
    // **不为了让它变绿而删前提，也不为了让它变真而编一个状态出来。**
    [Fact]
    public void PreconditionsMatchTheSourcedTable()
    {
        Assert.Null(Spec(98).Preconditions);   // 绝大多数动作没有前提：不给它们付列表分配

        // Pitch Perfect 有两条前提：Wanderer's Minuet 在唱，且至少 1 层 Repertoire（它消耗全部层数）。
        var pitchPerfect = Spec(7404).Preconditions!;
        Assert.Equal(2, pitchPerfect.Count);
        Assert.Contains(SimulatedSkillCondition.ActiveSongIs(BardSong.WanderersMinuet), pitchPerfect);
        Assert.Contains(SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 1), pitchPerfect);
        AssertGuardedBy(7409, SimulatedSkillCondition.OwnsAnyStatus(3861, 128));   // 鹰眼或纷乱箭
        AssertGuardedBy(16494, SimulatedSkillCondition.OwnsAnyStatus(3861, 128));  // 鹰眼或纷乱箭（与 refulgent-arrow 同一条）
        AssertGuardedBy(16496, SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 20));
        AssertGuardedBy(25784, SimulatedSkillCondition.OwnsStatus(2692));  // Blast Arrow Ready
        AssertGuardedBy(36976, SimulatedSkillCondition.OwnsStatus(3862));  // Resonant Arrow Ready
        AssertGuardedBy(36977, SimulatedSkillCondition.OwnsStatus(3863));  // Radiant Encore Ready
        AssertGuardedBy(25785, SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.CodaCount, 1));  // 尾声 ≥ 1 种

        // 一共就这八条：数一遍，免得"顺手多挂一条"或"少挂一条"看不出来。
        Assert.Equal(8, SimulatedActionSpecs.BardDefaults.Count(spec => spec.Preconditions is { Count: > 0 }));
    }

    // ── 世界状态初始化面：把场景铺到战斗中途（Task 7）────────────────────
    //
    // 没有这一面，场景只能从"开场那一秒"推演，于是所有以"爆发刚打完 / 打了一会儿之后"为前提的
    // 规则在模拟器里根本摆不出来。已过去量**必须能指定**：它是"爆发刚打完"与"打完 20 秒之后"
    // 之间**唯一**的区别，而这两件事在"哪些技能就绪"上是相反的答案。

    [Fact]
    public void SetupCanParkAnActionMidRecast()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(101) with { RecastMs = 120_000 });   // raging-strikes

        world.PutOnRecast(101, 30_000);
        Assert.False(world.IsReady(101));
        Assert.Equal(90_000f, world.GetCooldownMs(101), 1f);      // 还要 90 秒

        world.PutOnRecast(101, 120_000);
        Assert.True(world.IsReady(101));                          // 铺成"早就转好了"
    }

    // 铺进去的就是 `Advance` 推的那一条时间轴上的一段，不是另记一本账。
    [Fact]
    public void SetupParkedRecastAgesOnTheSameTimeline()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(101) with { RecastMs = 120_000 });
        world.PutOnRecast(101, 30_000);

        world.Advance(60_000);
        Assert.False(world.IsReady(101));                         // 一共过去 90 秒，还差 30 秒

        world.Advance(30_000);
        Assert.True(world.IsReady(101));
    }

    // 钳位两侧都过一遍：超出总时长钳成"早就转好了"（场景说"铺得尽可能久"是一句正当的话，不该抛），
    // 负数钳成"刚打出去"。充能层数是从这一份 Elapsed 里算出来的，不是为铺中间态另开的一个字段。
    [Fact]
    public void SetupParkedElapsedIsClampedToTheRecastRange()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(110) with { RecastMs = 15_000, Charges = 3 });   // bloodletter

        world.PutOnRecast(110, 999_999);
        Assert.True(world.IsReady(110));
        Assert.Equal(3u, world.CurrentCharges(110));

        world.PutOnRecast(110, 30_000);                           // 攒了两层：已经能按，还剩一层没攒
        Assert.Equal(2u, world.CurrentCharges(110));
        Assert.Equal(0f, world.GetCooldownMs(110));

        world.PutOnRecast(110, -5_000);
        Assert.Equal(0u, world.CurrentCharges(110));
        Assert.Equal(15_000f, world.GetCooldownMs(110));
    }

    // 道具那侧的读数在 `_itemRecasts`（帧的药水条目也读它）。它的"转好了"是**不留记录**，
    // 不是留一条"剩余 0"的记录——留着的话 `RecastActive` 与"剩余 0"两个读数会互相打架。
    [Fact]
    public void SetupCanParkAnItemMidRecast()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Item(49235));           // 30 秒的爆发药
        world.SetPotionItemId(49235);

        world.PutItemOnRecast(49235, 10_000);
        var parked = world.ReadItemState(49235);
        Assert.True(parked.RecastActive);
        Assert.Equal(20_000f, parked.RecastRemainingMs);

        // 帧里的药水条目读的是同一份状态：铺中间态对作者侧可见。
        var entries = new[] { new ActionSamplerEntry(new("potion"), 0, (byte)ActionKind.Potion, (byte)ActionTargetCompatibility.Self, false) };
        var states = new ActionStateSnapshot[1];
        Assert.True(world.TryCopyActionStates(entries, states, out _));
        Assert.Equal(20_000L, states[0].CooldownRemainingMs);
        Assert.False(states[0].IsUsable);

        world.PutItemOnRecast(49235, 999_999);
        var ready = world.ReadItemState(49235);
        Assert.False(ready.RecastActive);
        Assert.Equal(0f, ready.RecastRemainingMs);
    }

    // 铺的是**状态**，不是**历史**：世界不会因此声称这个动作被提交过。于是基于历史的读数
    //（ACR 侧的 `FrameQuery.RecentlyUsedAction`）在铺出来的环境里读不到那一段——这是可预期的差异，
    // 记在 `AGENTS.md` 里。
    [Fact]
    public void SetupDoesNotFabricateActionHistory()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(101));
        world.Declare(SimulatedActionSpec.Item(49235));
        var before = world.ActionRequests;
        world.ReadActionSequence();                               // 首次读只播种，之后的"推进"才算发生过动作

        world.PutOnRecast(101, 1_000);

        Assert.Equal(before, world.ActionRequests);               // 铺的是状态，不是历史
        Assert.Equal(0u, world.LastActionId);
        Assert.False(world.ReadActionSequence().Advanced);

        // 道具那条路同一个不变式：两张复唱表都是状态，提交计数与动作序号都不动。
        world.PutItemOnRecast(49235, 1_000);
        Assert.Equal(before, world.ActionRequests);
        Assert.False(world.ReadActionSequence().Advanced);
    }

    // 未声明的 id 当场抛，不静默 no-op：铺进一个没有任何读法会读的地方，就是最坏的那种模拟
    //（"什么都没做但看起来做了"）。动作与道具两侧各一条，加上"类别对不上"的两条。
    [Fact]
    public void SetupRefusesUndeclaredActions()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(101));
        world.Declare(SimulatedActionSpec.Item(49235));

        Assert.Throws<InvalidOperationException>(() => world.PutOnRecast(999999, 1_000));
        Assert.Throws<InvalidOperationException>(() => world.PutItemOnRecast(999999, 1_000));

        // 类别也要对得上：动作的复唱铺进 `_recasts`，道具的铺进 `_itemRecasts`，两张表各有各的读法。
        Assert.Throws<InvalidOperationException>(() => world.PutItemOnRecast(101, 1_000));
        Assert.Throws<InvalidOperationException>(() => world.PutOnRecast(49235, 1_000));
    }

    // ── 状态施加：带条件的列表（量谱与推演变更 Task 1）────────────────────
    //
    // 状态从"一个动作至多挂一条"升成"一份可带条件的列表"。两个已经查实的需要：
    // Iron Jaws 要**同时刷新毒与风两条 DoT**（ACR 的 `GcdDotRules.IronJawsRefreshDue` 要求两条都在），
    // Apex Arrow 的 Blast Arrow Ready **只在灵魂之声 ≥ 80 时授予**。条件判定复用世界既有的 `ConditionMet`
    // ——与可用性前提是同一份，不另写一遍。

    // 三个量谱夹具，与既有的 `NoSong`（"可用性前提"一节）一起供本文件后续任务共用，定义一次。
    // 刻意让"有歌那一份"与世界的 DefaultGauge 逐字段不同——DefaultGauge 是
    // Wanderer's Minuet / 30_000 / 诗心 2 / 灵魂之声 80，夹具若与它相同，断言就分不出
    // "场景铺了"与"世界本来就是"。
    private static readonly JobGaugePayload SongUp30s =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 30_000, 2, 50,
            BardCoda.None, BardCoda.None, BardCoda.None));             // 有歌 / 30_000 / 诗心 2 / 灵魂之声 50
    private static readonly JobGaugePayload RichGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 30_000, 1, 90,
            BardCoda.None, BardCoda.None, BardCoda.None));             // 灵魂之声 90：接近上限，用来钉钳制
    private static readonly JobGaugePayload LowSoulVoiceGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 20,
            BardCoda.None, BardCoda.None, BardCoda.None));             // 灵魂之声 20：够放 Apex Arrow，不够给 Blast Arrow Ready

    // 无条件的条目必须真的挂上：列表里混进条件机制之后，最容易坏的就是"没写条件"这一档
    // ——被当成"条件不成立"挡掉的话，自身 buff 永远挂不上，而且没有任何别的东西会红。
    [Fact]
    public void UnconditionedStatusAlwaysApplies()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(3558) with {
            AppliedStatuses = [new SimulatedAppliedStatus(3861, 30_000)],
        });
        Assert.True(world.TryUseAction(3558, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);
        Assert.True(OwnsStatus(world, 1, 3861));
    }

    // Apex Arrow → Blast Arrow Ready 的形状：条件只管**这条状态挂不挂**，不管动作成不成功
    // ——灵魂之声不够时动作照打（它自己的前提是 ≥ 20，那是另一回事），状态不挂。
    [Fact]
    public void ConditionedStatusIsGatedByItsOwnCondition()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(3558) with {
            AppliedStatuses = [new SimulatedAppliedStatus(2692, 30_000,
                Condition: SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 80))],
        });

        world.SetGauge(NoSong);                              // 灵魂之声 0 → 条件不成立
        Assert.True(world.TryUseAction(3558, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);
        Assert.False(OwnsStatus(world, 1, 2692));            // 动作成功，状态没挂

        world.SetGauge(RichGauge);                           // 灵魂之声 90 → 条件成立
        world.Advance(60_000);                               // 让它复唱转好
        Assert.True(world.TryUseAction(3558, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);
        Assert.True(OwnsStatus(world, 1, 2692));
    }

    // Iron Jaws 的形状：一发同时刷两条 DoT。单值字段时代只能刷一条，于是"被选中却不刷新"，
    // 两条 DoT 照常留在刷新窗口里，下一发还是 Iron Jaws。
    [Fact]
    public void TwoStatusesApplyFromOneAction()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(3560) with {
            AppliedStatuses = [new SimulatedAppliedStatus(1200, 30_000), new SimulatedAppliedStatus(1201, 30_000)],
        });
        world.SetEntities([Dummy(7)]);                       // 裸世界里目标 7 没有实体，先铺上（玩家 id 1 才有豁免支）
        Assert.True(world.TryUseAction(3560, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        Assert.True(OwnsStatus(world, 7, 1200));
        Assert.True(OwnsStatus(world, 7, 1201));
    }

    // `RefreshOnly`：目标身上**没有**这条状态时不施加，已经有才刷新。Iron Jaws 就是这一档
    // （真机只续已有的狂风蚀箭/烈毒咬箭，没有的那条不铺）。以前没有这一档，模拟器给"没 DoT 时打 Iron Jaws"
    // 白送两条 45 秒 DoT，训练出来的策略把它学成了起手，而真机上那一发只有 100 威力（设计文档 §29.5）。
    [Fact]
    public void RefreshOnlyStatusAppliesOnlyWhenItIsAlreadyPresent()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(3560) with {
            AppliedStatuses = [
                new SimulatedAppliedStatus(1200, 45_000, Potency: 20f, RefreshOnly: true),
                new SimulatedAppliedStatus(1201, 45_000, Potency: 25f, RefreshOnly: true),
            ],
        });
        world.Declare(SimulatedActionSpec.Gcd(7406) with {
            AppliedStatuses = [new SimulatedAppliedStatus(1200, 45_000, Potency: 20f)],
        });
        world.SetEntities([Dummy(7)]);

        // 一条 DoT 都没有：Iron Jaws 打得出去，但一条都不铺。
        Assert.True(world.TryUseAction(3560, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        Assert.False(OwnsStatus(world, 7, 1200));
        Assert.False(OwnsStatus(world, 7, 1201));

        // 先用普通 DoT 动作铺上 1200，再打 Iron Jaws：只续 1200，1201 仍然不铺。
        world.Advance(3_000);
        Assert.True(world.TryUseAction(7406, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        Assert.True(OwnsStatus(world, 7, 1200));
        Assert.False(OwnsStatus(world, 7, 1201));

        world.Advance(10_000);
        Assert.Equal(35_000, StatusRemaining(world, 7, 1200));
        Assert.True(world.TryUseAction(3560, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        Assert.Equal(45_000, StatusRemaining(world, 7, 1200));   // 刷回满时长
        Assert.False(OwnsStatus(world, 7, 1201));
    }

    // DoT 是**两份快照**：增伤倍率之外，暴击/直击的发动率也在施加那一刻锁住。
    // 真机上战斗之声（141，+20% 直击）里挂上去的 DoT，buff 到期之后每跳仍然吃这 20%。
    // 判据用两个世界的**比值**而不是绝对数：唯一差别是挂 DoT 时有没有战斗之声。
    // 7 跳全吃 = 1.05（新行为）；只有前 6 跳吃 = 1.0429（旧的"每跳按当下率重判"）。
    [Fact]
    public void DotTicksKeepTheHitRatesSnapshottedWhenTheDotWasApplied()
    {
        static SimulatedCombatWorld Build()
        {
            var world = new SimulatedCombatWorld();
            world.DeclareRateModifiers(new SimulatedRateModifier(
                SimulatedSkillCondition.OwnsStatus(141), DirectHitRateBonus: 0.20));
            // 战斗之声：20 秒、挂自己（141 是自身 buff）。
            world.Declare(SimulatedActionSpec.Ogcd(999) with {
                AppliedStatuses = [new SimulatedAppliedStatus(141, 20_000, Side: SimulatedStatusSide.Self)],
            });
            world.Declare(SimulatedActionSpec.Gcd(7407) with {
                AppliedStatuses = [new SimulatedAppliedStatus(1201, 45_000, Potency: 25f)],
            });
            world.SetEntities([Dummy(7)]);
            return world;
        }

        var buffed = Build();
        Assert.True(buffed.TryUseAction(999, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);
        // 让动画锁过去再上 DoT（oGCD 与 GCD 同一瞬间提交会被锁挡住）。
        buffed.Advance(1_000);
        Assert.True(buffed.TryUseAction(7407, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        var plain = Build();
        plain.Advance(1_000);
        Assert.True(plain.TryUseAction(7407, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        // 再跑 21 秒：DoT 共 7 跳（1+3 … 1+21 秒），最后一跳时战斗之声（20 秒）已经到期。
        buffed.Advance(21_000);
        plain.Advance(21_000);
        Assert.Equal(7, buffed.DamageEvents);
        Assert.Equal(7, plain.DamageEvents);
        var ratio = buffed.TotalExpectedDamage / plain.TotalExpectedDamage;
        Assert.InRange(ratio, 1.049, 1.051);
    }

    // 每条动作只挂一条前提，且就是那一条——载荷也要逐字对上，只判"有前提"分不出挂错了哪条。
    private static void AssertGuardedBy(uint actionId, SimulatedSkillCondition expected) =>
        Assert.Equal(expected, Assert.Single(Spec(actionId).Preconditions!));

    private static SimulatedActionSpec Spec(uint actionId) =>
        SimulatedActionSpecs.BardDefaults.First(s => s.ActionId == actionId);

    // 门的两侧各断言一次：门以下停在原形态，达到门解析成升级形态。
    private static void AssertUpgrade(uint from, uint to, byte atLevel)
    {
        var upgraded = Spec(to);
        Assert.Equal(from, upgraded.CanonicalId);           // 边只有一个源头：升级形态指回低级形态
        Assert.Equal(atLevel, upgraded.Level);              // 学会门
        Assert.Equal(atLevel, upgraded.ReplacementMinLevel);// 替换门（与学会门同值，这一跳随 trait 一起来）
        Assert.Equal(0u, Spec(from).ReplacementInto);       // 低级形态只是一条普通条目，不带边

        var world = new SimulatedCombatWorld();
        world.DeclareRange(SimulatedActionSpecs.BardDefaults);

        world.SetPlayerLevel((byte)(atLevel - 1));
        Assert.Equal(from, world.CheckActionChange(from));

        world.SetPlayerLevel(atLevel);
        Assert.Equal(to, world.CheckActionChange(from));
    }

    // 一个可打的目标：敌对、可选中、没死、有血量。照抄 `SimulatedCombatWorldTests` 的同名 helper——
    // 提交给 `ForObjectId(7)` 的用例必须先铺实体（`TryReadLiveEntity` 只对玩家 objectId 有豁免支）。
    private static SimEntity Dummy(ulong objectId, uint hp = 10_000) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, hp, hp, null, null, null), "Training Dummy");

    // 世界的 `OwnsStatus(uint)` 是私有的（条件判定内部用）。测试要问"某对象身上有某状态"就走公开的
    // 状态表读数，**不新造读数**。判据：挂载目标是指定对象、状态 id 对上；不查施加者——本文件的用例里
    // 状态全部由玩家经 `TryUseAction` 施加，施加者恒为玩家（要分施加者的用例在
    // `OwnsStatusRequiresThePlayerAsTheSource`，那边直接铺 `SetStatuses`）。
    private static bool OwnsStatus(SimulatedCombatWorld world, ulong targetObjectId, uint statusId)
    {
        Span<StatusSnapshot> buffer = stackalloc StatusSnapshot[16];
        if (!world.TryCopyStatuses(buffer, out var count)) return false;
        for (var index = 0; index < count; index++)
            if (buffer[index].TargetObjectId == targetObjectId && buffer[index].StatusId == statusId)
                return true;
        return false;
    }

    // 同一条状态表读法的另一半：问"还剩多少毫秒"（`RefreshOnly` 的刷新语义要看得见时长）。
    // 没有这条状态（或读数缺失）返回 -1——不能拿 0 顶替，0 是"正要到期"的合法值。
    private static long StatusRemaining(SimulatedCombatWorld world, ulong targetObjectId, uint statusId)
    {
        Span<StatusSnapshot> buffer = stackalloc StatusSnapshot[16];
        if (!world.TryCopyStatuses(buffer, out var count)) return -1;
        for (var index = 0; index < count; index++)
            if (buffer[index].TargetObjectId == targetObjectId && buffer[index].StatusId == statusId)
                return buffer[index].RemainingMs ?? -1;
        return -1;
    }
}
