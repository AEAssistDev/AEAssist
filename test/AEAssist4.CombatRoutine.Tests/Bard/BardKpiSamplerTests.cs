using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// A2：只读 KPI 采样器（`--kpi` / `EpisodeOptions.CollectKpi`）。三条不变量：
// 关掉时读数逐位不变；打开时同 seed 两跑逐位相同；每个 GCD 周期至少有一条 Ready 采样。
// 直接 API 三条钉住去重 / 容量 / 时间倒退。
public class BardKpiSamplerTests
{
    // 机制 profile 仍是研究口径：与命令行 `--allow-research` 同一个开关。配置只在静态构造里跑一次。
    static BardKpiSamplerTests()
    {
        TrainingWorld.Configure(allowResearch: true);
        // 与 `EpisodeRunnerTests` 同一条注册链；`EpisodeScenario.Free` 本身不带 boss 轴，但保持同一份 setup。
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    private const int EpisodeMs = 8_000;

    // 场景自带时长优先于 `EpisodeOptions.DurationMs`：钉 8 秒，一套测试才跑得快。
    private static readonly EpisodeScenario Scenario = new("free", DurationMs: EpisodeMs);

    [Fact]
    public void KpiSamplingIsBitIdenticalForTheSameSeed()
    {
        var options = new EpisodeOptions(DurationMs: EpisodeMs, CollectKpi: true);

        var first = Run(options);
        var second = Run(options);

        var firstSamples = Assert.IsType<BardKpiSamples>(first.KpiSamples);
        var secondSamples = Assert.IsType<BardKpiSamples>(second.KpiSamples);
        Assert.True(firstSamples.Frames.Count > 0, "the sampler recorded no frames");
        Assert.Equal(firstSamples.Frames.Count, secondSamples.Frames.Count);

        for (var frameIndex = 0; frameIndex < firstSamples.Frames.Count; frameIndex++)
        {
            AssertFrameEqual(firstSamples.Frames[frameIndex], secondSamples.Frames[frameIndex]);
            var firstActions = firstSamples.ActionsAt(frameIndex);
            var secondActions = secondSamples.ActionsAt(frameIndex);
            Assert.True(firstActions.Length == secondActions.Length);
            for (var actionIndex = 0; actionIndex < firstActions.Length; actionIndex++)
                AssertActionEqual(firstActions[actionIndex], secondActions[actionIndex]);
        }
    }

    [Fact]
    public void KpiSamplingDoesNotChangeTheEpisode()
    {
        var off = Run(new EpisodeOptions(DurationMs: EpisodeMs));
        var on = Run(new EpisodeOptions(DurationMs: EpisodeMs, CollectKpi: true));

        Assert.Null(off.KpiSamples);
        Assert.NotNull(on.KpiSamples);
        Assert.Equal(off.ExpectedDamage, on.ExpectedDamage);
        Assert.Equal(off.TotalPotency, on.TotalPotency);
        Assert.Equal(off.GcdSubmissions, on.GcdSubmissions);
        Assert.Equal(off.OgcdSubmissions, on.OgcdSubmissions);
        Assert.Equal(off.Trace.Count, on.Trace.Count);
        for (var index = 0; index < off.Trace.Count; index++)
            Assert.Equal(off.Trace[index], on.Trace[index]);

        // 整份读数（不只上面几个字段）也必须逐位相同。
        Assert.Equal(off.Summary(), on.Summary());
    }

    [Fact]
    public void EveryGcdCycleCarriesAReadySample()
    {
        var result = Run(new EpisodeOptions(DurationMs: EpisodeMs, CollectKpi: true));
        var samples = Assert.IsType<BardKpiSamples>(result.KpiSamples);
        var frames = samples.Frames;
        Assert.True(frames.Count > 1, "the sampler recorded at most one frame");

        // 采样每个求值帧一条（同一帧的两次求值去重）。本集的停点就是 100ms 决策栅格的
        // 0, 100, …, EpisodeMs 共 EpisodeMs/100 + 1 个（含 t=0 那一拍）；事件驱动没有在本集产生
        // 额外的停点，所以这里逐点比对整份时刻表：少一个停点（丢事件）或多一个停点都会红。
        // 旧断言写成 `Count == EpisodeMs/100` 漏算了 t=0，那个 80 本来就是错的。
        var expectedTimes = new List<long>((int)(EpisodeMs / 100) + 1);
        for (var step = 0; step <= EpisodeMs / 100; step++)
            expectedTimes.Add(step * 100);
        Assert.Equal(expectedTimes, frames.Select(frame => frame.AtMs).ToList());

        // 行时刻 = 发布帧的 `SampledAtMs`，严格递增，且相邻不超过一格栅格（100ms）加一个事件偏移。
        for (var index = 1; index < frames.Count; index++)
        {
            var gap = frames[index].AtMs - frames[index - 1].AtMs;
            Assert.True(gap is > 0 and <= 250, $"frame gap {gap}ms before {frames[index].AtMs}ms");
        }

        var gcdTimes = new List<long>(8);
        foreach (var entry in result.Trace)
        {
            if (entry.IsGcd)
                gcdTimes.Add(entry.AtMs);
        }

        Assert.True(gcdTimes.Count >= 3, $"an 8s episode submitted only {gcdTimes.Count} GCDs");

        // 第一发之前那一段（开打那一刻）：若有帧落在里面，GCD 还没被消耗，必须采到 Ready。
        if (frames[0].AtMs < gcdTimes[0])
        {
            Assert.True(
                AnyReadyGcdSample(samples, long.MinValue, gcdTimes[0]),
                "the interval before the first GCD has no ready GCD sample");
        }

        // 每一发 GCD 打开的那一格（这一发到下一发）必须至少有一条 Ready 采样。动作面看的是发布帧
        //（提交之前采好），所以"这一发被提交的那一帧"本身就是 Ready 的证据——空转类指标靠它才有分母。
        for (var cycle = 0; cycle < gcdTimes.Count; cycle++)
        {
            var end = cycle + 1 < gcdTimes.Count ? gcdTimes[cycle + 1] : long.MaxValue;
            Assert.True(
                AnyReadyGcdSample(samples, gcdTimes[cycle], end),
                $"GCD cycle {cycle} at {gcdTimes[cycle]}ms has no ready GCD sample");
        }
    }

    [Fact]
    public void FramesTrackTheWorldBetweenDecisionFrames()
    {
        var result = Run(new EpisodeOptions(DurationMs: EpisodeMs, CollectKpi: true));
        var samples = Assert.IsType<BardKpiSamples>(result.KpiSamples);
        var frames = samples.Frames;

        // DoT 剩余每帧都在走：若采样层复用了策略的决策期缓存（动画锁里 lane 不跑），同一个剩余值会在
        // 连续多帧里重复。这里用"跳伤只降不升"钉住逐帧刷新——刷新造成的抬升不算重复。
        var decreases = 0;
        var repeated = 0;
        for (var index = 1; index < frames.Count; index++)
        {
            var previous = frames[index - 1].CausticRemainingMs;
            var current = frames[index].CausticRemainingMs;
            if (previous <= 0 || current <= 0)
                continue;
            if (current < previous)
                decreases++;
            else if (current == previous)
                repeated++;
        }

        Assert.True(
            decreases >= 20,
            $"the DoT countdown only moved {decreases} times — the sampler may be reusing a stale observation");
        Assert.True(repeated <= 2, $"the DoT countdown repeated on {repeated} frame pairs");
    }

    [Fact]
    public void TheSamplerRecordsFrameGaps()
    {
        var sampler = new BardKpiSampler();
        var actions = new BardKpiActionSample[BardActions.Count];
        sampler.Capture(100, default(BardKpiFrame) with { AtMs = 100 }, actions);
        sampler.Capture(400, default(BardKpiFrame) with { AtMs = 400 }, actions);

        var samples = sampler.Build();
        Assert.Equal(1, samples.GapCount);
        Assert.Equal(300, samples.MaxGapMs);
    }

    [Fact]
    public void TheSamplerDeduplicatesTheSameFrameTime()
    {
        var sampler = new BardKpiSampler();
        var actions = new BardKpiActionSample[BardActions.Count];
        var frame = default(BardKpiFrame) with { AtMs = 1_000 };
        var again = frame with { SoulVoice = 42 };

        sampler.Capture(1_000, in frame, actions);
        sampler.Capture(1_000, in again, actions);

        Assert.Equal(1, sampler.Count);
        // 先到先得：第二份内容没有覆盖第一份。
        Assert.Equal(0, sampler.Build().Frames[0].SoulVoice);
    }

    [Fact]
    public void TheSamplerStopsAtCapacityWithoutWrapping()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BardKpiSampler(0));

        var sampler = new BardKpiSampler(2);
        var actions = new BardKpiActionSample[BardActions.Count];
        var first = default(BardKpiFrame) with { AtMs = 100, SoulVoice = 1 };
        var second = default(BardKpiFrame) with { AtMs = 200, SoulVoice = 2 };
        var third = default(BardKpiFrame) with { AtMs = 300, SoulVoice = 3 };

        sampler.Capture(100, in first, actions);
        sampler.Capture(200, in second, actions);
        Assert.False(sampler.Truncated);
        sampler.Capture(300, in third, actions);

        Assert.Equal(2, sampler.Count);
        Assert.True(sampler.Truncated);

        var samples = sampler.Build();
        Assert.Equal(2, samples.Frames.Count);
        Assert.True(samples.Truncated);
        // 帧 0 必须还是第一帧：不回绕、不覆盖。
        Assert.Equal(100, samples.Frames[0].AtMs);
        Assert.Equal(1, samples.Frames[0].SoulVoice);
        Assert.Equal(200, samples.Frames[1].AtMs);
        Assert.Equal(2, samples.Frames[1].SoulVoice);
    }

    [Fact]
    public void TheSamplerRejectsATimeRegression()
    {
        var sampler = new BardKpiSampler();
        var actions = new BardKpiActionSample[BardActions.Count];
        var first = default(BardKpiFrame) with { AtMs = 100 };
        var second = default(BardKpiFrame) with { AtMs = 50 };

        sampler.Capture(100, in first, actions);

        Assert.Throws<ArgumentException>(() => sampler.Capture(50, in second, actions));
    }

    [Fact]
    public void TheDotSnapshotTrackerRecordsTheRiseFrame()
    {
        var tracker = new BardKpiDotSnapshotTracker();

        // 第一次在帧上看到一整条 DoT 时剩余已经是 44_900（DoT 提交后才落地、帧在提交前采好），
        // 必须算作"刚挂上"并记下当时的增伤倍率；`>= 45_000` 那条判据会把每次施加都漏掉。
        var applied = default(BardState) with
        {
            CausticRemainingMs = 44_900,
            StormRemainingMs = 44_900,
            RagingRemainingMs = 20_000,
            PartyBuffActive = true,
        };
        tracker.Observe(in applied);
        var firstCaustic = tracker.CausticSnapshotMultiplier;
        Assert.True(firstCaustic > 1f);
        Assert.Equal(firstCaustic, tracker.StormSnapshotMultiplier);

        // 跳伤只降不升：倍率之后变了也不重拍（快照锁在施加那一刻）。
        var ticking = applied with { CausticRemainingMs = 41_900, StormRemainingMs = 41_900, RagingRemainingMs = 0 };
        tracker.Observe(in ticking);
        Assert.Equal(firstCaustic, tracker.CausticSnapshotMultiplier);

        // 换目标时剩余跳升、但没到满档：不是施加/刷新，不重拍。
        var switched = applied with { CausticRemainingMs = 30_000, StormRemainingMs = 30_000 };
        tracker.Observe(in switched);
        Assert.Equal(firstCaustic, tracker.CausticSnapshotMultiplier);

        // 刷新刷回满档：按刷新那一帧的倍率重拍（这次身上没有猛者）。
        var refreshed = applied with { RagingRemainingMs = 0 };
        tracker.Observe(in refreshed);
        Assert.True(tracker.CausticSnapshotMultiplier < firstCaustic);
        Assert.True(tracker.CausticSnapshotMultiplier > 1f);

        // 每场开头清回"还没见过"。
        tracker.Reset();
        Assert.Equal(1f, tracker.CausticSnapshotMultiplier);
        Assert.Equal(1f, tracker.StormSnapshotMultiplier);
    }

    [Fact]
    public void TheActionSurfaceCoversTheWholeCatalog()
    {
        var result = Run(new EpisodeOptions(DurationMs: EpisodeMs, CollectKpi: true));
        var samples = Assert.IsType<BardKpiSamples>(result.KpiSamples);
        Assert.True(samples.Frames.Count > 0, "the sampler recorded no frames");
        Assert.False(samples.Truncated);
        Assert.True(samples.ActionCount == BardActions.Count);

        var empyrealArrow = (int)BardAction.EmpyrealArrow;
        var readyEmpyreal = false;
        for (var frameIndex = 0; frameIndex < samples.Frames.Count; frameIndex++)
        {
            var actions = samples.ActionsAt(frameIndex);
            Assert.True(actions.Length == BardActions.Count, $"frame {frameIndex} carried {actions.Length} action samples");
            // 两条取行通道必须是同一份数据。
            Assert.Equal(actions[empyrealArrow], samples.ActionSample(frameIndex, BardAction.EmpyrealArrow));
            if (actions[empyrealArrow].Ready && actions[empyrealArrow].RecastMs > 0f)
                readyEmpyreal = true;
        }

        Assert.True(readyEmpyreal, "no frame carried a ready Empyreal Arrow with a positive effective recast");
        Assert.Equal(
            $"frames={samples.Frames.Count} truncated=false actions={BardActions.Count}",
            samples.Describe());
    }

    private static EpisodeResult Run(EpisodeOptions options) =>
        new BardEpisodeRunner(BardPolicy.Create()).Run(options, Scenario);

    // 采样行必须逐字段相同：这里手写全部字段（不用反射），漏一个字段就等于少钉一条。
    private static void AssertFrameEqual(in BardKpiFrame expected, in BardKpiFrame actual)
    {
        Assert.Equal(expected.AtMs, actual.AtMs);
        Assert.Equal(expected.Song, actual.Song);
        Assert.Equal(expected.SongRemainingMs, actual.SongRemainingMs);
        Assert.Equal(expected.Repertoire, actual.Repertoire);
        Assert.Equal(expected.SoulVoice, actual.SoulVoice);
        Assert.Equal(expected.CodaCount, actual.CodaCount);
        Assert.Equal(expected.CausticRemainingMs, actual.CausticRemainingMs);
        Assert.Equal(expected.StormRemainingMs, actual.StormRemainingMs);
        Assert.Equal(expected.CausticSnapshotMultiplier, actual.CausticSnapshotMultiplier);
        Assert.Equal(expected.StormSnapshotMultiplier, actual.StormSnapshotMultiplier);
        Assert.Equal(expected.RagingRemainingMs, actual.RagingRemainingMs);
        Assert.Equal(expected.BattleVoiceRemainingMs, actual.BattleVoiceRemainingMs);
        Assert.Equal(expected.RadiantFinaleRemainingMs, actual.RadiantFinaleRemainingMs);
        Assert.Equal(expected.RadiantFinaleStacks, actual.RadiantFinaleStacks);
        Assert.Equal(expected.HasHawksEye, actual.HasHawksEye);
        Assert.Equal(expected.HasBarrage, actual.HasBarrage);
        Assert.Equal(expected.HasBlastReady, actual.HasBlastReady);
        Assert.Equal(expected.HasResonantReady, actual.HasResonantReady);
        Assert.Equal(expected.HasEncoreReady, actual.HasEncoreReady);
        Assert.Equal(expected.EncoreStacks, actual.EncoreStacks);
        Assert.Equal(expected.HostileCount, actual.HostileCount);
        Assert.Equal(expected.PartyBuffActive, actual.PartyBuffActive);
        Assert.Equal(expected.NextPartyBuffMs, actual.NextPartyBuffMs);
        Assert.Equal(expected.GcdRemainingMs, actual.GcdRemainingMs);
        Assert.Equal(expected.RemainingWeaveCapacity, actual.RemainingWeaveCapacity);
        Assert.Equal(expected.InCombat, actual.InCombat);
        Assert.Equal(expected.IsDead, actual.IsDead);
        Assert.Equal(expected.HasGcd, actual.HasGcd);
        Assert.Equal(expected.HasOgcd, actual.HasOgcd);
        Assert.Equal(expected.GcdCandidate, actual.GcdCandidate);
        Assert.Equal(expected.OgcdCandidate, actual.OgcdCandidate);
        Assert.Equal(expected.GcdScore, actual.GcdScore);
        Assert.Equal(expected.OgcdScore, actual.OgcdScore);
        Assert.Equal(expected.ForcedIdleMs, actual.ForcedIdleMs);
        Assert.Equal(expected.InvulnerableMs, actual.InvulnerableMs);
    }

    private static void AssertActionEqual(in BardKpiActionSample expected, in BardKpiActionSample actual)
    {
        Assert.Equal(expected.Ready, actual.Ready);
        Assert.Equal(expected.CooldownRemainingMs, actual.CooldownRemainingMs);
        Assert.Equal(expected.Charges, actual.Charges);
        Assert.Equal(expected.MaxCharges, actual.MaxCharges);
        Assert.Equal(expected.RecastMs, actual.RecastMs);
    }

    // 区间 [from, to) 里有没有一帧至少有一条 GCD 动作是 Ready 的。
    private static bool AnyReadyGcdSample(BardKpiSamples samples, long fromInclusive, long toExclusive)
    {
        for (var frameIndex = 0; frameIndex < samples.Frames.Count; frameIndex++)
        {
            var atMs = samples.Frames[frameIndex].AtMs;
            if (atMs < fromInclusive || atMs >= toExclusive)
                continue;
            var actions = samples.ActionsAt(frameIndex);
            for (var actionIndex = 0; actionIndex < actions.Length; actionIndex++)
            {
                if (actions[actionIndex].Ready && (BardActions.Defs[actionIndex].Tags & BardActionTag.Gcd) != 0)
                    return true;
            }
        }

        return false;
    }
}

