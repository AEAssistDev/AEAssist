using System.Text;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// M1：诗人校准要的三组 `WORLD` 行（`songProc` / `link` 的灵魂之声增量 / `muse`）。
// 探针只写帧上已有的事实：`-` 是"读不到"，不是 0；`source` 是**自上帧以来**的相关性，不是因果。
// 与 `SimulatorBardScenarioTests` 同一个 collection：都换进程级的 `CoreLogger` Dalamud 双写目标。
[Collection("CoreLogger Dalamud sink")]
public class WorldProbeBardLinesTests
{
    [Fact]
    public void SongProcLineCarriesBeforeAndAfter()
    {
        var builder = WorldProbeLines.Begin(new StringBuilder(), "songProc", 1_000);
        WorldProbeLines.AppendSongProc(builder, 3_000, 2, 1, 2, 40, 45, "ea");

        Assert.Equal(
            "WORLD songProc | t=1000 | songElapsed=3000 | checkIndex=2 | repBefore=1 | repAfter=2 | soulBefore=40 | soulAfter=45 | source=ea",
            builder.ToString());
    }

    [Fact]
    public void MuseLineWritesDashForFactsTheFrameDoesNotCarry()
    {
        var builder = WorldProbeLines.Begin(new StringBuilder(), "muse", 2_500);
        WorldProbeLines.AppendMuse(builder, 3, null, null, null, "ArmysPaeon", 12_345);

        Assert.Equal(
            "WORLD muse | t=2500 | rep=3 | museStacks=- | remainMs=- | gcdDurationMs=- | sourceSong=ArmysPaeon | songRemain=12345",
            builder.ToString());
    }

    [Theory]
    [InlineData(true, true, "ea")]
    [InlineData(false, true, "trait")]
    [InlineData(false, false, "natural")]
    public void SongProcSourceIsACorrelationLabel(bool usedEmpyrealArrow, bool usedAnything, string expected) =>
        Assert.Equal(expected, WorldProbeLines.SongProcSource(usedEmpyrealArrow, usedAnything));

    [Theory]
    [InlineData(true, true, "proc")]
    [InlineData(false, true, "gcd")]
    [InlineData(false, false, "trait")]
    public void SoulSourcePrefersProcOverGcd(bool repertoireChanged, bool gcdUsed, string expected) =>
        Assert.Equal(expected, WorldProbeLines.SoulSource(repertoireChanged, gcdUsed));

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

    // 归因是"自上帧以来"，不是严格同帧：提交在 `Advance` 之前、量谱在 `Advance` 里变，
    // 真机上这两件事常常差一帧。这条同时钉住 3558 这个 id 与 GCD/非 GCD 的分类。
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
    // 旧版把 `rep` 当 `stacks` 写，正好在加速开始的那一帧报"0 层"——这条钉住它。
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

    private static WorldProbe CreateProbe() => new(
        new Configuration { Probe = new ProbeSettings { Enabled = true, SampleIntervalMs = 1_000 } },
        CombatRoutineServiceStubs.Action(),
        CombatRoutineServiceStubs.Aura());

    private static BardGauge Gauge(BardSong song, byte repertoire, byte soul) =>
        new(song, 30_000, repertoire, soul, BardCoda.None, BardCoda.None, BardCoda.None);

    private static CombatFrame Frame(long atMs, BardGauge? gauge, long? gcdDurationMs = null)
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
            gauge is { } value ? new JobGaugePayload(JobGaugeKind.Bard, 1, value) : null,
            ReadOnlyMemory<ActionStateSnapshot>.Empty,
            default,
            window,
            default,
            default,
            default,
            default);
    }
}
