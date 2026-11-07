using System.Reflection;
using AEAssist4.CombatRoutine.DataPipeline.Alignment;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// P0-⓪ 事实对齐的门禁：常量一致性（反射读 Simulation 与读数命令的私有常量）与读数逻辑在合成数据上的手算复核。
/// 不读真实 artifacts（见本目录 AGENTS.md）；合成样本的期望值都在断言旁手算写明，可独立复算。
/// </summary>
public sealed class LearnedFactAlignmentTests
{
    private static readonly int Bard = (int)JobIds.Current.Actor("factAlignment", "bard");
    private static readonly ulong TargetA = (ulong)JobIds.Current.Actor("factAlignment", "targetA");
    private static readonly ulong TargetB = (ulong)JobIds.Current.Actor("factAlignment", "targetB");
    private static readonly uint Caustic = FidelityReplayFacts.StatusGuidOffset + JobIds.Current.Statuses.CausticBite;
    private static readonly uint Storm = FidelityReplayFacts.StatusGuidOffset + JobIds.Current.Statuses.Stormbite;
    private static readonly uint IronJaws = JobIds.Current.Actions.IronJaws;
    private static readonly uint Gcd = JobIds.Current.Actions.CausticBite;

    [Fact]
    public void DotGraceDefaultMatchesTheSimulatedRefreshOnlyGrace()
    {
        // 模拟世界里的 1 900 ms 是未认证过渡补丁（test/AEAssist4.Simulation/AGENTS.md:42）；读数默认值必须与之逐位相同。
        var simulated = ReadConst(typeof(SimulatedCombatWorld), "RefreshOnlyGraceMs");
        var reading = ReadConst(typeof(FactAlignmentCommand), "DefaultGraceMs");
        Assert.Equal(1_900L, simulated);
        Assert.Equal(simulated, reading);
    }

    [Fact]
    public void GlobalTickPhaseUsesTheSameThreeSecondPeriodAsTheSimulation()
    {
        // 全局 3 s 跳伤周期：模拟世界的 DotTickIntervalMs（= BardJobFacts.DotTickMs）必须等于读数周期。
        var simulated = ReadConst(typeof(SimulatedCombatWorld), "DotTickIntervalMs");
        Assert.Equal(3_000L, simulated);
        Assert.Equal(AlignmentIds.GlobalTickMs, simulated);
    }

    [Fact]
    public void SharedGlobalClockGivesZeroPhaseDifferenceAndGridCadence()
    {
        // 12 个目标，每个目标：烈毒咬跳伤 103000/106000/109000/112000；狂风蚀箭同样四跳（同相）。
        // 手算：每目标相位差 0 → 12 个 0；同 DoT 相邻间隔 3000×3，每 DoT 每目标 3 个，共 12×2×3 = 72 个，全部落网格；
        // 第一跳延迟：烈毒咬 103000−101000=2000，狂风蚀箭 103000−101500=1500，各 12 条。
        var probe = TickPhaseReading.Probe([SharedClockParse(stormOffsetMs: 0, targets: 12)]);
        Assert.Equal(12, probe.PhaseDiffsMs.Count);
        Assert.All(probe.PhaseDiffsMs, diff => Assert.Equal(0d, diff, precision: 6));
        Assert.Equal(72, probe.CadenceTotal);
        Assert.Equal(72, probe.CadenceOnGrid);
        Assert.Equal(24, probe.FirstTickDelaysMs.Count);
        Assert.Equal(12, probe.FirstTickDelaysMs.Count(delay => delay == 1_500));
        Assert.Equal(12, probe.FirstTickDelaysMs.Count(delay => delay == 2_000));

        var readings = TickPhaseReading.ToReadings(probe);
        Assert.Equal("对齐", Find(readings, "dot-tick-phase-shared").Verdict);
        Assert.Equal("对齐", Find(readings, "dot-tick-grid").Verdict);
        Assert.Equal("对齐", Find(readings, "dot-first-tick-delay").Verdict);
    }

    [Fact]
    public void AStormPhaseOffsetOfHalfAPeriodIsReadAsDeviation()
    {
        // 负对照：狂风蚀箭相位右移 1500 ms，12 个目标。手算相位差 = 1500（环形距离恰为半周期），远大于 ±50 ms，判偏差。
        var probe = TickPhaseReading.Probe([SharedClockParse(stormOffsetMs: 1_500, targets: 12)]);
        Assert.Equal(12, probe.PhaseDiffsMs.Count);
        Assert.All(probe.PhaseDiffsMs, diff => Assert.Equal(1_500d, diff, precision: 6));

        var readings = TickPhaseReading.ToReadings(probe);
        Assert.Equal("偏差", Find(readings, "dot-tick-phase-shared").Verdict);
    }

    [Fact]
    public void DotGraceBoundsComeFromCastTimeGapsAndDecideAgainstTheSetting()
    {
        // 目标 A：烈毒咬 t=0 施加；伶牙俐齿 t=45500（到期 45000，gap=500），t=46000 刷新 → 成功。
        // 目标 B：烈毒咬 t=0 施加；伶牙俐齿 t=49000（gap=4000），之后无刷新 → 失败。
        // 手算：成功下界 500，失败上界 4000；1900 ∈ (500, 4000) → 对齐；设 5000 ≥ 上界 → 偏差。
        var events = new List<AlignmentEvent>
        {
            Apply(0, "applydebuff", TargetA, Caustic),
            Apply(0, "applydebuff", TargetB, Caustic),
            Cast(45_500, TargetA, IronJaws, 0),
            Apply(46_000, "refreshdebuff", TargetA, Caustic),
            Cast(49_000, TargetB, IronJaws, 1),
        };
        var parse = new AlignmentParse("SYNTH-GRACE", 1, 0, 100_000, Bard, Renumber(events));
        var probe = DotGraceReading.Probe([parse]);

        Assert.Equal(2, probe.Casts);
        Assert.Equal(0, probe.Excluded);
        Assert.Equal(2, probe.Samples);
        Assert.Equal(1, probe.Successes);
        Assert.Equal(1, probe.Failures);
        Assert.Equal(500d, probe.RawLowerMs);
        Assert.Equal(4_000d, probe.RawUpperMs);

        Assert.Equal("对齐", DotGraceReading.ToReading(probe, 1_900).Verdict);
        Assert.Equal("偏差", DotGraceReading.ToReading(probe, 5_000).Verdict);
    }

    [Fact]
    public void DotGraceWithoutAnyPostExpiryCastIsUnverifiable()
    {
        // 所有伶牙俐齿施放都在到期之前（raw ≤ 0）→ 没有到期后观测，宽限无法判定，不得判对齐。
        var events = new List<AlignmentEvent>
        {
            Apply(0, "applydebuff", TargetA, Caustic),
            Cast(20_000, TargetA, IronJaws, 0),
            Apply(20_500, "refreshdebuff", TargetA, Caustic),
        };
        var parse = new AlignmentParse("SYNTH-NOPOST", 1, 0, 60_000, Bard, Renumber(events));
        var reading = DotGraceReading.ToReading(DotGraceReading.Probe([parse]), 1_900);
        Assert.Equal("无法判定", reading.Verdict);
        Assert.Null(reading.Deviation);
    }

    [Fact]
    public void GcdIntervalWithoutSongIsTwoPointFiveSecondsAndAligned()
    {
        // 手算：35 次 GCD 等间隔 2500 → 34 个间隔，全部无歌；中位 2500，偏差 0。
        var events = new List<AlignmentEvent>();
        for (var index = 0; index < 35; index++)
            events.Add(new AlignmentEvent(index * 2_500L, "cast", Bard, null, Gcd, null, null, null, index));
        var parse = new AlignmentParse("SYNTH-GCD", 1, 0, 90_000, Bard, events);

        var reading = GcdIntervalReading.Read([parse], new HashSet<uint> { Gcd });
        Assert.Equal(34, reading.Samples);
        Assert.Equal("对齐", reading.Verdict);
        Assert.Equal(0d, reading.Deviation);
    }

    private static AlignmentParse SharedClockParse(long stormOffsetMs, int targets)
    {
        var events = new List<AlignmentEvent>();
        for (var index = 0; index < targets; index++)
        {
            var target = TargetA + (ulong)index;
            events.Add(Apply(101_000, "applydebuff", target, Caustic));
            events.Add(Apply(101_500, "applydebuff", target, Storm));
            foreach (var tick in new long[] { 103_000, 106_000, 109_000, 112_000 })
            {
                events.Add(Tick(tick, target, Caustic));
                events.Add(Tick(tick + stormOffsetMs, target, Storm));
            }
        }

        return new AlignmentParse("SYNTH-TICK", 1, 100_000, 120_000, Bard, Renumber(events));
    }

    private static AlignmentEvent Apply(long timestamp, string type, ulong target, uint guid) =>
        new(timestamp, type, Bard, target, guid, null, null, 45_000, 0);

    private static AlignmentEvent Cast(long timestamp, ulong target, uint guid, int order) =>
        new(timestamp, "cast", Bard, target, guid, null, null, null, order);

    private static AlignmentEvent Tick(long timestamp, ulong target, uint guid) =>
        new(timestamp, "damage", Bard, target, guid, 1.0, 100, null, 0);

    private static List<AlignmentEvent> Renumber(List<AlignmentEvent> events)
    {
        var result = new List<AlignmentEvent>(events.Count);
        for (var index = 0; index < events.Count; index++)
            result.Add(events[index] with { Order = index });
        return result;
    }

    private static FactReading Find(IEnumerable<FactReading> readings, string id) =>
        Assert.Single(readings, reading => reading.Id == id);

    private static long ReadConst(Type type, string name)
    {
        var field = type.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(field);
        return (long)field.GetRawConstantValue()!;
    }
}
