using AEAssist4.BardAI.Trainer.Analysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 缺口队列的口径：逐发折算的"可无损扣住"与"只能相位搬移"两列、什么时候算可咎责、排序为什么可复现。
///
/// <para>
/// 这里<b>不建世界、不跑策略</b>：喂进去的是手写的库存快照与施放序列（或直接构造行），
/// 断言的是队列吐出来的数字与那句话。真实 episode 跑道上的读数在
/// <see cref="WindowInventoryEpisodeTests"/>，账本本身的算术在 <see cref="WindowInventoryMathTests"/>。
/// </para>
/// <para>
/// 时点一律由产品事实推出来（攒层区 = <c>cap × per</c>、单层复唱 = <c>per</c>），不在这里抄一份毫秒数：
/// 表改了，这些边界应该跟着动，只有算式错了才会红。
/// </para>
/// </summary>
public class WindowInventoryGapTests
{
    // 猛者之击的施放 id：账用它开窗（状态时长从事实表读，20 秒）。
    private const uint RagingStrikesCast = 101u;

    // 碎心箭的施放 id：账用它数窗间/窗内花掉几次，缺口行用它判"这一发能不能无损扣住"。
    private const uint HeartbreakCast = 36_975u;

    // 九天连箭的施放 id：单充能动作，只能相位搬移。
    private const uint EmpyrealCast = 3_558u;

    [Fact]
    public void Gap_SpendOutsideZero_CannotBankAnythingEvenWhenTheHeadHadRoom()
    {
        // 窗间一层都没花，账却仍报 headroom：这是"施放早于采样落地"那类账（世界允许 500 ms 提前接受，
        // 于是层数在两次采样之间归零、又长回来）。没有可观测的消费，就没有可攒的层数。
        var ledger = Ledger(
            secondWindowStartMs: 100_000,
            heartbreakTimeline: [(0, 0), (21_000, 0), (30_000, 3), (100_000, 0)],
            casts: []);

        var row = GapOf(ledger, "heartbreak-shot", windowIndex: 1);

        Assert.Equal(0, row.SpentOutside);
        Assert.Equal(InventoryKind.Headroom, row.Kind);
        Assert.Equal(0, row.BankableCharges);
        Assert.Equal(0, row.PhaseShiftable);
        Assert.False(row.Actionable);
        Assert.Contains("could have been banked losslessly", row.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void Gap_WindowLeadInsideTheChargeZone_BanksTheWholeHeadroom()
    {
        // 窗间隔 20 秒 < 可无损宽度（c = 1 时 (cap − 1) × per = 30 秒）：五发本来都省得下，
        // 可攒层数因此就是缺口本身（"本可攒满"），被上限截住——所以截断前的计数单独留在 `BankableRaw`。
        var ledger = Ledger(
            secondWindowStartMs: 41_000,
            heartbreakTimeline: [(0, 1), (21_000, 1), (41_000, 0)],
            casts: [(25_000, HeartbreakCast), (30_000, HeartbreakCast), (34_000, HeartbreakCast),
                (37_000, HeartbreakCast), (39_000, HeartbreakCast)]);

        var row = GapOf(ledger, "heartbreak-shot", windowIndex: 1);

        Assert.Equal(InventoryKind.Headroom, row.Kind);
        Assert.True(row.WindowLeadMs <= row.ChargeZoneMs!.Value);
        Assert.Equal(row.Headroom!.Value, row.BankableCharges);
        Assert.True(row.BankableRaw > row.BankableCharges);
        Assert.Equal(0, row.PhaseShiftable);
        Assert.True(row.Actionable);

        // 这条真实账本路径上，窗长 20 秒、窗内一格没花：格数不是瓶颈，可兑现等于毛额。
        Assert.True(row.WeaveSlotsEstimate > 0);
        Assert.True(row.SpareWeaveSlots > 0);
        Assert.Equal(row.GrossPotencyAtStake!.Value, row.DeliverablePotencyAtStake!.Value, 3);
    }

    [Fact]
    public void Gap_HeadroomZero_BanksNothing()
    {
        // 窗头本来就满：没有缺口，可攒层数是 0，哪怕窗间花了很多次。
        var ledger = Ledger(
            secondWindowStartMs: 41_000,
            heartbreakTimeline: [(0, 1), (21_000, 1), (41_000, 3)],
            casts: [(25_000, HeartbreakCast), (30_000, HeartbreakCast), (39_000, HeartbreakCast)]);

        var row = GapOf(ledger, "heartbreak-shot", windowIndex: 1);

        Assert.Equal(InventoryKind.Full, row.Kind);
        Assert.Equal(0, row.Headroom!.Value);
        Assert.Equal(0, row.BankableCharges);
        Assert.Equal(0, row.PhaseShiftable);
        Assert.False(row.Actionable);
        Assert.Contains("already full", row.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void Gap_SpendBeforeTheChargeZone_IsNotBankable()
    {
        // 窗间隔 79 秒、攒层区 45 秒：缺口前 34 秒不在区内，那里的消费照打不亏（充能会溢出）。
        var ledger = Ledger(
            secondWindowStartMs: 100_000,
            heartbreakTimeline: [(0, 1), (21_000, 1), (100_000, 0)],
            casts: [(22_000, HeartbreakCast), (24_000, HeartbreakCast), (26_000, HeartbreakCast),
                (28_000, HeartbreakCast), (30_000, HeartbreakCast)]);

        var row = GapOf(ledger, "heartbreak-shot", windowIndex: 1);

        Assert.Equal(5, row.SpentOutside);
        Assert.True(row.WindowLeadMs > row.ChargeZoneMs!.Value);
        Assert.Equal(0, row.BankableCharges);
        Assert.False(row.Actionable);
    }

    [Fact]
    public void Gap_OnlyTheSpendInsideTheChargeZone_IsCounted()
    {
        // 同样的 5 次消费，前 3 次离窗头太远、后 2 次在可无损区内：可攒层数就是区内那 2 次
        // （且不超过缺口）。池子在每一次消费前都还有 1 层——充能动作读到 c = 0 是不成立的。
        var resource = ResourceOf("heartbreak-shot");
        var widthMs = (resource.Cap - 1) * InventoryChargeZone.RecastMsOf(resource.Slot);
        var ledger = Ledger(
            secondWindowStartMs: 100_000,
            heartbreakTimeline: [(0, 1), (21_000, 1), (100_000, 0)],
            casts: [(22_000, HeartbreakCast), (30_000, HeartbreakCast), (40_000, HeartbreakCast),
                (70_000, HeartbreakCast), (90_000, HeartbreakCast)]);

        var row = GapOf(ledger, "heartbreak-shot", windowIndex: 1);
        var zoneStartMs = row.WindowStartMs - widthMs;
        var expected = 2;

        Assert.Equal(expected, row.BankableCharges);
        Assert.Equal(expected, row.BankableRaw);
        Assert.True(zoneStartMs > row.WindowStartMs - row.WindowLeadMs);
        Assert.True(row.Actionable);

        // 那句话要把算式写出来：几次消费、消费前的层数、真实宽度。
        Assert.Contains("2 charge(s)", row.Why, StringComparison.Ordinal);
        Assert.Contains("c = 1 of 3", row.Why, StringComparison.Ordinal);
        Assert.Contains(widthMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
            row.Why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Gap_TheChargeCountAtTheCastSetsTheBankableBoundary(int heldCharges)
    {
        // 判据的宽度是 (cap − c) × per，c 是"这一发消费**之前**"读到的那一层：c = 1 时 30000、
        // c = 2 时 15000。离窗头正好这么远的那一发算省得下，再往前 1 毫秒就不算——
        // 判据按发算，不是"整段窗间都在区内"。
        //
        // c = 0 这一档在这里不作为边界出现：充能动作读到的消费前层数恒 ≥ 1
        // （`WindowInventoryEpisodeTests` 在真实 episode 数据上钉这条不变量），
        // 所以最宽的实测宽度只有 (cap − 1) × per。
        var resource = ResourceOf("heartbreak-shot");
        var perMs = InventoryChargeZone.RecastMsOf(resource.Slot);
        var cap = resource.Cap;
        var widthMs = (cap - heldCharges) * perMs;
        const long windowStartMs = 100_000;
        var atBoundary = windowStartMs - widthMs;

        var ledger = Ledger(
            windowStartMs,
            timeline: [(0, heldCharges, 0), (21_000, heldCharges, 0), (atBoundary - 1, heldCharges, 0),
                (atBoundary, heldCharges, 0), (windowStartMs, 0, 0)],
            casts: [(21_500, HeartbreakCast), (atBoundary - 1, HeartbreakCast), (atBoundary, HeartbreakCast)]);

        var row = GapOf(ledger, "heartbreak-shot", windowIndex: 1);

        Assert.Equal(InventoryKind.Headroom, row.Kind);
        Assert.Equal(1, row.BankableCharges);
        Assert.Equal(1, row.BankableRaw);
        Assert.Equal(0, row.PhaseShiftable);
        Assert.True(row.Actionable);

        // 那句要写出真实宽度与当时的 c，而不是 c = 0 那个退化宽度。
        Assert.Contains($"c = {heldCharges} of {cap}", row.Why, StringComparison.Ordinal);
        Assert.Contains(
            widthMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
            row.Why,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Gap_OneChargeInThePool_NarrowsTheBankableWindowToCapMinusOneTimesRecast()
    {
        // c = 1：池子里还留着一层，可无损扣住的区间只剩 (cap − 1) × per。
        // 同样的窗间消费，只因为那一发消费时的层数不同，结果就从"省得下"变成"省不下"。
        var resource = ResourceOf("heartbreak-shot");
        var zoneMs = InventoryChargeZone.ZoneMsOf(resource, resource.Cap)!.Value;
        var perMs = InventoryChargeZone.RecastMsOf(resource.Slot);
        const long windowStartMs = 100_000;
        var atBoundary = windowStartMs - (zoneMs - perMs);

        var ledger = Ledger(
            windowStartMs,
            timeline: [(0, 0, 0), (21_000, 0, 0), (atBoundary - 1, 1, 0), (atBoundary, 1, 0),
                (windowStartMs, 0, 0)],
            casts: [(21_500, HeartbreakCast), (atBoundary - 1, HeartbreakCast), (atBoundary, HeartbreakCast)]);

        var row = GapOf(ledger, "heartbreak-shot", windowIndex: 1);

        Assert.Equal(InventoryKind.Headroom, row.Kind);
        Assert.True(row.ChargeZoneMs!.Value > zoneMs - perMs);
        Assert.Equal(1, row.BankableCharges);
        Assert.True(row.Actionable);
    }

    [Fact]
    public void Gap_FullPool_BanksNothingEvenOneMillisecondBeforeTheWindowHead()
    {
        // c = cap：池子已经封顶，扣住那一发不会让复唱转得更久（宽 0），所以离窗头再近也省不下。
        const long windowStartMs = 100_000;

        var ledger = Ledger(
            windowStartMs,
            timeline: [(0, 3, 0), (21_000, 3, 0), (22_000, 3, 0), (windowStartMs - 1, 3, 0),
                (windowStartMs, 2, 0)],
            casts: [(21_500, HeartbreakCast), (22_000, HeartbreakCast), (windowStartMs - 1, HeartbreakCast)]);

        var row = GapOf(ledger, "heartbreak-shot", windowIndex: 1);

        Assert.Equal(InventoryKind.Headroom, row.Kind);
        Assert.Equal(0, row.BankableCharges);
        Assert.Equal(0, row.PhaseShiftable);
        Assert.False(row.Actionable);
    }

    [Fact]
    public void Gap_SingleChargeAction_IsNeverBankableButCanBePhaseShifted()
    {
        // 九天连箭 cap = 1：就绪时必然 c = 1，可无损宽度恒为 0；落在 [W − per, W) 的窗间消费
        // 只算相位搬移——扣住只是把下一次就绪整体后移，净收益未知。
        var resource = ResourceOf("empyreal-arrow");
        var perMs = InventoryChargeZone.RecastMsOf(resource.Slot);
        const long windowStartMs = 100_000;
        var insideMs = windowStartMs - (perMs / 2);
        var outsideMs = windowStartMs - perMs - 1;

        var ledger = Ledger(
            windowStartMs,
            timeline: [(0, 0, 1), (21_000, 0, 1), (outsideMs, 0, 1), (insideMs, 0, 1), (windowStartMs, 0, 0)],
            casts: [(outsideMs, EmpyrealCast), (insideMs, EmpyrealCast)]);

        var row = GapOf(ledger, "empyreal-arrow", windowIndex: 1);

        Assert.Equal(0, row.BankableCharges);
        Assert.Equal(1, row.PhaseShiftable);
        Assert.Equal(GapWhy.PhaseShiftKind, row.Kind);
        Assert.False(row.Actionable);
        Assert.Contains("not lossless", row.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void Gap_PhaseShiftNet_IsALossAndIsNeverCountedAsUpside()
    {
        // 单充能动作扣住 = 少打一发（−pot）+ 那一发吃窗内倍率（+pot × (f − 1)），净 = pot × (f − 2) < 0。
        // 这一列读的是"扣住要付多少"：符号反了就会把亏的一笔写成能收回来的上行空间。
        var resource = ResourceOf("empyreal-arrow");
        var perMs = InventoryChargeZone.RecastMsOf(resource.Slot);
        const long windowStartMs = 100_000;
        var insideMs = windowStartMs - (perMs / 2);

        var ledger = Ledger(
            windowStartMs,
            timeline: [(0, 0, 1), (21_000, 0, 1), (insideMs, 0, 1), (windowStartMs, 0, 0)],
            casts: [(insideMs, EmpyrealCast)]);

        var row = GapOf(ledger, "empyreal-arrow", windowIndex: 1);

        Assert.Equal(1, row.PhaseShiftable);
        Assert.Equal(1, row.PhaseShiftRaw);
        Assert.False(row.Actionable);

        Assert.NotNull(row.PotencyPerCast);
        Assert.NotNull(row.WindowMultiplier);
        var potency = row.PotencyPerCast!.Value;
        var factor = row.WindowMultiplier!.Value;
        Assert.True(factor > 1f, $"the window should carry a multiplier, got {factor}");

        var net = row.PhaseShiftNetPotencyAtStake;
        Assert.NotNull(net);
        var expected = row.PhaseShiftable * ((potency * (factor - 1f)) - potency);
        Assert.Equal(expected, net!.Value, 3);
        Assert.True(net!.Value < 0f, $"holding must cost a cast, got {net}");
    }

    [Fact]
    public void Gap_MoreBankableCastsThanHeadroom_IsTruncatedToTheHeadroom()
    {
        // 5 发都落在可无损区内（c = 1 ⇒ 宽 (cap − 1) × per = 30000），但窗头只缺 2 层：
        // 可攒层数截到缺口（`BankableCharges`），未截断的计数留在 `BankableRaw`；
        // 相位搬移同样是 0（多充能动作）。
        var resource = ResourceOf("heartbreak-shot");
        var widthMs = (resource.Cap - 1) * InventoryChargeZone.RecastMsOf(resource.Slot);
        const long windowStartMs = 100_000;

        List<(long AtMs, int Heartbreak, int Empyreal)> timeline = [(0, 1, 0), (21_000, 1, 0)];
        List<(long AtMs, uint GameId)> casts = [];
        for (var index = 0; index < 5; index++)
        {
            var atMs = windowStartMs - (widthMs / 2) + (index * 1_000);
            timeline.Add((atMs, 1, 0));
            casts.Add((atMs, HeartbreakCast));
        }

        timeline.Add((windowStartMs, 1, 0));

        var row = GapOf(Ledger(windowStartMs, [.. timeline], [.. casts]), "heartbreak-shot", windowIndex: 1);

        Assert.Equal(InventoryKind.Headroom, row.Kind);
        Assert.Equal(row.Headroom!.Value, row.BankableCharges);
        Assert.Equal(5, row.BankableRaw);
        Assert.True(row.BankableRaw > row.BankableCharges);
        Assert.True(row.SpentOutside > row.BankableCharges);
        Assert.Equal(0, row.PhaseShiftable);
        Assert.True(row.Actionable);
    }

    [Fact]
    public void Gap_Deliverable_IsCappedByTheSlotsTheWindowCanSpareForTheBankedCharges()
    {
        // 窗内只剩一格、可无损扣住三层：可兑现因此是 1 × pot × (f − 1)，
        // 而毛额仍按三层算（3 × pot × (f − 1)）。
        var row = PricedRow(bankable: 3, spareWeaveSlots: 1, potency: 180f, factor: 1.2f);

        Assert.Equal(180f * 0.2f, row.DeliverablePotencyAtStake!.Value, 3);
        Assert.Equal(3f * 180f * 0.2f, row.GrossPotencyAtStake!.Value, 3);
        Assert.True(row.DeliverablePotencyAtStake < row.GrossPotencyAtStake);
    }

    [Fact]
    public void Gap_Deliverable_EqualsGrossWhenTheWindowCanFitEveryBankedCharge()
    {
        // 窗内还剩 6 格、可无损扣住 2 层：格数不是瓶颈，可兑现就是毛额。
        var row = PricedRow(bankable: 2, spareWeaveSlots: 6, potency: 180f, factor: 1.25f);

        Assert.Equal(2f * 180f * 0.25f, row.DeliverablePotencyAtStake!.Value, 3);
        Assert.Equal(row.GrossPotencyAtStake!.Value, row.DeliverablePotencyAtStake.Value, 3);
    }

    [Fact]
    public void Gap_Deliverable_IsZeroWhenEverySlotInsideTheWindowIsAlreadySpent()
    {
        // 窗内已经花掉的格数把余格吃满：可兑现是 0（真实读数：这一窗一格也腾不出来），不是 null。
        var row = PricedRow(bankable: 3, spareWeaveSlots: 0, potency: 180f, factor: 1.2f);

        Assert.Equal(0f, row.DeliverablePotencyAtStake!.Value, 3);
        Assert.True(row.GrossPotencyAtStake > 0f);
    }

    [Fact]
    public void Gap_OtherOgcdsInsideTheSameWindow_ShrinkTheSpareSlotsAndTheDeliverable()
    {
        // 同一窗里的其它 oGCD 也在抢格：20 秒窗 16 格 − 4 件排班 = 12 格，再打 10 发九天连箭，
        // spare 只剩 2；可无损扣住 3 层却只腾得出 2 格，可兑现因此是毛额的 2/3。
        // 这一条走 `GapQueue.Build` 的真实构造路径（账本 → 行），不是手搓 GapRow——
        // 手搓行的字段可以自洽，这条要钉的是"施放序列真的被数进了占用"。
        var row = GapOf(
            Ledger(
                secondWindowStartMs: 41_000,
                heartbreakTimeline: [(0, 1), (21_000, 1), (41_000, 0)],
                casts:
                [
                    (25_000, HeartbreakCast), (30_000, HeartbreakCast), (34_000, HeartbreakCast),
                    (42_000, EmpyrealCast), (43_000, EmpyrealCast), (44_000, EmpyrealCast),
                    (45_000, EmpyrealCast), (46_000, EmpyrealCast), (47_000, EmpyrealCast),
                    (48_000, EmpyrealCast), (49_000, EmpyrealCast), (50_000, EmpyrealCast),
                    (51_000, EmpyrealCast),
                ]),
            "heartbreak-shot",
            windowIndex: 1,
            scenario: "crowded");

        Assert.Equal(3, row.BankableCharges);
        Assert.Equal(12, row.WeaveSlotsEstimate);
        Assert.Equal(10, row.OtherOgcdUsesInside);
        Assert.Equal(2, row.SpareWeaveSlots);
        Assert.True(row.DeliverablePotencyAtStake < row.GrossPotencyAtStake);
        Assert.Equal(row.GrossPotencyAtStake!.Value * 2f / 3f, row.DeliverablePotencyAtStake!.Value, 3);

        // 同一条账、只是窗里没打其它 oGCD：spare 12 够用，可兑现回到毛额；排序把它排前面。
        var roomy = GapOf(
            Ledger(
                secondWindowStartMs: 41_000,
                heartbreakTimeline: [(0, 1), (21_000, 1), (41_000, 0)],
                casts: [(25_000, HeartbreakCast), (30_000, HeartbreakCast), (34_000, HeartbreakCast)]),
            "heartbreak-shot",
            windowIndex: 1,
            scenario: "roomy");

        Assert.Equal(row.GrossPotencyAtStake!.Value, roomy.DeliverablePotencyAtStake!.Value, 3);

        var sorted = GapQueue.Sort([row, roomy]);
        Assert.Equal(["roomy", "crowded"], sorted.Select(sortedRow => sortedRow.Scenario));
    }

    [Fact]
    public void Gap_Sort_RanksByWhatTheWindowCanDeliverNotByTheGrossGap()
    {
        // 毛额大的行可能一格都腾不出来：主键必须是可兑现，否则队列会把打不出去的行排到队头。
        var rows = new[]
        {
            Row("alpha", gross: 100f, deliverable: 1f),
            Row("beta", gross: 10f, deliverable: 9f),
        };

        var sorted = GapQueue.Sort(rows);

        Assert.Equal(["beta", "alpha"], sorted.Select(row => row.Resource));
    }

    [Fact]
    public void Gap_Sort_PutsTheLargestStakeFirstAndNullsLast()
    {
        var rows = new[]
        {
            Row("alpha", 3f),
            Row("beta", null),
            Row("gamma", 5f),
            Row("delta", 5f),
            Row("epsilon", 1f),
        };

        var sorted = GapQueue.Sort(rows);

        Assert.Equal(["delta", "gamma", "alpha", "epsilon", "beta"], sorted.Select(row => row.Resource));

        // 排序是总序：同样的输入换个顺序进去，出来的队列逐位相同。
        var shuffled = new[] { rows[3], rows[1], rows[4], rows[2], rows[0] };
        Assert.Equal(
            sorted.Select(Describe),
            GapQueue.Sort(shuffled).Select(Describe));
    }

    [Fact]
    public void Gap_Sort_IgnoresThePhaseShiftColumnAndFallsBackToNames()
    {
        // 相位搬移那一列是"扣住要付多少"（负值）：拿它当次键等于把亏得最多的行排到最前。
        // 主键同分（这里全是 null）时只按资源字典序决定，负值大小不参与排序。
        var rows = new[]
        {
            Row("heartbreak-shot", gross: null, phaseShiftStake: -900f, windowIndex: 0),
            Row("sidewinder", gross: null, phaseShiftStake: -1f, windowIndex: 1),
            Row("empyreal-arrow", gross: null, phaseShiftStake: -500f, windowIndex: 2),
            Row("pitch-perfect", gross: null, phaseShiftStake: null, windowIndex: 3),
        };

        var sorted = GapQueue.Sort(rows);

        Assert.Equal(
            ["empyreal-arrow", "heartbreak-shot", "pitch-perfect", "sidewinder"],
            sorted.Select(row => row.Resource));

        var shuffled = new[] { rows[2], rows[0], rows[3], rows[1] };
        Assert.Equal(sorted.Select(Describe), GapQueue.Sort(shuffled).Select(Describe));
    }

    [Fact]
    public void Gap_Sort_IsStableAcrossWindowsOfTheSameResourceAndStake()
    {
        var rows = new[]
        {
            Row("heartbreak-shot", 10f, windowIndex: 2, scenario: "lindwurm"),
            Row("heartbreak-shot", 10f, windowIndex: 0, scenario: "free"),
            Row("heartbreak-shot", 10f, windowIndex: 1, scenario: "free"),
        };

        var sorted = GapQueue.Sort(rows);

        Assert.Equal([0, 1, 2], sorted.Select(row => row.WindowIndex));
    }

    // 账本的档位是 internal 的，`InlineData` 只吃常量，所以这里按序号传（行内强转回枚举）。
    [Theory]
    [InlineData((int)InventoryRowKind.NotApplicable, "does not apply at this cap")]
    [InlineData((int)InventoryRowKind.ObservedOnly, "not attributable to a held charge")]
    [InlineData((int)InventoryRowKind.TimeUnbounded, "only the window-head value is reported")]
    [InlineData((int)InventoryRowKind.Full, "already full")]
    [InlineData((int)InventoryRowKind.RegenCapped, "did not regrow enough")]
    public void GapWhy_StatesWhyARowIsNotActionable(int kindValue, string expectedFragment)
    {
        var row = ResourceRow((InventoryRowKind)kindValue);

        var why = GapWhy.Of(row, bankableCharges: 0, phaseShiftable: 0, recastMs: 15_000, heldMin: 1, heldMax: 1);

        Assert.Contains(expectedFragment, why, StringComparison.Ordinal);
    }

    [Fact]
    public void GapWhy_InconsistentRow_IsNeverBlamedOnAChoice()
    {
        // 账本自己说不一致（到手超过上限）时，就算这一档本来是 headroom，也不能拿去咎责。
        var row = ResourceRow(InventoryRowKind.Headroom, inconsistent: true);

        var why = GapWhy.Of(row, bankableCharges: 2, phaseShiftable: 2, recastMs: 15_000, heldMin: 1, heldMax: 1);

        Assert.Contains("arrived exceeds cap", why, StringComparison.Ordinal);
    }

    [Fact]
    public void GapWhy_HeadroomWithoutBankableCharges_SaysTheArithmeticFoundNothing()
    {
        var why = GapWhy.Of(ResourceRow(InventoryRowKind.Headroom), bankableCharges: 0, phaseShiftable: 0,
            recastMs: 15_000, heldMin: 1, heldMax: 1);

        Assert.Contains("could have been banked losslessly", why, StringComparison.Ordinal);
    }

    [Fact]
    public void GapWhy_BankedNamesTheWidthTheCriterionUsedAtThatChargeCount()
    {
        // 判据的宽度是 (cap − c) × per，不是 cap × per：c = 1、cap = 3、per = 15000 时宽 30000。
        // 文案必须把 c 与真实宽度一起说出来，否则读的人会以为 45000 也被比过。
        var why = GapWhy.Of(ResourceRow(InventoryRowKind.Headroom), bankableCharges: 2, phaseShiftable: 0,
            recastMs: 15_000, heldMin: 1, heldMax: 1);

        Assert.Contains("2 charge(s)", why, StringComparison.Ordinal);
        Assert.Contains("c = 1 of 3", why, StringComparison.Ordinal);
        Assert.Contains("30000 ms", why, StringComparison.Ordinal);
        Assert.DoesNotContain("inside the last 45000 ms", why, StringComparison.Ordinal);
    }

    [Fact]
    public void GapWhy_PhaseShiftRow_IsNotDescribedAsLossless()
    {
        // 相位搬移是独立说法：它既不进"省得下"那句，也不进"算术找不到东西"那句。
        var row = ResourceRow(InventoryRowKind.Headroom);

        var why = GapWhy.Of(row, bankableCharges: 0, phaseShiftable: 1, recastMs: 15_000, heldMin: 1, heldMax: 1);

        Assert.Contains("phase-shifted", why, StringComparison.Ordinal);
        Assert.Contains("not lossless", why, StringComparison.Ordinal);
        Assert.Equal(GapWhy.PhaseShiftKind, GapWhy.KindLabelOf(row, bankableCharges: 0, phaseShiftable: 1));

        // 有无损可攒时仍然用无损那句，两个口径不会同时落在同一行上。
        Assert.Equal(InventoryKind.Headroom, GapWhy.KindLabelOf(row, bankableCharges: 1, phaseShiftable: 1));
    }

    // 一行：定位在一个集/场景的第 windowIndex 个窗上。计数与证据分开给：`bankable` 截到缺口，
    // `bankableRaw` 是逐发数出来的原值。可兑现那一列不传时等于毛额（窗内格数够用的构造）。
    private static GapRow Row(
        string resource,
        float? gross,
        int windowIndex = 0,
        string scenario = "free",
        float? phaseShiftStake = null,
        long bankable = 0,
        long bankableRaw = 0,
        long phaseShiftable = 0,
        long phaseShiftRaw = 0,
        float? deliverable = null,
        int weaveSlotsEstimate = 2,
        int spareWeaveSlots = 2,
        long otherOgcdUsesInside = 0,
        long usedInside = 0) =>
        new(
            "selection",
            "episode",
            scenario,
            resource,
            windowIndex,
            0,
            1_000,
            weaveSlotsEstimate,
            0,
            3,
            3,
            0,
            usedInside,
            otherOgcdUsesInside,
            spareWeaveSlots,
            "headroom",
            45_000,
            10_000,
            bankable,
            bankableRaw,
            phaseShiftable,
            phaseShiftRaw,
            false,
            "hand-made row",
            null,
            null,
            gross,
            deliverable ?? gross,
            phaseShiftStake);

    // 一行可算威力的缺口行：毛额按 `bankable × pot × (f − 1)`、可兑现按 `min(bankable, spare) × pot × (f − 1)`，
    // 两列都在测试里按字面算式手算——期望值不从产品函数反推，否则算式写错了测试会跟着一起错。
    private static GapRow PricedRow(long bankable, int spareWeaveSlots, float potency, float factor)
    {
        var gross = bankable * potency * (factor - 1f);
        var deliverable = Math.Min(bankable, Math.Max(0, spareWeaveSlots)) * potency * (factor - 1f);
        return Row(
            "heartbreak-shot",
            gross,
            bankable: bankable,
            bankableRaw: bankable,
            deliverable: deliverable,
            spareWeaveSlots: spareWeaveSlots);
    }

    private static string Describe(GapRow row) =>
        $"{row.Set}|{row.Scenario}|{row.Resource}|{row.WindowIndex}|{row.GrossPotencyAtStake}|"
        + $"{row.DeliverablePotencyAtStake}|{row.PhaseShiftNetPotencyAtStake}";

    // 手写账本行：断言的是 `GapWhy` 的分支，不经过账本算术。
    private static InventoryResourceRow ResourceRow(InventoryRowKind kind, bool inconsistent = false) =>
        new(
            "heartbreak-shot",
            "count",
            3,
            0,
            inconsistent ? 4 : 0,
            3,
            0,
            3,
            0,
            0,
            kind,
            inconsistent,
            0,
            null);

    // 挑出某个窗里的某一行。
    private static GapRow GapOf(
        WindowInventoryLedger ledger, string key, int windowIndex, string scenario = "hand-made")
    {
        var rows = GapQueue.Build("selection", "episode", scenario, ledger);
        return Assert.Single(rows, row => row.Resource == key && row.WindowIndex == windowIndex);
    }

    // 产品事实：攒层区与单层复唱都从资源表 + 动作表读，测试不抄一份数值。
    private static InventoryResource ResourceOf(string key)
    {
        foreach (var resource in InventoryResourceTable.All)
        {
            if (string.Equals(resource.Key, key, StringComparison.Ordinal))
                return resource;
        }

        throw new InvalidOperationException($"No inventory resource named '{key}'.");
    }

    // 两窗账本：窗 0 = [1000, 21000)，窗 1 的窗头由参数给；快照只给碎心箭层数。
    private static WindowInventoryLedger Ledger(
        long secondWindowStartMs,
        (long AtMs, int Heartbreak)[] heartbreakTimeline,
        (long AtMs, uint GameId)[] casts)
    {
        var timeline = new (long AtMs, int Heartbreak, int Empyreal)[heartbreakTimeline.Length];
        for (var index = 0; index < heartbreakTimeline.Length; index++)
        {
            timeline[index] = (heartbreakTimeline[index].AtMs, heartbreakTimeline[index].Heartbreak, 0);
        }

        return Ledger(secondWindowStartMs, timeline, casts);
    }

    // 同上，但快照同时给碎心箭与九天连箭的层数（单充能动作要按 c 判相位搬移）。
    // 施放按时刻排序后交给账本（账的计数是从头扫到 `toMs` 就停的，输入必须有序）。
    private static WindowInventoryLedger Ledger(
        long secondWindowStartMs,
        (long AtMs, int Heartbreak, int Empyreal)[] timeline,
        (long AtMs, uint GameId)[] casts)
    {
        List<InventorySample> samples = [];
        foreach (var (atMs, heartbreak, empyreal) in timeline)
            samples.Add(new InventorySample(atMs, heartbreak, empyreal, 0, 0, 3, 0, 0, 0));

        List<(long AtMs, uint GameId)> allCasts =
        [
            (1_000, RagingStrikesCast),
            .. casts,
            (secondWindowStartMs, RagingStrikesCast),
        ];
        allCasts.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));

        return WindowInventoryLedger.From(samples, allCasts, secondWindowStartMs + 30_000);
    }

    // 账本口径的名字：读 `InventoryKindLabel` 而不是在测试里写第二份字面量。
    private static class InventoryKind
    {
        public const string Headroom = "headroom";
        public const string Full = "full";
    }
}
