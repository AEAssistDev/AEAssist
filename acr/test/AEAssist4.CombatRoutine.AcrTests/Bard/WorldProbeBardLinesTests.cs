using System.Text;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 诗人校准要的三组 `WORLD` 行（`songProc` / `link` 的灵魂之声增量 / `muse`）。
// 探针只写帧上已有的事实：`-` 是"读不到"，不是 0；`source` 是提交窗口内的相关性，不是因果。
// 与 `SimulatorBardScenarioTests` 同一个 collection：都换进程级的 `CoreLogger` Dalamud 双写目标。
[Collection("CoreLogger Dalamud sink")]
public class WorldProbeBardLinesTests
{
    [Fact]
    public void SongProcLineCarriesBeforeAndAfter()
    {
        var builder = WorldProbeLines.Begin(new StringBuilder(), "songProc", 1_000);
        BardProbeLines.AppendSongProc(builder, 3_000, 1, 2, 1, 2, 40, 45, "ea");

        Assert.Equal(
            "WORLD songProc | t=1000 | songElapsed=3000 | boundaryIndex=1 | checkIndex=2 | repBefore=1 | repAfter=2 | soulBefore=40 | soulAfter=45 | source=ea",
            builder.ToString());
    }

    [Fact]
    public void MuseLineWritesDashForFactsTheFrameDoesNotCarry()
    {
        var builder = WorldProbeLines.Begin(new StringBuilder(), "muse", 2_500);
        BardProbeLines.AppendMuse(builder, 3, null, null, null, "ArmysPaeon", 12_345);

        Assert.Equal(
            "WORLD muse | t=2500 | rep=3 | museStacks=- | remainMs=- | gcdDurationMs=- | sourceSong=ArmysPaeon | songRemain=12345",
            builder.ToString());
    }

    [Theory]
    [InlineData(true, true, "ea")]
    [InlineData(false, true, "trait")]
    [InlineData(false, false, "natural")]
    public void SongProcSourceIsACorrelationLabel(bool usedEmpyrealArrow, bool usedAnything, string expected) =>
        Assert.Equal(expected, BardProbeLines.SongProcSource(usedEmpyrealArrow, usedAnything));

    [Theory]
    [InlineData(true, true, true, "ea")]
    [InlineData(true, false, false, "ea")]
    [InlineData(false, true, true, "proc")]
    [InlineData(false, false, true, "gcd")]
    [InlineData(false, false, false, "trait")]
    public void SoulSourcePrefersEmpyrealArrowThenProcOverGcd(bool empyrealArrow, bool repertoireChanged, bool gcdUsed, string expected) =>
        Assert.Equal(expected, BardProbeLines.SoulSource(empyrealArrow, repertoireChanged, gcdUsed));

    [Fact]
    public void ARepertoireIncreaseEmitsSongProcOnceAndLinksTheSoulDelta()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 10)));
        probe.ObserveFrame(Frame(4_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 10)));
        probe.ObserveFrame(Frame(4_100, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 15)));

        var line = Assert.Single(log.InfosMatching("WORLD songProc"));
        Assert.Contains("checkIndex=1", line);
        Assert.Contains("repBefore=0", line);
        Assert.Contains("repAfter=1", line);
        Assert.Contains("soulBefore=10", line);
        Assert.Contains("soulAfter=15", line);
        Assert.Contains("source=natural", line);

        var link = Assert.Single(log.InfosMatching("WORLD link"));
        Assert.Contains("soulDelta=5", link);
        Assert.Contains("soulSource=proc", link);
    }

    // 没有中间帧的旧场景：提交与量谱变化落在同一时刻，"自上帧以来"也够用。
    // 这条同时钉住 3558 这个 id 与 GCD/非 GCD 的分类。
    [Fact]
    public void SongProcSourceUsesTheLastUseSinceThePreviousFrame()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();
        var target = default(ResolvedActionTarget);

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0)));
        probe.ObserveUse(
            SchedulerScaffold.Intent(3558),
            3558,
            target,
            ActionUseResult.Success,
            Frame(2_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0)));
        probe.ObserveFrame(Frame(2_000, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 0)));

        Assert.Contains("source=ea", Assert.Single(log.InfosMatching("WORLD songProc")));
    }

    // 真机上九天提交与它的诗心差 70–80 ms，中间还夹着若干帧；那些帧会把 `_lastFrameMs` 推过提交时刻，
    // 用"自上帧以来"会把这一发判丢、又因为 3 秒边界号已经写过而被整行吞掉。
    // 这条复现那个形状：先写一条同边界的自然判定，再让九天在几帧之后给一层，两行都要在。
    [Fact]
    public void SongProcSourceSurvivesFramesBetweenUseAndGaugeChange()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();
        var target = default(ResolvedActionTarget);

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0)));
        probe.ObserveFrame(Frame(1_100, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 5)));
        probe.ObserveUse(
            SchedulerScaffold.Intent(3558),
            3558,
            target,
            ActionUseResult.Success,
            Frame(2_000, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 5)));
        probe.ObserveFrame(Frame(2_030, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 5)));
        probe.ObserveFrame(Frame(2_070, Gauge(BardSong.ArmysPaeon, repertoire: 2, soul: 10)));

        var lines = log.InfosMatching("WORLD songProc");
        Assert.Equal(2, lines.Length);
        Assert.Contains("source=natural", lines[0]);
        Assert.Contains("source=ea", lines[1]);
        Assert.Contains("checkIndex=2", lines[1]);
        Assert.Contains("boundaryIndex=5", lines[1]);
        Assert.Contains("soulSource=ea", log.InfosMatching("WORLD link").Last());
    }

    // 贤者段九天不存层数，只给 +5 灵魂之声：`songProc` 一行都不该有，但 `link` 要把这 +5 归因到九天，
    // 不能落到 `trait`。真机日志里这一发曾经只剩 `soulSource=trait`。
    [Fact]
    public void EmpyrealArrowInMagesBalladAttributesSoulWithoutARepertoireProc()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();
        var target = default(ResolvedActionTarget);

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.MagesBallad, repertoire: 0, soul: 10)));
        probe.ObserveUse(
            SchedulerScaffold.Intent(3558),
            3558,
            target,
            ActionUseResult.Success,
            Frame(1_500, Gauge(BardSong.MagesBallad, repertoire: 0, soul: 10)));
        probe.ObserveFrame(Frame(1_570, Gauge(BardSong.MagesBallad, repertoire: 0, soul: 15)));

        Assert.Empty(log.InfosMatching("WORLD songProc"));
        var link = Assert.Single(log.InfosMatching("WORLD link"));
        Assert.Contains("soulDelta=5", link);
        Assert.Contains("soulSource=ea", link);
        Assert.Contains("repDelta=0", link);
    }

    // 归因窗口过期后的一次自然判定仍要是 `natural`：窗口够宽只够覆盖一次提交的多帧延迟，
    // 不能把后面的判定也顺手标成九天给的。
    [Fact]
    public void AnExpiredEmpyrealArrowDoesNotRelabelALaterNaturalProc()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();
        var target = default(ResolvedActionTarget);

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0)));
        probe.ObserveUse(
            SchedulerScaffold.Intent(3558),
            3558,
            target,
            ActionUseResult.Success,
            Frame(2_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0)));
        // 中间帧推进 `_lastFrameMs`，把"自上帧以来"那一半也关掉，让这一条只测归因窗口过期。
        probe.ObserveFrame(Frame(2_500, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0)));
        probe.ObserveFrame(Frame(3_500, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 5, remainMs: 29_500)));

        Assert.Contains("source=natural", Assert.Single(log.InfosMatching("WORLD songProc")));
        Assert.Contains("soulSource=proc", Assert.Single(log.InfosMatching("WORLD link")));
    }

    // 相邻两个 3 秒边界的两条读数：边界号不同就是两条，`songElapsed` 取自量谱剩余时间而不是帧时刻。
    // 真机日志里 `songElapsed=2921`（边界 0）与 `3044`（边界 1）相隔 123 ms，看起来像同一条判定
    // 写了两遍——边界号是唯一的区分依据。
    [Fact]
    public void ProcsInDifferentBoundariesWriteOneLineEachWithItsOwnBoundaryIndex()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0, remainMs: 30_500)));
        probe.ObserveFrame(Frame(1_123, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 5, remainMs: 30_500)));
        probe.ObserveFrame(Frame(1_246, Gauge(BardSong.ArmysPaeon, repertoire: 2, soul: 10, remainMs: 29_500)));

        var lines = log.InfosMatching("WORLD songProc");
        Assert.Equal(2, lines.Length);
        Assert.Contains("songElapsed=14500", lines[0]);
        Assert.Contains("boundaryIndex=4", lines[0]);
        Assert.Contains("songElapsed=15500", lines[1]);
        Assert.Contains("boundaryIndex=5", lines[1]);
    }

    // 同一个 3 秒边界里两次诗心读数 → 只写一条：`checkIndex` 是"记到第几次"，不是"看到第几次"。
    [Fact]
    public void ProcsInTheSameBoundaryWriteOneLine()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0, remainMs: 30_000)));
        probe.ObserveFrame(Frame(1_100, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 5, remainMs: 29_500)));
        probe.ObserveFrame(Frame(1_200, Gauge(BardSong.ArmysPaeon, repertoire: 2, soul: 10, remainMs: 29_000)));

        var line = Assert.Single(log.InfosMatching("WORLD songProc"));
        Assert.Contains("boundaryIndex=5", line);
        Assert.Contains("checkIndex=1", line);
    }

    [Fact]
    public void UnchangedGaugeDoesNotRepeatSongProc()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        var gauge = Gauge(BardSong.ArmysPaeon, repertoire: 2, soul: 30);
        probe.ObserveFrame(Frame(1_000, gauge));
        probe.ObserveFrame(Frame(2_000, gauge));
        probe.ObserveFrame(Frame(3_000, gauge));

        Assert.Empty(log.InfosMatching("WORLD songProc"));
        Assert.Empty(log.InfosMatching("WORLD muse"));
    }

    [Fact]
    public void SwitchingSongsResetsTheCheckIndex()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 0)));
        probe.ObserveFrame(Frame(4_000, Gauge(BardSong.ArmysPaeon, repertoire: 1, soul: 5)));
        probe.ObserveFrame(Frame(8_000, Gauge(BardSong.MagesBallad, repertoire: 0, soul: 5)));
        probe.ObserveFrame(Frame(11_000, Gauge(BardSong.MagesBallad, repertoire: 1, soul: 10)));

        var lines = log.InfosMatching("WORLD songProc");
        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.Contains("checkIndex=1", line));

        // 切歌那一帧灵魂之声没变：`soulDelta=0` 且来源写 `-`，不要拿旧动作顶一个来源。
        var switchLink = log.InfosMatching("WORLD link").First(line => line.Contains("song=MagesBallad"));
        Assert.Contains("soulDelta=0", switchLink);
        Assert.Contains("soulSource=-", switchLink);
    }

    [Fact]
    public void ChangingGcdDurationEmitsMuseWithRepAndSong()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 2, soul: 0), gcdDurationMs: 2_500));
        probe.ObserveFrame(Frame(2_000, Gauge(BardSong.ArmysPaeon, repertoire: 2, soul: 0), gcdDurationMs: 2_425));

        var line = Assert.Single(log.InfosMatching("WORLD muse"));
        Assert.Contains("rep=2", line);
        Assert.Contains("museStacks=-", line);
        Assert.Contains("remainMs=-", line);
        Assert.Contains("gcdDurationMs=2425", line);
        Assert.Contains("sourceSong=ArmysPaeon", line);
    }

    // 切歌拿 Muse 的那一刻诗心已经归零：`rep` 必须是 0，`museStacks` 仍然是 `-`。
    // 把 `rep` 当 `stacks` 写，正好在加速开始的那一帧报"0 层"——这条钉住它。
    [Fact]
    public void MuseAfterSongSwitchDoesNotReportTheNewSongsRepertoireAsMuseStacks()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 4, soul: 0), gcdDurationMs: 2_100));
        probe.ObserveFrame(Frame(2_000, Gauge(BardSong.MagesBallad, repertoire: 0, soul: 0), gcdDurationMs: 2_125));

        var line = log.InfosMatching("WORLD muse").Last();
        Assert.Contains("rep=0", line);
        Assert.Contains("museStacks=-", line);
        Assert.Contains("sourceSong=MagesBallad", line);
    }

    [Fact]
    public void SoulOnlyChangeEmitsALinkWithoutAProc()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        probe.ObserveFrame(Frame(1_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 10)));
        probe.ObserveFrame(Frame(2_000, Gauge(BardSong.ArmysPaeon, repertoire: 0, soul: 15)));

        var link = Assert.Single(log.InfosMatching("WORLD link"));
        Assert.Contains("soulDelta=5", link);
        Assert.Contains("soulSource=trait", link);
        Assert.Contains("repDelta=0", link);
    }

    // 非包职业（这里没有注册任何量谱种类为 Monk/Paladin 的包）也要有"只报种类"的那一行：
    // 首帧一行、同种不重复、换种类再来一行。这一行归宿主，不是包的职责。
    [Fact]
    public void NonPackGaugeEmitsOneKindOnlyLinePerKindChange()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();

        probe.ObserveFrame(KindFrame(1_000, JobGaugeKind.Monk));
        probe.ObserveFrame(KindFrame(2_000, JobGaugeKind.Monk));
        probe.ObserveFrame(KindFrame(3_000, JobGaugeKind.Paladin));

        var lines = log.InfosMatching("WORLD gauge");
        Assert.Equal(2, lines.Length);
        Assert.Equal("WORLD gauge | t=1000 | gauge=Monk", lines[0]);
        Assert.Equal("WORLD gauge | t=3000 | gauge=Paladin", lines[1]);
    }

    // 账本要的是"这一发打出前"手里的层数（`analyze inventory` 的 `c`）。帧在每帧开头采样、
    // 提交发生在帧被消费的过程中，所以快照里的 `CurrentCharges` 就是消费前的值；
    // 不能用提交之后实时读的 `chg`——那会写出"0 层打碎心箭"这种物理不可能的行。
    [Fact]
    public void UseLineReportsTheChargesBeforeConsumption()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();
        var frame = ChargeFrame(2_000, HeartbreakShot, current: 3, maximum: 3);

        probe.ObserveUse(SchedulerScaffold.Intent(HeartbreakShot), HeartbreakShot, default, ActionUseResult.Success, frame);

        Assert.Equal("3", Field(Assert.Single(log.InfosMatching("WORLD use")), "chgBefore"));
    }

    // 同一帧里同一动作提交两次：两份帧快照都是 3 层，第二行必须扣掉本帧已经花掉的那一层。
    // 只抄快照会让两行都写 3，账本就把第二发也当成 3 层打出去的。
    [Fact]
    public void TwoUsesOfTheSameActionInOneFrameReportThreeThenTwo()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();
        var frame = ChargeFrame(2_000, HeartbreakShot, current: 3, maximum: 3);
        var intent = SchedulerScaffold.Intent(HeartbreakShot);

        probe.ObserveUse(intent, HeartbreakShot, default, ActionUseResult.Success, frame);
        probe.ObserveUse(intent, HeartbreakShot, default, ActionUseResult.Success, frame);

        var lines = log.InfosMatching("WORLD use");
        Assert.Equal(2, lines.Length);
        Assert.Equal("3", Field(lines[0], "chgBefore"));
        Assert.Equal("2", Field(lines[1], "chgBefore"));
    }

    // 没有充能池的动作写 `-`：普通动作在帧里也可能报 1/1（`MemApiAction.MaxCharges` 把无充能
    // 动作夹到 1），只有包声明过的单层池与上限 ≥2 的多充能动作才写数字；`0` 是"真的 0 层"。
    [Fact]
    public void UseLineWritesDashWhenTheActionHasNoChargePool()
    {
        var log = new RecordingPluginLog();
        CoreLogger.SetDalamudLog(log.Log);
        var probe = CreateProbe();
        var frame = ChargeFrame(2_000, 3559, current: 1, maximum: 1);

        probe.ObserveUse(SchedulerScaffold.Intent(3559), 3559, default, ActionUseResult.Success, frame);

        Assert.Equal("-", Field(Assert.Single(log.InfosMatching("WORLD use")), "chgBefore"));
    }

    // 按 ` | ` 切字段取 `key` 的值：断言语义（解析后的字段），不断言整行字符串——
    // 探针行还会继续长字段，整行全等会让每次加列都改一遍断言。
    private static string Field(string line, string key)
    {
        foreach (var field in line.Split(" | "))
        {
            var separator = field.IndexOf('=');
            if (separator > 0 && field[..separator] == key)
                return field[(separator + 1)..];
        }

        return "<missing>";
    }

    // 碎心箭：3 层、15 秒/层（`BardActionTable.cs:377`），账本盯着的一类充能动作。
    private const uint HeartbreakShot = 36975;

    private static CombatFrame ChargeFrame(long atMs, uint actionId, byte current, byte maximum) =>
        BuildFrame(atMs, gauge: null, gcdDurationMs: null, new[] { ChargeState(actionId, current, maximum) });

    private static ActionStateSnapshot ChargeState(uint actionId, byte current, byte maximum) =>
        new(
            SchedulerScaffold.Intent(actionId).ActionKey,
            Availability.Available,
            actionId,
            actionId,
            IsUnlocked: true,
            IsUsable: true,
            CooldownDurationMs: 15_000,
            CooldownRemainingMs: 0,
            CurrentCharges: current,
            MaximumCharges: maximum,
            NextChargeRemainingMs: 0,
            CastTimeMs: 0,
            AnimationLockMs: 600,
            RecastGroup: 9,
            RangeYalms: 25f,
            TargetCompatibility: ActionTargetCompatibility.Hostile);

    private static WorldProbe CreateProbe() => new(
        new Configuration { Probe = new ProbeSettings { Enabled = true, SampleIntervalMs = 1_000 } },
        CombatRoutineServiceStubs.Action(),
        CombatRoutineServiceStubs.Aura());

    private static BardGauge Gauge(BardSong song, byte repertoire, byte soul, long remainMs = 30_000) =>
        new(song, remainMs, repertoire, soul, BardCoda.None, BardCoda.None, BardCoda.None);

    private static CombatFrame Frame(long atMs, BardGauge? gauge, long? gcdDurationMs = null) =>
        BuildFrame(atMs, gauge is { } value ? new JobGaugePayload(JobGaugeKind.Bard, 1, value) : null, gcdDurationMs);

    private static CombatFrame KindFrame(long atMs, JobGaugeKind kind) =>
        BuildFrame(atMs, new JobGaugePayload(kind, 1, null), gcdDurationMs: null);

    private static CombatFrame BuildFrame(long atMs, JobGaugePayload? gauge, long? gcdDurationMs, ReadOnlyMemory<ActionStateSnapshot> actionStates = default)
    {
        var window = new ExecutionWindow(
            GcdCycle: 0,
            GcdDurationMs: gcdDurationMs,
            GcdRemainingMs: 0,
            GcdQueueOpenMs: null,
            AnimationLockRemainingMs: null,
            EstimatedLatencyMs: null,
            SafetyMarginMs: null,
            WeaveLockBudgetMs: null,
            WeavesThatFit: 0,
            AllowedWeaves: 0,
            ConfirmedWeaveCount: 0,
            SubmittedWeaveReservations: 0,
            SubmittedReservations: 0,
            RemainingWeaveCapacity: 0,
            CanSubmitGcd: false,
            OgcdQueueOpen: false,
            CanSubmitOgcd: false,
            SecondHalfOpen: false,
            ClosedForCycle: false);

        return new CombatFrame(
            new CombatFrameHeader(atMs, 0, 1),
            default,
            default,
            ReadOnlyMemory<PartyMemberSnapshot>.Empty,
            ReadOnlyMemory<EntitySnapshot>.Empty,
            ReadOnlyMemory<StatusSnapshot>.Empty,
            gauge,
            actionStates,
            default,
            window,
            default,
            default,
            default,
            default);
    }
}
