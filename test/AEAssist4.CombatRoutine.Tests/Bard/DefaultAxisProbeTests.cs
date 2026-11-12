using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 固定 120 秒默认轴的零改动预演：用现成的时间轴声明机制，给同一场战斗注入
/// "每 120 秒的 [5s, 25s) 允许开爆发、其余时段禁止"的声明，与无声明臂对照。
///
/// <para>
/// 目的地是把用户第二次真机复测的三个观察量化成离线读数：团辅是否成组（OBS1）、
/// 开场双 DoT 是否相邻（OBS2）、第二轮开场曲是否不再落在团辅之后（OBS3），
/// 以及威力吞吐是否下降。两类臂都不改生产代码——只差一份爆发时段声明，
/// 于是差异只能来自 <c>GreedyCandidates</c> 那道现成的窗外禁门。
/// </para>
/// <para>
/// 相位同源：声明窗口按 <c>SimulatedPartySpec.Default</c> 的 120 秒 / [5s,25s) 写，
/// 与 <c>DirectiveFeatures.PartyWindow</c>、包观察层是同一份口径。
/// </para>
/// </summary>
public sealed class DefaultAxisProbeTests
{
    static DefaultAxisProbeTests() => TrainingWorld.Configure(allowResearch: true);

    private readonly ITestOutputHelper _output;

    public DefaultAxisProbeTests(ITestOutputHelper output) => _output = output;

    private const int DurationMs = 150_000;
    private const long CycleMs = 120_000;
    private const long WindowStartMs = 5_000;
    private const long WindowLengthMs = 20_000;

    private static readonly uint[] PartyBuffs = [101, 118, 25785, 107];
    private static readonly uint[] Songs = [3559, 114, 116];
    private const uint Minuet = 3559;
    private const uint Stormbite = 7407;
    private const uint CausticBite = 7406;

    /// <summary>无声明臂与固定轴臂各跑一场，把三观察判据和威力读数打出来。</summary>
    [Fact]
    public void TheFixedAxisChangesTheShapeAndTheReadingsArePrinted()
    {
        var blind = Run("blind", []);
        var axis = Run("axis", AxisWindows());

        foreach (var (name, run) in new[] { blind, axis })
        {
            var buffTimes = Times(run, PartyBuffs);
            var songTimes = Times(run, Songs);
            var storm = First(run, Stormbite);
            var caustic = First(run, CausticBite);
            var minuets = Times(run, [Minuet]);

            var obs1Worst = WorstSpan(buffTimes);
            var obs2 = storm >= 0 && caustic >= 0 ? Math.Abs(storm - caustic) : long.MaxValue;
            var obs3Worst = WorstLead(minuets, buffTimes);

            _output.WriteLine(
                $"ARM={name} potency={run.TotalPotency} objective={run.ObjectiveValue:F1} " +
                $"trace={run.Trace.Count} buffs={buffTimes.Count} songs={songTimes.Count}");
            _output.WriteLine(
                $"  buffs=[{string.Join(',', buffTimes)}] minuets=[{string.Join(',', minuets)}] " +
                $"storm={storm} caustic={caustic}");
            _output.WriteLine(
                $"  OBS1 worstSpan={obs1Worst} OBS2 dotPairDiff={obs2} OBS3 worstLead={obs3Worst}");
        }

        Assert.True(blind.Item2.Trace.Count > 0);
        Assert.True(axis.Item2.Trace.Count > 0);
    }

    /// <summary>
    /// 真机 <c>timeline=&lt;none&gt;</c> 的等价臂：不注入任何爆发时段声明。
    /// 默认轴落地后，四件团辅应全部落在每 120 秒的 [5s, 25s) 支持窗内——
    /// 这是 OBS1 的时钟部分，也是唯一能离线钉住、且判据与真机同源的一条。
    /// </summary>
    [Fact]
    public void WithoutADeclarationTheDefaultAxisClustersPartyBuffsIntoTheWindows()
    {
        var run = Run("blind", []).Item2;
        var buffs = Times(run, PartyBuffs);

        Assert.NotEmpty(buffs);
        foreach (var at in buffs)
        {
            var phase = (at - WindowStartMs) % CycleMs;
            if (phase < 0)
                phase += CycleMs;
            Assert.True(phase < WindowLengthMs,
                $"party buff at {at}ms falls outside the fixed [5s,25s) axis window");
        }
    }

    /// <summary>真机等价臂：开场曲不晚于第一件团辅（OBS3 的方向）。</summary>
    [Fact]
    public void WithoutADeclarationTheOpeningSongDoesNotTrailThePartyBuffs()
    {
        var run = Run("blind", []).Item2;
        var firstBuff = Times(run, PartyBuffs);
        var firstSong = Times(run, Songs);

        Assert.NotEmpty(firstBuff);
        Assert.NotEmpty(firstSong);
        Assert.True(firstSong[0] <= firstBuff[0],
            $"opening song {firstSong[0]}ms trails the first party buff {firstBuff[0]}ms");
    }

    private static (string, EpisodeResult) Run(string name, IReadOnlyList<TimelineBurstWindow> burstWindows)
    {
        var schedule = new FightSchedule(new TimelineSchedule(DurationMs, [], [], [], burstWindows));
        var policy = BardPolicy.Create();
        policy.Timeline = BardTimelineAdapter.From(schedule.Timeline);
        var runner = new BardEpisodeRunner(policy, openerPlanKey: null);
        var result = runner.Run(
            new EpisodeOptions(DurationMs: DurationMs, Schedule: schedule, FeedTimeline: true),
            new EpisodeScenario(name, Schedule: schedule, DurationMs: DurationMs));
        return (name, result);
    }

    /// <summary>每 120 秒一个 [起点+5s, 起点+25s) 的允许窗；声明了允许窗即意味着窗外禁开。</summary>
    private static List<TimelineBurstWindow> AxisWindows()
    {
        var windows = new List<TimelineBurstWindow>();
        for (var cycle = 0L; cycle * CycleMs < DurationMs; cycle++)
        {
            var start = cycle * CycleMs + WindowStartMs;
            windows.Add(new TimelineBurstWindow(start, start + WindowLengthMs, TimelineBurstMode.Allowed));
        }
        return windows;
    }

    private static List<long> Times(EpisodeResult run, uint[] ids)
    {
        var result = new List<long>();
        foreach (var step in run.Trace)
        {
            if (Array.IndexOf(ids, step.ActionId) >= 0)
                result.Add(step.AtMs);
        }
        result.Sort();
        return result;
    }

    private static long First(EpisodeResult run, uint id)
    {
        foreach (var step in run.Trace)
        {
            if (step.ActionId == id)
                return step.AtMs;
        }
        return -1;
    }

    /// <summary>把团辅按 30 秒间隙切轮，返回各轮内最大 span。</summary>
    private static long WorstSpan(List<long> times)
    {
        if (times.Count == 0)
            return long.MaxValue;
        long worst = 0, first = times[0], last = times[0];
        for (var i = 1; i < times.Count; i++)
        {
            if (times[i] - last > 30_000)
            {
                worst = Math.Max(worst, last - first);
                first = times[i];
            }
            last = times[i];
        }
        return Math.Max(worst, last - first);
    }

    /// <summary>第二轮起每发开场曲前 40 秒的团辅簇，lead = 曲 − 簇首；取最大值。</summary>
    private static long WorstLead(List<long> minuets, List<long> buffs)
    {
        long worst = 0;
        foreach (var song in minuets)
        {
            if (song < CycleMs)
                continue;
            long? clusterFirst = null;
            foreach (var buff in buffs)
            {
                if (buff <= song && song - buff <= 40_000)
                {
                    clusterFirst = clusterFirst is null ? buff : Math.Min(clusterFirst.Value, buff);
                }
            }
            if (clusterFirst is { } first)
                worst = Math.Max(worst, song - first);
        }
        return worst;
    }
}
