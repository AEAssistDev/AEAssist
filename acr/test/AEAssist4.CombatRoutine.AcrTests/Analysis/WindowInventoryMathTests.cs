using AEAssist4.BardAI.Trainer.Analysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 窗口库存账的记账口径：窗间"涨了多少"只数逐帧观测到的增量（不建复唱模型）、
/// 缺口怎么分档、什么时候才算账目自相矛盾。
///
/// <para>
/// 这里<b>不建世界、不跑策略</b>：喂进去的是手写的库存快照与成功施放序列，断言的是账吐出来的数字。
/// 真实 episode 跑道上的验收锚在 <see cref="WindowInventoryEpisodeTests"/>。
/// </para>
/// </summary>
public class WindowInventoryMathTests
{
    // 猛者之击的施放 id：账用它来开窗（状态时长从事实表读，是 20 秒）。
    private const uint RagingStrikesCast = 101u;

    // 碎心箭的施放 id：账用它数"窗间/窗内被花掉几次"。
    private const uint HeartbreakCast = 36_975u;

    // 诗心（绝峰箭）的施放 id：诗心行的消耗按发数数。
    private const uint PitchPerfectCast = 7_404u;

    [Fact]
    public void Ledger_ChargeCredit_CountsObservedIncrementsInsteadOfAModelRecast()
    {
        // 回归：上一版按 `min(cap, carried + floor(elapsed / per))` 推上界，per=15 秒。
        // 这里窗间 60 秒、碎心箭实际长出来过 7 层（诗心判定会推进复唱，模型的 4 层是错的），
        // 上一版会报 upper=3、spentOutside=7 —— 自相矛盾。观测增量说下界是 7，缺口可咎责。
        var samples = new[]
        {
            Sample(0, heartbreak: 0),
            Sample(5_000, heartbreak: 1),
            Sample(10_000, heartbreak: 2),
            Sample(15_000, heartbreak: 3),
            Sample(20_000, heartbreak: 0),
            Sample(25_000, heartbreak: 1),
            Sample(30_000, heartbreak: 2),
            Sample(35_000, heartbreak: 3),
            Sample(40_000, heartbreak: 0),
            Sample(45_000, heartbreak: 1),
            Sample(50_000, heartbreak: 0),
            Sample(55_000, heartbreak: 0),
            Sample(60_000, heartbreak: 0),
        };
        var casts = new (long AtMs, uint GameId)[]
        {
            (16_000, HeartbreakCast), (17_000, HeartbreakCast), (18_000, HeartbreakCast),
            (36_000, HeartbreakCast), (37_000, HeartbreakCast), (38_000, HeartbreakCast),
            (46_000, HeartbreakCast),
            (60_000, RagingStrikesCast),
        };

        var ledger = WindowInventoryLedger.From(samples, casts, 80_000);
        var window = Assert.Single(ledger.Windows);
        var row = window.RowOf("heartbreak-shot");

        Assert.Equal(7, row.Increments);
        Assert.Equal(7, row.CapacityLowerBound);
        Assert.Equal(0, row.Arrived);
        Assert.Equal(3L, row.Headroom);
        Assert.Equal(7, row.SpentOutside);
        Assert.Equal(InventoryRowKind.Headroom, row.Kind);
        Assert.True(row.IsAttributable);

        // 账必须自洽：花掉的不能超过"手里有的 + 长出来的"。
        Assert.False(row.Inconsistent);
        foreach (var resourceRow in window.Rows)
            Assert.False(resourceRow.Inconsistent, $"'{resourceRow.Key}' is inconsistent");
    }

    [Fact]
    public void Ledger_IncrementsBelowTheCap_CannotBeBlamedOnAChoice()
    {
        // 窗间只观测到 2 层增量（cap=3），窗头到手 1：就算一发都不花也攒不满，
        // 缺口是产出约束，不能拿去咎责。
        var samples = new[]
        {
            Sample(0, heartbreak: 0),
            Sample(10_000, heartbreak: 1),
            Sample(20_000, heartbreak: 2),
            Sample(30_000, heartbreak: 2),
            Sample(40_000, heartbreak: 1),
        };
        var casts = new (long AtMs, uint GameId)[] { (40_000, RagingStrikesCast) };

        var row = Assert.Single(WindowInventoryLedger.From(samples, casts, 60_000).Windows)
            .RowOf("heartbreak-shot");

        Assert.Equal(2, row.Increments);
        Assert.Equal(2, row.CapacityLowerBound);
        Assert.Equal(1, row.Arrived);
        Assert.Equal(2L, row.Headroom);
        Assert.Equal(InventoryRowKind.RegenCapped, row.Kind);
        Assert.True(row.IsRegenCapped);
        Assert.False(row.IsAttributable);
    }

    [Fact]
    public void Ledger_IncrementsThatReachTheCap_BlameTheWindowHeadGap()
    {
        // 同样的窗头（到手 1 层），但窗间观测到 3 层增量：攒得满却没攒到窗头，
        // 这一格才可咎责。与上一条只差"增量够不够"，档位必须跟着翻。
        var samples = new[]
        {
            Sample(0, heartbreak: 0),
            Sample(10_000, heartbreak: 1),
            Sample(20_000, heartbreak: 2),
            Sample(30_000, heartbreak: 3),
            Sample(40_000, heartbreak: 1),
        };
        var casts = new (long AtMs, uint GameId)[] { (40_000, RagingStrikesCast) };

        var row = Assert.Single(WindowInventoryLedger.From(samples, casts, 60_000).Windows)
            .RowOf("heartbreak-shot");

        Assert.Equal(3, row.CapacityLowerBound);
        Assert.Equal(1, row.Arrived);
        Assert.Equal(InventoryRowKind.Headroom, row.Kind);
        Assert.True(row.IsAttributable);
    }

    [Fact]
    public void Ledger_ZeroCapRow_IsNotApplicableInsteadOfAFullGap()
    {
        // 贤者歌不给诗心（cap=0）：这一行在窗里不适用，不能报"缺 3 层"。
        var samples = new[]
        {
            Sample(0, repertoire: 0, repertoireCap: 0),
            Sample(40_000, repertoire: 0, repertoireCap: 0),
        };
        var casts = new (long AtMs, uint GameId)[] { (40_000, RagingStrikesCast) };

        var row = Assert.Single(WindowInventoryLedger.From(samples, casts, 60_000).Windows)
            .RowOf("pitch-perfect");

        Assert.Equal(InventoryRowKind.NotApplicable, row.Kind);
        Assert.Equal(0, row.Cap);
        Assert.False(row.IsAttributable);
    }

    [Fact]
    public void Ledger_ArrivedAboveCap_IsAFlaggedAccountingErrorNotANegativeGap()
    {
        // 到手 5 层、上限 3：采样或记账出错。护栏把 headroom 钳到 0 并标 inconsistent，
        // 不许报 -2 这种"负缺口"，也不许把它当满格。
        var samples = new[]
        {
            Sample(0, heartbreak: 5),
            Sample(40_000, heartbreak: 5),
        };
        var casts = new (long AtMs, uint GameId)[] { (40_000, RagingStrikesCast) };

        var row = Assert.Single(WindowInventoryLedger.From(samples, casts, 60_000).Windows)
            .RowOf("heartbreak-shot");

        Assert.Equal(0L, row.Headroom);
        Assert.True(row.Inconsistent);
        Assert.False(row.IsAttributable);
    }

    [Fact]
    public void Ledger_RepertoireRow_StaysObservedOnlyAndCountsCasts()
    {
        // 诗心：窗间观测到 33 层增量、窗头只有 1 层，按数字"攒得满却没攒到"——
        // 但产出受在场那首歌与 0.8 概率约束，缺口不可归因，所以档位恒为 observed-only。
        // 单位也刻意分开：arrived/cap 是层，spentOutside/usedInside 是发（一发 4 层）。
        var samples = new[]
        {
            Sample(0, repertoire: 0),
            Sample(20_000, repertoire: 3),
            Sample(40_000, repertoire: 1),
        };
        var casts = new (long AtMs, uint GameId)[]
        {
            (10_000, PitchPerfectCast),
            (30_000, PitchPerfectCast),
            (40_000, RagingStrikesCast),
        };

        var row = Assert.Single(WindowInventoryLedger.From(samples, casts, 60_000).Windows)
            .RowOf("pitch-perfect");

        Assert.Equal(1, row.Arrived);
        Assert.Equal(3, row.Increments);
        // 这一档不给 headroom / capacityLowerBound：窗头少几层既可能是不够攒，也可能是歌不在了，
        // 账算不出缺口，就不能留一列让读者手算。
        Assert.Null(row.Headroom);
        Assert.Null(row.CapacityLowerBound);
        Assert.Equal(2, row.SpentOutside);
        Assert.Equal("casts(4 stacks)", row.Unit);
        Assert.Equal(InventoryRowKind.ObservedOnly, row.Kind);
        Assert.False(row.IsAttributable);
        Assert.False(row.Inconsistent);
    }

    [Fact]
    public void Ledger_TimeUnboundedRows_ReportTheWindowHeadRemainderOnly()
    {
        // DoT 剩余与尾声没有被动恢复：时间不产生库存，所以不报 capacityLowerBound、
        // 不参与缺口归因，只报窗头余量。arrived=0 必须一眼可见（headroom 顶到 cap）。
        var samples = new[]
        {
            Sample(0, codas: 1, caustic: 44_700),
            Sample(10_000, codas: 1, caustic: 34_700, storm: 0),
        };
        var casts = new (long AtMs, uint GameId)[] { (10_000, RagingStrikesCast) };

        var window = Assert.Single(WindowInventoryLedger.From(samples, casts, 60_000).Windows);
        foreach (var key in new[] { "radiant-finale-coda", "dot:caustic-bite", "dot:stormbite" })
        {
            var row = window.RowOf(key);
            Assert.Equal(InventoryRowKind.TimeUnbounded, row.Kind);
            Assert.Null(row.CapacityLowerBound);
            Assert.Equal(0, row.Increments);
            Assert.False(row.IsAttributable);
            Assert.False(row.IsRegenCapped);
        }

        // 到手的绝对值仍然是真实读数；不在场的那条 DoT 报 0，headroom 就是整条时长。
        var caustic = window.RowOf("dot:caustic-bite");
        Assert.Equal(34_700, caustic.Arrived);
        Assert.Equal(10_300L, caustic.Headroom);

        var storm = window.RowOf("dot:stormbite");
        Assert.Equal(0, storm.Arrived);
        Assert.Equal((long)storm.Cap, storm.Headroom);
    }

    [Fact]
    public void Ledger_ChargeRows_SplitSpendingIntoWindowGapsAndWindowInteriors()
    {
        // 两个窗：[10000,30000) 与 [40000,60000)，中间空 10 秒。
        // 碎心箭在 5000/12000/15000/25000/35000/45000/55000/65000 各打一发：
        // 前七发落在 [0,60000) 内，最后一发在账的终点之后，不该被任何一格数到。
        var samples = new[]
        {
            Sample(0, heartbreak: 3),
            Sample(10_000, heartbreak: 2),
            Sample(30_000, heartbreak: 1),
            Sample(40_000, heartbreak: 1),
            Sample(65_000, heartbreak: 0),
        };
        var casts = new (long AtMs, uint GameId)[]
        {
            (5_000, HeartbreakCast),
            (10_000, RagingStrikesCast),
            (12_000, HeartbreakCast),
            (15_000, HeartbreakCast),
            (25_000, HeartbreakCast),
            (35_000, HeartbreakCast),
            (40_000, RagingStrikesCast),
            (45_000, HeartbreakCast),
            (55_000, HeartbreakCast),
            (65_000, HeartbreakCast),
        };

        var ledger = WindowInventoryLedger.From(samples, casts, 70_000);

        Assert.Equal(2, ledger.WindowCount);
        Assert.Equal(new InventoryWindowSpan(10_000, 30_000), new(ledger.Windows[0].StartMs, ledger.Windows[0].EndMs));
        Assert.Equal(new InventoryWindowSpan(40_000, 60_000), new(ledger.Windows[1].StartMs, ledger.Windows[1].EndMs));

        var first = ledger.Windows[0].RowOf("heartbreak-shot");
        var second = ledger.Windows[1].RowOf("heartbreak-shot");

        // 窗间 = [上一窗结束, 本窗开)：第一窗用战斗开始当上一窗结束。
        Assert.Equal(1, first.SpentOutside);   // 5000
        Assert.Equal(3, first.UsedInside);     // 12000, 15000, 25000
        Assert.Equal(1, second.SpentOutside);  // 35000
        Assert.Equal(2, second.UsedInside);    // 45000, 55000
    }

    [Fact]
    public void Ledger_SpendingPartitionsCoverExactly_UpToTheLastWindowEnd()
    {
        // 每格的"窗间 + 窗内"是半开区间拼接，覆盖 [0, 最后一窗结束)，彼此不重叠、也不漏。
        // 末窗之后的施放不进任何一格，由 `CastsAfterLastWindow` 单独报出来。
        var samples = new[]
        {
            Sample(0, heartbreak: 3),
            Sample(10_000, heartbreak: 2),
            Sample(30_000, heartbreak: 1),
            Sample(40_000, heartbreak: 1),
            Sample(65_000, heartbreak: 0),
        };
        var casts = new (long AtMs, uint GameId)[]
        {
            (5_000, HeartbreakCast),
            (10_000, RagingStrikesCast),
            (12_000, HeartbreakCast),
            (15_000, HeartbreakCast),
            (25_000, HeartbreakCast),
            (35_000, HeartbreakCast),
            (40_000, RagingStrikesCast),
            (45_000, HeartbreakCast),
            (55_000, HeartbreakCast),
            (65_000, HeartbreakCast),
        };

        var ledger = WindowInventoryLedger.From(samples, casts, 70_000);
        var lastEndMs = ledger.Windows[^1].EndMs;

        long accounted = 0;
        for (var index = 0; index < ledger.WindowCount; index++)
        {
            var row = ledger.Windows[index].RowOf("heartbreak-shot");
            accounted += row.SpentOutside + row.UsedInside;

            // 每一格的两笔都不为负，且到手量不超过上限（上限是硬事实）。
            Assert.True(row.SpentOutside >= 0);
            Assert.True(row.UsedInside >= 0);
            Assert.InRange(row.Arrived, 0, row.Cap);
        }

        long expected = 0;
        foreach (var (atMs, gameId) in casts)
        {
            if (gameId == HeartbreakCast && atMs < lastEndMs)
                expected++;
        }

        Assert.Equal(expected, accounted);
        Assert.Equal(7, accounted);   // 60000 之前 7 发；65000 那发落在窗外、不进任何一格
        Assert.Equal(1, ledger.CastsAfterLastWindow);
    }

    [Fact]
    public void Ledger_WeaveSlotsEstimate_GrowsWithTheWindowAndNeverGoesNegative()
    {
        // 20 秒窗与 40 秒窗（两段猛者首尾相接、合并成一个窗）：窗越长装得下的 GCD 槽越多，
        // 可织入格估计就该越大；两段都要扣掉窗头排班那几件，所以都不是"槽数 × 2"本身。
        var shortSamples = new[] { Sample(0, heartbreak: 0), Sample(20_000, heartbreak: 0) };
        var shortCasts = new (long AtMs, uint GameId)[] { (0, RagingStrikesCast) };
        var longSamples = new[] { Sample(0, heartbreak: 0), Sample(40_000, heartbreak: 0) };
        var longCasts = new (long AtMs, uint GameId)[] { (0, RagingStrikesCast), (20_000, RagingStrikesCast) };

        var shortBound = Assert.Single(WindowInventoryLedger.From(shortSamples, shortCasts, 60_000).Windows)
            .WeaveSlotsEstimate;
        var longBound = Assert.Single(WindowInventoryLedger.From(longSamples, longCasts, 60_000).Windows)
            .WeaveSlotsEstimate;

        Assert.True(shortBound > 0);
        Assert.True(longBound > shortBound);
    }

    [Fact]
    public void Ledger_WithoutAnyPartyBuffCast_IsReadableWithNoWindows()
    {
        // 一场没有任何团辅的战斗（burst-locked 那种局面）：窗表为空，但账是"读得出来"的空账，
        // 不能退化成 Unreadable（那会把"确实没开窗"说成"读不出来"）。
        var samples = new[] { Sample(0, heartbreak: 3), Sample(1_000, heartbreak: 2) };
        var casts = new (long AtMs, uint GameId)[] { (1_000, HeartbreakCast) };

        var ledger = WindowInventoryLedger.From(samples, casts, 1_000);

        Assert.True(ledger.IsReadable);
        Assert.Equal(0, ledger.WindowCount);
        Assert.Single(ledger.Casts);

        // 没有窗就没有覆盖范围：整场施放都算"末窗之后"。
        Assert.Equal(1, ledger.CastsAfterLastWindow);
    }

    [Fact]
    public void Windows_TouchingPartyBuffSpans_MergeIntoOneWindow()
    {
        // 猛者之击 20 秒：10000 打的那发盖到 30000，30000 再打一发盖到 50000 ——
        // 两段首尾相接、中间没有空档，是同一个窗，不能被切成两个。
        var casts = new (long AtMs, uint GameId)[]
        {
            (10_000, RagingStrikesCast),
            (30_000, RagingStrikesCast),
        };

        var spans = WindowInventoryWindows.Derive(casts);

        var span = Assert.Single(spans);
        Assert.Equal(10_000, span.StartMs);
        Assert.Equal(50_000, span.EndMs);
        Assert.Equal(40_000, span.LengthMs);
    }

    [Fact]
    public void Windows_CoverTheLongestBuffThatIsStillUp_NotTheIntersection()
    {
        // 三件团辅错开落地（起手就是这样：猛者先、战斗之声与光辉序曲后一拍）：
        // 窗 = [最早施放, 最晚到期)。取交集的话 10100 那一拍会读成"没开窗"。
        var casts = new (long AtMs, uint GameId)[]
        {
            (1_200, RagingStrikesCast),
            (3_700, 118u),
            (5_600, 25_785u),
        };

        var span = Assert.Single(WindowInventoryWindows.Derive(casts));

        Assert.Equal(1_200, span.StartMs);
        Assert.Equal(25_600, span.EndMs);
    }

    [Fact]
    public void Ledger_WindowHeadBetweenTwoFrames_CountsIncrementsOnlyUpToTheLastFrameBeforeIt()
    {
        // 窗头 40000 落在两帧之间（最后一帧是 30000，下一帧 45000 已经在窗内）。
        // 增量必须只数到"不晚于窗头的那一帧"——与 `SampleAt` 取 arrived 的口径一致。
        // 若把 45000 那一帧也算进来，增量会从 2 变成 3，这一格就从"攒不满"翻成"攒得满"。
        var samples = new[]
        {
            Sample(0, heartbreak: 0),
            Sample(10_000, heartbreak: 1),
            Sample(20_000, heartbreak: 2),
            Sample(30_000, heartbreak: 2),
            Sample(45_000, heartbreak: 3),
        };
        var casts = new (long AtMs, uint GameId)[] { (40_000, RagingStrikesCast) };

        var window = Assert.Single(WindowInventoryLedger.From(samples, casts, 60_000).Windows);
        Assert.Equal(40_000, window.StartMs);

        var row = window.RowOf("heartbreak-shot");
        Assert.Equal(2, row.Increments);
        Assert.Equal(2, row.Arrived);
        Assert.Equal(2, row.CapacityLowerBound);
        Assert.Equal(InventoryRowKind.RegenCapped, row.Kind);
    }

    [Fact]
    public void Ledger_FrameExactlyAtTheWindowHead_CountsIntoTheGap()
    {
        // 反向的边界：窗头 40000 上正好有采样帧，它带来的那 1 层属于窗间（窗间是 (上一窗结束, 窗头]）。
        // 右端一旦改成 "<"，这一格会少数 1 层。
        var samples = new[]
        {
            Sample(0, heartbreak: 0),
            Sample(20_000, heartbreak: 1),
            Sample(40_000, heartbreak: 2),
        };
        var casts = new (long AtMs, uint GameId)[] { (40_000, RagingStrikesCast) };

        var row = Assert.Single(WindowInventoryLedger.From(samples, casts, 60_000).Windows)
            .RowOf("heartbreak-shot");

        Assert.Equal(2, row.Increments);
        Assert.Equal(2, row.Arrived);
        Assert.Equal(2, row.CapacityLowerBound);
    }

    [Fact]
    public void Ledger_SpendingOutsideTheWindow_ProvesTheResourceGrew_SoItIsNotABudgetConstraint()
    {
        // 回归（高危）：窗间一发都不涨（逐帧增量 0）、窗头到手 0，但窗间打出去 15 发碎心箭。
        // 只数增量会得出"下界 0 < cap 3 ⇒ 复唱约束、不可咎责"——可这 15 发本身就在证明
        // 至少长出来过 15 层。下界必须取 max(上一窗结束 + 增量, 窗头到手 + 窗间花掉)。
        var samples = new[]
        {
            Sample(0, heartbreak: 0),
            Sample(10_000, heartbreak: 0),
            Sample(30_000, heartbreak: 0),
            Sample(40_000, heartbreak: 0),
            Sample(60_000, heartbreak: 0),
        };
        var casts = new (long AtMs, uint GameId)[]
        {
            (10_000, RagingStrikesCast),
            (30_000, HeartbreakCast), (30_500, HeartbreakCast), (31_000, HeartbreakCast),
            (31_500, HeartbreakCast), (32_000, HeartbreakCast), (32_500, HeartbreakCast),
            (33_000, HeartbreakCast), (33_500, HeartbreakCast), (34_000, HeartbreakCast),
            (34_500, HeartbreakCast), (35_000, HeartbreakCast), (35_500, HeartbreakCast),
            (36_000, HeartbreakCast), (36_500, HeartbreakCast), (37_000, HeartbreakCast),
            (40_000, RagingStrikesCast),
        };

        var ledger = WindowInventoryLedger.From(samples, casts, 60_000);
        Assert.Equal(2, ledger.WindowCount);

        var row = ledger.Windows[1].RowOf("heartbreak-shot");
        Assert.Equal(0, row.Arrived);
        Assert.Equal(0, row.Increments);
        Assert.Equal(15, row.SpentOutside);
        Assert.Equal(15, row.CapacityLowerBound);
        Assert.Equal(InventoryRowKind.Headroom, row.Kind);
        Assert.True(row.IsAttributable);

        // 账仍然自洽：花掉的绝不超过"手里有的 + 长出来的"。这条是下界取消耗证据那一半的全部意义。
        Assert.True(row.Arrived + row.SpentOutside <= row.CapacityLowerBound);
        Assert.False(row.Inconsistent);
    }

    [Fact]
    public void Ledger_SpendingOnThePreviousWindowEnd_BelongsToTheGap_NotThePreviousInterior()
    {
        // 区间开闭写进断言：消耗的两笔是 [上一窗结束, 本窗开) 与 [本窗开, 本窗止)，
        // 增量那边是 (上一窗结束, 本窗开]。所以
        //   · 恰好落在 30000（= 上一窗结束）的那一发属于"窗间"，不算上一窗窗内；
        //   · 恰好落在 40000（= 本窗开）的那一发属于"窗内"，不算窗间。
        // 两笔各数一次、不重不漏——若把窗间改成左开，30000 那一发会凭空消失一格。
        var samples = new[]
        {
            Sample(0, heartbreak: 0),
            Sample(10_000, heartbreak: 0),
            Sample(30_000, heartbreak: 0),
            Sample(40_000, heartbreak: 0),
            Sample(60_000, heartbreak: 0),
        };
        var casts = new (long AtMs, uint GameId)[]
        {
            (10_000, RagingStrikesCast),
            (30_000, HeartbreakCast),   // 上一窗结束的那一拍
            (40_000, RagingStrikesCast),
            (40_000, HeartbreakCast),   // 本窗开的那一拍
        };

        var ledger = WindowInventoryLedger.From(samples, casts, 60_000);
        Assert.Equal(2, ledger.WindowCount);

        var first = ledger.Windows[0].RowOf("heartbreak-shot");
        Assert.Equal(0, first.UsedInside);
        Assert.Equal(0, first.SpentOutside);

        var second = ledger.Windows[1].RowOf("heartbreak-shot");
        Assert.Equal(1, second.SpentOutside);
        Assert.Equal(1, second.UsedInside);
    }

    private static InventorySample Sample(
        long atMs,
        int heartbreak = 0,
        int empyreal = 0,
        int sidewinder = 0,
        int repertoire = 0,
        int repertoireCap = 3,
        int codas = 0,
        long caustic = 0,
        long storm = 0) =>
        new(atMs, heartbreak, empyreal, sidewinder, repertoire, repertoireCap, codas, caustic, storm);
}
