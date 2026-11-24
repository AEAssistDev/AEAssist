using AEAssist4.BardAI.Trainer.Analysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 真机日志入口：`WORLD use` 行的解析、窗口推导与 <see cref="WindowInventoryWindows"/> 是否同一份口径、
/// 以及 <c>analyze inventory --from-log</c> 装配出来的读数。
///
/// <para>
/// <b>不依赖仓库外文件</b>：所有日志都用手写行内嵌在测试里。真机日志会随版本增列、旧日志会缺列，
/// 拿它们当固定输入等于把产物格式钉进测试；这里要钉的是"解析只认键名"和"缺列就是未知"这两条口径。
/// </para>
/// <para>
/// <b>窗口一律与 <see cref="WindowInventoryWindows.Derive"/> 逐位比对</b>：日志跑道不许自己再算一遍窗，
/// 否则同一份日志在三个 <c>probe=</c> 下会读成三套窗。时长也从 <see cref="WindowInventoryWindows.DurationOf"/>
/// 取，不在这里抄毫秒数——事实表改了，这组断言应该跟着动。
/// </para>
/// </summary>
public class InventoryFromLogTests
{
    // 团辅三件（与 WindowInventoryWindows.PartyBuffGameIds 同一组来源；这里写 id 只为造日志行）。
    private const uint RagingStrikes = 101u;
    private const uint BattleVoice = 118u;
    private const uint RadiantFinale = 25_785u;

    // 三个充能动作的施放 id（资源表里的消费者）。
    private const uint HeartbreakShot = 36_975u;
    private const uint EmpyrealArrow = 3_558u;
    private const uint Sidewinder = 3_562u;

    private const string LinePrefix = "2026-11-23 01:47:04.259 | INF | WORLD use | ";

    [Fact]
    public void Parse_ReadsOneRealUseLine()
    {
        var log = WorldUseLog.Parse(Use(23_979, HeartbreakShot, "heartbreak-shot", charges: "2/3", chargesBefore: "3"));

        var record = Assert.Single(log.Records);
        Assert.Equal(23_979, record.AtMs);
        Assert.Equal(HeartbreakShot, record.ActionId);
        Assert.Equal("heartbreak-shot", record.Key);
        Assert.Equal("Ogcd", record.Kind);
        Assert.Equal("Ogcd", record.Lane);
        Assert.True(record.Ok);
        Assert.Equal(new WorldUseCharge(2, 3), record.Charges);
        Assert.Equal(3, record.ChargesBefore);

        Assert.Equal(1, log.Stats.TotalLines);
        Assert.Equal(1, log.Stats.UseLines);
        Assert.Equal(1, log.Stats.OkLines);
        Assert.Equal(0, log.Stats.UnparsedLines);
        Assert.Equal(1, log.Stats.ChargesBeforeLines);
    }

    [Fact]
    public void Parse_MissingChgBefore_IsUnknownNotZero()
    {
        // 2026-11-24 之前产出的日志就是这个形状：chg 有值，chgBefore 整列不存在。
        var log = WorldUseLog.Parse(Use(3_700, HeartbreakShot, "heartbreak-shot", charges: "2/3"));

        var record = Assert.Single(log.Records);
        Assert.Null(record.ChargesBefore);
        Assert.Equal(0, log.Stats.ChargesBeforeLines);
        Assert.Equal(1, log.Stats.OkLines);
    }

    [Fact]
    public void Parse_ChgBeforeDash_IsUnknownNotZero()
    {
        // 没有充能池的动作由探针写 `-`：那是"读不到"，与"池里是 0 层"差一整层，不能落成 0。
        var log = WorldUseLog.Parse(
            Use(1_000, 100u, "some-gcd", charges: "-", chargesBefore: "-"));

        var record = Assert.Single(log.Records);
        Assert.Null(record.ChargesBefore);
        Assert.Null(record.Charges);
        Assert.Equal(0, log.Stats.ChargesBeforeLines);
    }

    [Fact]
    public void Parse_IgnoresLinesWithoutTheUseMarker()
    {
        var text = string.Join(
            '\n',
            "2026-11-23 01:47:04.259 | INF | WORLD status | t=100 | hp=10000",
            "2026-11-23 01:47:04.259 | INF | WORLD gauge | t=100 | soul=0",
            "2026-11-23 01:47:04.259 | INF | accept | key=burst-shot | ok=1",
            Use(500, HeartbreakShot, "heartbreak-shot", charges: "1/3", chargesBefore: "2"));

        var log = WorldUseLog.Parse(text);

        Assert.Single(log.Records);
        Assert.Equal(4, log.Stats.TotalLines);
        Assert.Equal(1, log.Stats.UseLines);
        Assert.Equal(0, log.Stats.UnparsedLines);
    }

    [Fact]
    public void Parse_ShuffledFields_StillReadsByKey()
    {
        // 字段顺序会随探针版本漂移，键名才是契约：这里把 t/id/key/chg/chgBefore/ok 倒着放。
        var text = LinePrefix
            + "ok=1 | chgBefore=1 | chg=0/1 | lane=Ogcd | kind=Ogcd | key=empyreal-arrow | id=3558 | t=3100";

        var log = WorldUseLog.Parse(text);

        var record = Assert.Single(log.Records);
        Assert.Equal(3_100, record.AtMs);
        Assert.Equal(EmpyrealArrow, record.ActionId);
        Assert.Equal("empyreal-arrow", record.Key);
        Assert.True(record.Ok);
        Assert.Equal(new WorldUseCharge(0, 1), record.Charges);
        Assert.Equal(1, record.ChargesBefore);
    }

    [Fact]
    public void Parse_GarbageUseLine_IsCountedAndSkipped()
    {
        // 读不出来只记一笔、不抛：一条坏行不该让整份日志作废。
        var text = string.Join(
            '\n',
            LinePrefix + "this is not a field list at all",
            LinePrefix + "t=oops | key=heartbreak-shot | id=36975 | ok=1",
            Use(9_000, HeartbreakShot, "heartbreak-shot", charges: "3/3", chargesBefore: "3"));

        var log = WorldUseLog.Parse(text);

        Assert.Single(log.Records);
        Assert.Equal(3, log.Stats.TotalLines);
        Assert.Equal(3, log.Stats.UseLines);
        Assert.Equal(2, log.Stats.UnparsedLines);
        Assert.Equal(1, log.Stats.OkLines);
    }

    [Fact]
    public void Probe_OverlappingPartyBuffs_GiveOneWindowMatchingTheSharedDerivation()
    {
        // 三件团辅相差一个 GCD：并集的连通分量只有一个窗，窗头是最早那一发。
        var text = string.Join(
            '\n',
            Use(1_000, RagingStrikes, "raging-strikes", charges: "-"),
            Use(1_600, BattleVoice, "battle-voice", charges: "-"),
            Use(2_200, RadiantFinale, "radiant-finale", charges: "-"));

        var log = WorldUseLog.Parse(text);
        var ledger = LogInventoryProbe.Run(log).Ledger;

        Assert.Equal(1, ledger.WindowCount);
        Assert.Equal(1_000, ledger.Windows[0].StartMs);

        // 并集的末端是"最晚那一发 + 它自己的时长"，不是最早那一发的（三件时长同为 20 s，
        // 所以差多少就看施放排到多晚）。抄一个固定的 20000 就会把这一条钉成假事实。
        Assert.Equal(2_200 + WindowInventoryWindows.DurationOf(RadiantFinale), ledger.Windows[0].EndMs);
        AssertSameWindowsAsSharedDerivation(log, ledger);
    }

    [Fact]
    public void Probe_SeparatedPartyBuffs_GiveTwoWindowsMatchingTheSharedDerivation()
    {
        // 相隔 100 秒：两簇互不相交，窗数就是 2，不合并。
        var text = string.Join(
            '\n',
            Use(1_000, RagingStrikes, "raging-strikes", charges: "-"),
            Use(101_000, BattleVoice, "battle-voice", charges: "-"),
            Use(101_500, RadiantFinale, "radiant-finale", charges: "-"));

        var log = WorldUseLog.Parse(text);
        var ledger = LogInventoryProbe.Run(log).Ledger;

        Assert.Equal(2, ledger.WindowCount);
        Assert.Equal(1_000, ledger.Windows[0].StartMs);
        Assert.Equal(101_000, ledger.Windows[1].StartMs);
        AssertSameWindowsAsSharedDerivation(log, ledger);
    }

    [Fact]
    public void Probe_WithoutChgBefore_LeavesTheChargeReadingUnknown()
    {
        var text = string.Join(
            '\n',
            Use(1_000, RagingStrikes, "raging-strikes", charges: "-"),
            Use(4_000, HeartbreakShot, "heartbreak-shot", charges: "2/3"));

        var reading = LogInventoryProbe.Run(WorldUseLog.Parse(text));

        // 旧日志的 chg 是提交后的实时读：拿它减一当"消费前层数"是另一套算术（同帧两发会错），
        // 所以这里必须是 null——未知就是未知，不是 0、也不是 chg + 1。
        Assert.Null(reading.Ledger.ReadingAt(InventorySlot.HeartbreakShot, 3, 4_000));
        Assert.Equal(0, reading.ChargeReadings);
        Assert.True(reading.Ledger.IsReadable);
    }

    [Fact]
    public void Build_WithoutChgBefore_PrintsUnknownAndSaysWhyInTheSummary()
    {
        var text = string.Join(
            '\n',
            Use(1_000, RagingStrikes, "raging-strikes", charges: "-"),
            Use(4_000, HeartbreakShot, "heartbreak-shot", charges: "2/3"));

        var report = InventoryLogCommand.Build("inline", WorldUseLog.Parse(text));

        var row = Assert.Single(report.Windows[0].Rows, row => row.Key == "heartbreak-shot");
        Assert.Equal("unobserved", row.Kind);
        Assert.Null(row.Arrived);
        Assert.Null(row.Headroom);
        Assert.Null(row.CapacityLowerBound);
        Assert.Null(row.Increments);
        Assert.Null(row.CarriedOver);
        Assert.Equal(1, row.UsedInside);

        // 摘要必须点明这一列是 2026-11-24 之后才有的，否则读者会把 unknown 当成"这局池子空着"。
        Assert.Contains(
            report.Summary,
            line => line.Contains("chgBefore", StringComparison.Ordinal)
                && line.Contains("2026-11-24", StringComparison.Ordinal));
    }

    [Fact]
    public void Probe_WithChgBefore_UsesItAsTheChargeCountBeforeTheCast()
    {
        // `chg=2/3` 是提交后读到的层数（打完剩 2），`chgBefore=3` 才是这一发打出前池里的层数。
        // 账本的 c 要后者，所以这里必须是 3——如果哪天真机退回按 chg 记，这一条立刻红。
        var text = string.Join(
            '\n',
            Use(1_000, RagingStrikes, "raging-strikes", charges: "-"),
            Use(3_700, HeartbreakShot, "heartbreak-shot", charges: "2/3", chargesBefore: "3"));

        var reading = LogInventoryProbe.Run(WorldUseLog.Parse(text));

        var charge = reading.Ledger.ReadingAt(InventorySlot.HeartbreakShot, 3, 3_700);
        Assert.NotNull(charge);
        Assert.Equal(3L, charge!.Value.Value);
        Assert.Equal(3, charge.Value.Cap);
        Assert.NotEqual(2L, charge.Value.Value);

        // 同一毫秒只有这一格被观测到：别的充能槽位在这一拍没有读数，不能拿占位值充数。
        Assert.Null(reading.Ledger.ReadingAt(InventorySlot.EmpyrealArrow, 1, 3_700));
        Assert.Equal(1, reading.ChargeReadings);
    }

    [Fact]
    public void Build_TwelveLineLog_ReportsOneWindowAndTheHeartbreakSplit()
    {
        var windowEndMs = 2_200 + WindowInventoryWindows.DurationOf(RadiantFinale);
        var text = string.Join(
            '\n',
            "2026-11-23 01:47:04.259 | INF | WORLD status | t=0 | hp=10000",
            Use(600, HeartbreakShot, "heartbreak-shot", charges: "0/1"),
            Use(1_000, RagingStrikes, "raging-strikes", charges: "-"),
            Use(1_600, BattleVoice, "battle-voice", charges: "-"),
            Use(2_200, RadiantFinale, "radiant-finale", charges: "-"),
            Use(3_000, EmpyrealArrow, "empyreal-arrow", charges: "0/1", chargesBefore: "1"),
            Use(4_000, Sidewinder, "sidewinder", charges: "0/1", chargesBefore: "1"),
            Use(5_000, HeartbreakShot, "heartbreak-shot", charges: "2/3", chargesBefore: "3"),
            Use(6_000, EmpyrealArrow, "empyreal-arrow", charges: "0/1", chargesBefore: "1"),
            Use(7_500, HeartbreakShot, "heartbreak-shot", charges: "1/3", chargesBefore: "2"),
            Use(windowEndMs + 5_000, HeartbreakShot, "heartbreak-shot", charges: "0/3", chargesBefore: "1"),
            Use(windowEndMs + 9_000, HeartbreakShot, "heartbreak-shot", charges: "2/3", chargesBefore: "1"));

        var log = WorldUseLog.Parse(text);
        var report = InventoryLogCommand.Build("inline", log);

        Assert.Equal("log", report.Probe);
        Assert.True(report.Readable);
        Assert.Equal(1, report.WindowCount);
        Assert.Equal(1, report.SessionCount);

        var window = Assert.Single(report.Windows);
        Assert.Equal(1_000, window.StartMs);
        Assert.Equal(windowEndMs, window.EndMs);

        // 碎心箭：窗间一发（t=600）、窗内两发（5 s / 7.5 s）、窗后两发（不进任何一格）。
        var heartbreak = Assert.Single(window.Rows, row => row.Key == "heartbreak-shot");
        Assert.Equal(1, heartbreak.SpentOutside);
        Assert.Equal(2, heartbreak.UsedInside);
        Assert.Equal(5, report.HeartbreakCasts);
        Assert.Equal(2, report.HeartbreakCastsInsideWindows);
        Assert.Equal(new long[] { 2 }, report.HeartbreakShotsPerWindow);
        Assert.Equal(2, report.CastsAfterLastWindow);

        // 有 chgBefore 的两发把 c 读成 3 与 2；窗间那一发没有 chgBefore，仍是未知。
        Assert.Equal(3L, ChargeReading(log, 5_000));
        Assert.Equal(2L, ChargeReading(log, 7_500));
        Assert.Null(ChargeReading(log, 600));
        Assert.Equal(7, report.ChargeReadings);
    }

    [Fact]
    public void Probe_PerCastOutside_JudgesTheChargeCountFromChgBefore()
    {
        // 窗头在 30 s；这一发在 10 s 打出，c = 1、距窗头 20000 ms。
        // 判据 (cap 3 − c 1) × 15000 = 30000 >= 20000，所以这一发扣得住——旧输出把整行当不可判，
        // 这笔已经躺在日志里的账就丢了。
        var text = string.Join(
            '\n',
            Use(10_000, HeartbreakShot, "heartbreak-shot", charges: "0/3", chargesBefore: "1"),
            Use(30_000, RagingStrikes, "raging-strikes", charges: "-"));

        var log = WorldUseLog.Parse(text);
        var reading = LogInventoryProbe.Run(log);

        var row = Assert.Single(reading.Ledger.Windows[0].Rows, r => r.Key == "heartbreak-shot");
        Assert.Equal(InventoryRowKind.Partial, row.Kind);
        Assert.Equal(1L, row.SpentOutside);
        // 窗头快照确实没有：可判的只有逐发那两列，headroom 仍是未知（不能落成 0）。
        Assert.Null(row.Headroom);
        Assert.Null(row.CapacityLowerBound);
        Assert.Equal(1L, row.LogCharges!.JudgeableOutside);
        Assert.Equal(1L, row.LogCharges.BankableOutside);
        Assert.Equal(0L, row.LogCharges.PhaseShiftOutside);

        // 报告行：kind 升到 partial，窗头那几列照 null（0 会被读成"窗头空着"）。
        var reportRow = Assert.Single(InventoryLogCommand.Build("inline", log).Windows[0].Rows, r => r.Key == "heartbreak-shot");
        Assert.Equal("partial", reportRow.Kind);
        Assert.Null(reportRow.Arrived);
        Assert.Null(reportRow.Headroom);
        Assert.Equal(1L, reportRow.JudgeableOutside);
        Assert.Equal(1L, reportRow.BankableOutside);

        // 队列行：可判的列进了算术，但缺口未知所以仍不咎责（Actionable 只认账本 headroom）。
        var queue = GapQueue.Build("log", LogInventoryProbe.ProbeName, "inline", reading.Ledger);
        var gap = Assert.Single(queue, r => r.Resource == "heartbreak-shot");
        Assert.Equal("partial", gap.Kind);
        Assert.Equal(1L, gap.JudgeableOutside);
        Assert.Equal(1L, gap.BankableCharges);
        Assert.False(gap.Actionable);
        Assert.NotNull(gap.GrossPotencyAtStake);
        Assert.NotNull(gap.DeliverablePotencyAtStake);
        Assert.Equal(
            180f * (gap.WindowMultiplier!.Value - 1f),
            gap.GrossPotencyAtStake!.Value,
            3);
    }

    [Fact]
    public void Probe_FullPoolCast_IsJudgeableButNotBankable()
    {
        // c = cap 的那一发：判据要求 c < cap，池子满时扣住必然溢出。它只算"判过"，不算"攒得下"——
        // 两列分开正是为了不把"没有可攒的"说成"没判过"。
        var text = string.Join(
            '\n',
            Use(10_000, HeartbreakShot, "heartbreak-shot", charges: "0/3", chargesBefore: "1"),
            Use(15_000, HeartbreakShot, "heartbreak-shot", charges: "1/3", chargesBefore: "3"),
            Use(30_000, RagingStrikes, "raging-strikes", charges: "-"));

        var reading = LogInventoryProbe.Run(WorldUseLog.Parse(text));

        var row = Assert.Single(reading.Ledger.Windows[0].Rows, r => r.Key == "heartbreak-shot");
        Assert.Equal(InventoryRowKind.Partial, row.Kind);
        Assert.Equal(2L, row.SpentOutside);
        Assert.Equal(2L, row.LogCharges!.JudgeableOutside);
        Assert.Equal(1L, row.LogCharges.BankableOutside);
    }

    [Fact]
    public void Probe_CastWithoutChgBefore_CountsAsSpentButNotAsJudgeable()
    {
        // 缺 chgBefore 的那一发仍然是窗间消费（spentOutside 数它），但没有 c 就不判它：
        // "没读数"不能落成"判过、省不下"，所以它不进 judgeableOutside。
        var text = string.Join(
            '\n',
            Use(5_000, HeartbreakShot, "heartbreak-shot", charges: "0/3"),
            Use(10_000, HeartbreakShot, "heartbreak-shot", charges: "0/3", chargesBefore: "1"),
            Use(30_000, RagingStrikes, "raging-strikes", charges: "-"));

        var reading = LogInventoryProbe.Run(WorldUseLog.Parse(text));

        var row = Assert.Single(reading.Ledger.Windows[0].Rows, r => r.Key == "heartbreak-shot");
        Assert.Equal(InventoryRowKind.Partial, row.Kind);
        Assert.Equal(2L, row.SpentOutside);
        Assert.Equal(1L, row.LogCharges!.JudgeableOutside);
        Assert.Equal(1L, row.LogCharges.BankableOutside);
    }

    [Fact]
    public void Gap_PhaseShiftShorterThanRecast_IsUnknownAndSaysWhy()
    {
        // 真机日志里的形状：侧风单充能、60 s 复唱，在窗头前 4019 ms 打出。晚 4 秒打一发都不少，
        // 所以"扣住 = 丢一发"的前提不成立：净额那一列必须是 null + 原因，不能拿 −312 冒充读数。
        var text = string.Join(
            '\n',
            Use(21_681, Sidewinder, "sidewinder", charges: "0/1", chargesBefore: "1"),
            Use(25_700, RagingStrikes, "raging-strikes", charges: "-"));

        var reading = LogInventoryProbe.Run(WorldUseLog.Parse(text));
        var queue = GapQueue.Build("log", LogInventoryProbe.ProbeName, "inline", reading.Ledger);
        var gap = Assert.Single(queue, r => r.Resource == "sidewinder");

        Assert.Equal("partial", gap.Kind);
        Assert.Equal(1L, gap.JudgeableOutside);
        Assert.Equal(1L, gap.PhaseShiftable);
        Assert.Null(gap.GrossPotencyAtStake);
        Assert.Null(gap.DeliverablePotencyAtStake);
        Assert.Null(gap.PhaseShiftNetPotencyAtStake);

        // 前提不成立要写在一处、两列都指得回去：列自己的前提与 why 是同一句。
        Assert.NotNull(gap.PhaseShiftPremise);
        Assert.Contains("shorter than the 60000 ms recast", gap.PhaseShiftPremise!, StringComparison.Ordinal);
        Assert.Contains("cannot tell", gap.PhaseShiftPremise!, StringComparison.Ordinal);
        Assert.Contains("cannot tell", gap.Why, StringComparison.Ordinal);
    }

    // 日志跑道的窗必须与 WindowInventoryWindows 对同一组 (时刻, 动作 id) 推出来的一模一样。
    // 这条断言的意义是：探针不许自己再算一遍窗，也不许只喂 ok=0 的行或别的动作。
    private static void AssertSameWindowsAsSharedDerivation(WorldUseLogDocument log, WindowInventoryLedger ledger)
    {
        List<(long AtMs, uint GameId)> casts = [];
        foreach (var record in log.Records)
        {
            if (record.Ok)
                casts.Add((record.AtMs, record.ActionId));
        }

        var expected = WindowInventoryWindows.Derive(casts);
        Assert.Equal(expected.Count, ledger.WindowCount);
        for (var index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index].StartMs, ledger.Windows[index].StartMs);
            Assert.Equal(expected[index].EndMs, ledger.Windows[index].EndMs);
        }
    }

    // 同一份日志、同一个时刻的 c：直接再跑一次探针取读数，不从报告反推（报告只留标签，不留原始行）。
    private static long? ChargeReading(WorldUseLogDocument log, long atMs) =>
        LogInventoryProbe.Run(log).Ledger.ReadingAt(InventorySlot.HeartbreakShot, 3, atMs)?.Value;

    private static string Use(
        long atMs,
        uint actionId,
        string key,
        string charges,
        string? chargesBefore = null,
        bool ok = true)
    {
        var line = LinePrefix
            + $"t={atMs} | key={key} | id={actionId} | kind=Ogcd | lane=Ogcd | ok={(ok ? "1" : "0")} "
            + "| weave=Asap | source=" + key + " | target=object:1 | unlocked=1 | lvlOk=1 | ready=0 | offcd=0 | res=1 "
            + $"| cd=1000.00 | next=15000.00 | dur=15000.00 | chg={charges}";
        if (chargesBefore is not null)
            line += $" | chgBefore={chargesBefore}";
        return line + " | grp=9 | cast=0 | range=25.00 | rangeCheck=1";
    }
}
