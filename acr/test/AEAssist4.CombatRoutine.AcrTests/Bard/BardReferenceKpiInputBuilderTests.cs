using System.Text.Json;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// A5：参考侧输入装配（`BardReferenceKpiFacts` → `BardKpiInput`）。
// 事实直接铺在测试里（不经过读取器）：这里要钉的是帧网格、累计被迫空转、充能重放、掩码与确定性。
public class BardReferenceKpiInputBuilderTests
{
    // ── 帧网格 ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheFrameGridEndsExactlyAtTheDuration()
    {
        var exact = BardReferenceKpiInputBuilder.Build(Facts(durationMs: 1_000));
        Assert.Equal(11, exact.Samples.Frames.Count);
        Assert.Equal(0L, exact.Samples.Frames[0].AtMs);
        Assert.Equal(1_000L, exact.Samples.Frames[^1].AtMs);

        // 不整除 100 的时长：末帧仍然落在 DurationMs（否则积分右端点比战斗短一格）。
        var ragged = BardReferenceKpiInputBuilder.Build(Facts(durationMs: 1_050));
        Assert.Equal(12, ragged.Samples.Frames.Count);
        Assert.Equal(1_050L, ragged.Samples.Frames[^1].AtMs);
        Assert.Equal(1_000L, ragged.Samples.Frames[^2].AtMs);
        Assert.Equal(100, ragged.Samples.MaxGapMs);
        Assert.False(ragged.Samples.Truncated);
        Assert.Equal(0, ragged.Samples.GapCount);
    }

    // ── 累计被迫空转 ───────────────────────────────────────────────────────

    [Fact]
    public void ForcedIdleIsCumulativeAndAlignedWithTheSpans()
    {
        var facts = Facts(
            durationMs: 6_000,
            forcedIdle: [new BardReferenceKpiSpan(1_000, 2_000), new BardReferenceKpiSpan(4_000, 5_000)]);
        var input = BardReferenceKpiInputBuilder.Build(facts);

        Assert.Equal(0L, Frame(input, 1_000).ForcedIdleMs);
        Assert.Equal(100L, Frame(input, 1_100).ForcedIdleMs);
        Assert.Equal(1_000L, Frame(input, 2_000).ForcedIdleMs);
        Assert.Equal(1_000L, Frame(input, 4_000).ForcedIdleMs);
        Assert.Equal(1_100L, Frame(input, 4_100).ForcedIdleMs);
        Assert.Equal(2_000L, Frame(input, 5_000).ForcedIdleMs);
        Assert.Equal(2_000L, Frame(input, 6_000).ForcedIdleMs);

        // 单调不减：计算器用相邻帧差分算 activeDt，回退会让分母出现负数。
        var previous = 0L;
        for (var index = 0; index < input.Samples.Frames.Count; index++)
        {
            var current = input.Samples.Frames[index].ForcedIdleMs;
            Assert.True(current >= previous);
            previous = current;
        }

        Assert.Equal(2_000L, input.ForcedIdleMs);
        Assert.Equal(4_000L, input.ActiveMs);
    }

    // ── buff 剩余 ──────────────────────────────────────────────────────────

    [Fact]
    public void BurstBuffRemainingCountsDownInsideTheSpanAndIsZeroOutside()
    {
        var facts = Facts(
            durationMs: 10_000,
            raging: [new BardReferenceKpiSpan(1_000, 3_000)],
            battleVoice: [new BardReferenceKpiSpan(5_000, 8_000)],
            radiantFinale: [new BardReferenceKpiSpan(0, 500)]);
        var input = BardReferenceKpiInputBuilder.Build(facts);

        Assert.Equal(2_000L, Frame(input, 1_000).RagingRemainingMs);
        Assert.Equal(1_500L, Frame(input, 1_500).RagingRemainingMs);
        Assert.Equal(100L, Frame(input, 2_900).RagingRemainingMs);
        Assert.Equal(0L, Frame(input, 3_000).RagingRemainingMs);
        Assert.Equal(0L, Frame(input, 999).RagingRemainingMs);

        Assert.Equal(3_000L, Frame(input, 5_000).BattleVoiceRemainingMs);
        Assert.Equal(0L, Frame(input, 8_000).BattleVoiceRemainingMs);
        Assert.Equal(500L, Frame(input, 0).RadiantFinaleRemainingMs);
        Assert.Equal(0L, Frame(input, 500).RadiantFinaleRemainingMs);
    }

    // ── 充能重放 ───────────────────────────────────────────────────────────

    [Fact]
    public void ChargesAreReplayedFromTheCastSequence()
    {
        // 碎心箭 3 充能 / 15 秒：连打 3 发后 0 层，第 4 发在"0 层"到达——仍然要消耗
        // （按"这一发确实打了"处理：层数保持 0、复唱从这一发起算），并计数。
        var facts = Facts(
            durationMs: 46_000,
            trace:
            [
                new EpisodeTrace(0, Canonical(BardAction.HeartbreakShot), false),
                new EpisodeTrace(100, Canonical(BardAction.HeartbreakShot), false),
                new EpisodeTrace(200, Canonical(BardAction.HeartbreakShot), false),
                new EpisodeTrace(300, Canonical(BardAction.HeartbreakShot), false),
            ]);
        var input = BardReferenceKpiInputBuilder.Build(facts, out var droppedCasts);
        Assert.Equal(1, droppedCasts);

        Assert.Equal(2, Action(input, 0, BardAction.HeartbreakShot).Charges);
        Assert.Equal(1, Action(input, 100, BardAction.HeartbreakShot).Charges);
        Assert.Equal(0, Action(input, 200, BardAction.HeartbreakShot).Charges);
        // 第 4 发：消耗掉（层数不回补到满、复唱从 300 起算），所以 15 秒内回不到层。
        Assert.Equal(0, Action(input, 300, BardAction.HeartbreakShot).Charges);
        Assert.Equal(15_000f, Action(input, 300, BardAction.HeartbreakShot).CooldownRemainingMs);
        Assert.False(Action(input, 300, BardAction.HeartbreakShot).Ready);
        Assert.Equal(0, Action(input, 15_000, BardAction.HeartbreakShot).Charges);
        Assert.Equal(1, Action(input, 15_300, BardAction.HeartbreakShot).Charges);

        // 之后一层一层回（每段 15 秒），45 秒后回满。
        Assert.Equal(2, Action(input, 30_300, BardAction.HeartbreakShot).Charges);
        Assert.Equal(3, Action(input, 45_300, BardAction.HeartbreakShot).Charges);
        Assert.True(Action(input, 45_300, BardAction.HeartbreakShot).Ready);
    }

    [Fact]
    public void NoCastIsDroppedWhenTheCadenceFitsTheRecast()
    {
        // 节奏贴着复唱（3 充能 / 15 秒，每 15 秒一发）：一发都不该丢。
        var facts = Facts(
            durationMs: 45_000,
            trace:
            [
                new EpisodeTrace(0, Canonical(BardAction.HeartbreakShot), false),
                new EpisodeTrace(15_000, Canonical(BardAction.HeartbreakShot), false),
                new EpisodeTrace(30_000, Canonical(BardAction.HeartbreakShot), false),
            ]);
        _ = BardReferenceKpiInputBuilder.Build(facts, out var droppedCasts);
        Assert.Equal(0, droppedCasts);
    }

    [Fact]
    public void ASingleChargeActionConsumesTheSecondCastWhenItArrivesEarly()
    {
        // 单充能动作在冷却中又来一发：不许丢（丢了会让这一段一直停在满层、凭空记出空转），
        // 按"确实打了"处理并把复唱从这一发起算。
        var facts = Facts(
            durationMs: 17_000,
            trace:
            [
                new EpisodeTrace(0, Canonical(BardAction.EmpyrealArrow), false),
                new EpisodeTrace(1_000, Canonical(BardAction.EmpyrealArrow), false),
            ]);
        var input = BardReferenceKpiInputBuilder.Build(facts, out var droppedCasts);
        Assert.Equal(1, droppedCasts);

        Assert.Equal(0, Action(input, 0, BardAction.EmpyrealArrow).Charges);
        Assert.Equal(0, Action(input, 1_000, BardAction.EmpyrealArrow).Charges);
        Assert.Equal(15_000f, Action(input, 1_000, BardAction.EmpyrealArrow).CooldownRemainingMs);
        Assert.Equal(0, Action(input, 15_000, BardAction.EmpyrealArrow).Charges);
        Assert.Equal(1, Action(input, 16_000, BardAction.EmpyrealArrow).Charges);
        Assert.True(Action(input, 16_000, BardAction.EmpyrealArrow).Ready);
    }

    [Fact]
    public void GcdRowsCarryTheGcdRecast()
    {
        var facts = Facts(
            durationMs: 6_000,
            gcdCastAtMs: [0, 2_500, 5_000],
            gcdCastCount: 3,
            trace:
            [
                new EpisodeTrace(0, Canonical(BardAction.BurstShot), true),
                new EpisodeTrace(2_500, Canonical(BardAction.BurstShot), true),
                new EpisodeTrace(5_000, Canonical(BardAction.BurstShot), true),
            ]);
        var input = BardReferenceKpiInputBuilder.Build(facts);

        for (var index = 0; index < input.Samples.Frames.Count; index++)
            Assert.Equal(2_500f, input.Samples.ActionSample(index, BardAction.BurstShot).RecastMs);
        // oGCD 用静态表：九天连箭 15 000。
        Assert.Equal(15_000f, input.Samples.ActionSample(0, BardAction.EmpyrealArrow).RecastMs);
    }

    // ── 逐帧局部复唱（abc-uptime 的分母）─────────────────────────────────────

    [Fact]
    public void GcdRecastFollowsTheLocalIntervalSoAbcStaysAtOne()
    {
        // 前 30 秒 2.5 秒一格（12 发），后 30 秒 2 秒一格（15 发）：27 发、预算 12 + 15 = 27 → abc = 1。
        // 用整场中位数（2 秒）会把前半段的预算算多，abc 掉到 0.9 附近——这条测试就是钉"逐帧"。
        var times = new List<long>();
        for (var index = 0; index < 12; index++)
            times.Add(index * 2_500L);
        for (var index = 0; index < 15; index++)
            times.Add(30_000L + (index * 2_000L));

        var facts = Facts(
            durationMs: 60_000,
            gcdCastAtMs: times,
            gcdCastCount: times.Count,
            gcdRecastMs: 2_500,
            trace: [.. times.Select(at => new EpisodeTrace(at, Canonical(BardAction.BurstShot), true))]);
        var input = BardReferenceKpiInputBuilder.Build(facts, maskMetrics: false, out _);
        var report = BardKpiCalculator.Calculate(input);

        Assert.Equal(2_500f, input.Samples.ActionSample(10, BardAction.BurstShot).RecastMs);
        Assert.Equal(2_000f, input.Samples.ActionSample(400, BardAction.BurstShot).RecastMs);
        var abc = report.Metric("abc-uptime")!.Value;
        Assert.Equal(BardKpiStatus.Measured, abc.Status);
        Assert.InRange(abc.Value!.Value, 0.99, 1.01);
    }

    [Fact]
    public void ALongGapFallsBackToTheMedianAndPullsAbcBelowOne()
    {
        // 27.5 秒后插入一个 8.5 秒的空档：这一段没有 GCD，逐帧复唱回落到中位数（2 000）；
        // 分母多算、分子不变 → abc < 1（空转必须能掉下来，否则分母是循环论证）。
        var times = new List<long>();
        for (var index = 0; index < 12; index++)
            times.Add(index * 2_500L);
        for (var index = 0; index < 12; index++)
            times.Add(36_000L + (index * 2_000L));

        var facts = Facts(
            durationMs: 60_000,
            gcdCastAtMs: times,
            gcdCastCount: times.Count,
            gcdRecastMs: 2_000,
            trace: [.. times.Select(at => new EpisodeTrace(at, Canonical(BardAction.BurstShot), true))]);
        var input = BardReferenceKpiInputBuilder.Build(facts, maskMetrics: false, out _);
        var report = BardKpiCalculator.Calculate(input);

        // 空档里的帧（30 000）用的是中位数，不是 8 500 那个长间隔。
        Assert.Equal(2_000f, input.Samples.ActionSample(300, BardAction.BurstShot).RecastMs);
        Assert.InRange(report.Metric("abc-uptime")!.Value.Value!.Value, 0.80, 0.95);
    }

    // ── 掩码 ───────────────────────────────────────────────────────────────

    [Fact]
    public void TheMaskedMetricsAreUntestedWithTheContractReasons()
    {
        var report = BardKpiCalculator.Calculate(BardReferenceKpiInputBuilder.Build(MeasurableFacts()));

        // 原因逐字写在这里（不跟实现里的常量比——那是同义反复）。
        var masked = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["abc-uptime"] =
                "the log does not carry the game's effective GCD recast; inferring it from the player's own GCD intervals makes abc self-referential (a steady 3.4 s cadence reads 1.0). Reconstructing it needs the skill-speed / haste model (C stage)",
            ["aoe-choice"] = "HostileCount is not in the v2 event stream; target counting is C1/C2 work",
            ["burst-overlap-gcds"] =
                "the reference buff span measures 13.5-18.6 s in these parses (not a fixed 20 s) and holds up to 8 GCDs at 2.49 s, while the contract's expected=7 (the 8-GCD variant is untested) and the world's 17.5 s effective window make a cross-side comparison a definition gap, not a reading (B-stage window faithfulness owns this)",
            ["control-violations"] = "v2 events have no external-control surface",
            ["party-align-share"] =
                "the world's party-support window is one uniform synthetic window (player damage x1.15 over [5 s, 25 s) every 120 s, SimulatedPartySpec.Default); v2 logs carry real party buffs, so the two are not the same quantity (negative-results.md section 18)",
            ["refulgent-proc-waste"] =
                "the v1 overwrote rule counts any non-consuming GCD cast while Hawk's Eye is up, which is not waste; this metric needs a definition fix before it can be thresholded",
            ["resource-waste"] =
                "the gauge fields (data1..4 of the gaugeupdate stream) are not decoded yet, so Soul Voice and Repertoire at cast time are unavailable (B2 owns the decode)",
            ["wasted-burst-ms"] =
                "the world's ledger counts the scenario's synthetic immune windows; v2 exposes targetability, not immunity",
        };
        foreach (var pair in masked)
        {
            var metric = report.Metric(pair.Key)!.Value;
            Assert.Equal(BardKpiStatus.Untested, metric.Status);
            Assert.Null(metric.Value);
            Assert.Equal(pair.Value, metric.Detail);
            Assert.DoesNotContain(report.PerAction, row => row.Metric == pair.Key);
            Assert.Contains(pair.Value, report.UntestedReasons);
        }

        // muse-gcds 不掩码（两侧都未测）；参考侧补一句"日志里其实有 Army's Muse"。
        var muse = report.Metric("muse-gcds")!.Value;
        Assert.Equal(BardKpiStatus.Untested, muse.Status);
        Assert.Equal(BardKpiCalculator.MuseGcdsReason, muse.Detail);
        Assert.Contains(BardReferenceKpiMasks.MuseNote, report.UntestedReasons);

        var measured = new List<string>();
        foreach (var row in report.Metrics)
        {
            if (row.Status == BardKpiStatus.Measured)
                measured.Add(row.Id);
        }

        Assert.Equal(14, measured.Count);
        Assert.Equal(
            new[]
            {
                "burst-window-actions", "own-buff-align-share", "buff-covered-gcds", "buff-covered-ogcds",
                "idle-free", "idle-aligned", "cd-skill-coverage",
                "empyreal-drift", "first-use-offset", "dot-uptime", "dot-clip-per-min", "dot-snapshot-net", "dot-casts",
                "action-potency",
            },
            measured);

        // 近似清单：计算器自己的一条在前，参考侧四条在后（去重、保序）。
        foreach (var note in BardReferenceKpiMasks.ApproximateNotes)
            Assert.Contains(note, report.Approximate);
        Assert.True(report.Approximate.Count >= BardReferenceKpiMasks.ApproximateNotes.Count);
    }

    [Fact]
    public void RefulgentProcWasteIsMaskedOnTheReferenceSide()
    {
        // v1 的 `overwrote` 会把"鹰眼在身时打别的 GCD"（延迟消费）算成浪费，真日志上 top parse 被记
        // 14–31 次、世界侧恒为 2，两侧不可比。参考侧掩码，原因逐字固定（修法见契约「v1 已知缺陷」）。
        var report = BardKpiCalculator.Calculate(BardReferenceKpiInputBuilder.Build(MeasurableFacts()));
        var metric = report.Metric("refulgent-proc-waste")!.Value;
        Assert.Equal(BardKpiStatus.Untested, metric.Status);
        Assert.Null(metric.Value);
        Assert.Equal(
            "the v1 overwrote rule counts any non-consuming GCD cast while Hawk's Eye is up, which is not waste; "
            + "this metric needs a definition fix before it can be thresholded",
            metric.Detail);
        Assert.DoesNotContain(report.PerAction, row => row.Metric == "refulgent-proc-waste");
    }

    // ── 确定性 ─────────────────────────────────────────────────────────────

    [Fact]
    public void TwoBuildsProduceByteIdenticalJson()
    {
        var first = BardKpiCalculator.Calculate(BardReferenceKpiInputBuilder.Build(MeasurableFacts()));
        var second = BardKpiCalculator.Calculate(BardReferenceKpiInputBuilder.Build(MeasurableFacts()));
        Assert.Equal(BardKpiJson.Build([first], "a5-test"), BardKpiJson.Build([second], "a5-test"));
    }

    [Fact]
    public void TheFormulaHashMatchesTheWorldSide()
    {
        // 世界侧合成输入（照 `BardKpiCalculatorTests` 的写法）：两帧、空动作行。
        var frames = new[]
        {
            default(BardKpiFrame) with { AtMs = 0 },
            default(BardKpiFrame) with { AtMs = 100 },
        };
        var samples = new BardKpiSamples(frames, new BardKpiActionSample[frames.Length * BardActions.Count], false);
        var world = BardKpiCalculator.Calculate(new BardKpiInput
        {
            Scenario = "free",
            Schedule = "free (no windows)",
            DurationMs = 100,
            ActiveMs = 100,
            ForcedIdleMs = 0,
            InvulnerableMs = 0,
            GcdSubmissions = 0,
            DotUptime = 0,
            WastedBurstMs = 0,
            ControlViolations = 0,
            Trace = [],
            Samples = samples,
        });

        var reference = BardKpiCalculator.Calculate(BardReferenceKpiInputBuilder.Build(MeasurableFacts()));

        // 掩码把 8 条指标变成 untested，但不改 id / direction / unit 三元组，所以哈希必须相等。
        // 钉字面量：两份报告都由同一段代码算出，"互比"证明不了任何事；字面量才是跨版本的真断言。
        Assert.Equal(
            "283c8a1d9ffb3139186c63a95543c19409d29a06839730e44d2d8858c4ae454f",
            reference.FormulaHash);
        Assert.Equal(reference.FormulaHash, world.FormulaHash);
    }

    // ── DoT 快照倍率与末段刷新 ─────────────────────────────────────────────

    [Fact]
    public void DotSnapshotMultiplierComesFromTheSpan()
    {
        // 倍率不是"1.0 占位"：每段带自己的快照倍率，帧上照抄；出段即回 1.0。
        var facts = Facts(
            durationMs: 60_000,
            caustic: [Dot(10_000, 55_000, 1.15f)],
            storm: [Dot(10_000, 55_000, 1.2f)]);
        var input = BardReferenceKpiInputBuilder.Build(facts);

        Assert.Equal(1.15f, Frame(input, 10_000).CausticSnapshotMultiplier);
        Assert.Equal(1.2f, Frame(input, 20_000).StormSnapshotMultiplier);
        Assert.Equal(1f, Frame(input, 9_900).CausticSnapshotMultiplier);
        Assert.Equal(1f, Frame(input, 55_000).CausticSnapshotMultiplier);
    }

    [Fact]
    public void TheDotRefreshInTheLastSecondsIsVisible()
    {
        // 开场 10 s 施加、30 s 再刷新：旧段到 55 s，新段到 75 s（超过战斗结束，不夹取）。
        // 30 s 那一帧的剩余是 45 000 ≥ 44 000，计算器才认得出这是一次刷新（裁剪 = 25 100 ms）。
        var facts = Facts(
            durationMs: 60_000,
            caustic: [Dot(10_000, 55_000, 1f), Dot(30_000, 75_000, 1f)],
            storm: [Dot(10_000, 55_000, 1f), Dot(30_000, 75_000, 1f)]);
        var input = BardReferenceKpiInputBuilder.Build(facts);
        var report = BardKpiCalculator.Calculate(input);

        Assert.Equal(45_000L, Frame(input, 30_000).CausticRemainingMs);
        var clip = report.Metric("dot-clip-per-min")!.Value;
        Assert.Equal(BardKpiStatus.Measured, clip.Status);
        Assert.Contains("refreshes=2", clip.Detail);
        Assert.Contains("clipMs=50200", clip.Detail);
    }

    // ── 命令面 ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheReferenceCommandRejectsHandwrittenAndFailBelow()
    {
        var handwritten = CliOptions.Parse(["eval", "kpi-reference", "--rotation=handwritten"]);
        Assert.Throws<ArgumentException>(() => ReferenceKpiCommand.Run(handwritten));
        var failBelow = CliOptions.Parse(["eval", "kpi-reference", "--fail-below=99999"]);
        Assert.Throws<ArgumentException>(() => ReferenceKpiCommand.Run(failBelow));
    }

    [Fact]
    public void RequireFullCountsTheParsesTheLimitDidNotRun()
    {
        // 两条序列、`--limit=1`：parses=2、considered=1、measured=1、missing=1（没跑的那条也算缺），
        // 所以 `--require-full` 必须判红（旧实现按 skipped.Count 算会假绿）。
        var root = RepositoryRoot.Resolve("artifacts/tmp/kpi-reference-command-test");
        try
        {
            WriteSyntheticSet(root, "refset", sequences: 2);
            var summaryPath = Path.Combine(root, "summary.json");
            var strict = CliOptions.Parse(
            [
                "eval", "kpi-reference", $"--out={root}", "--sets=refset",
                $"--json={summaryPath}", "--limit=1", "--require-full",
            ]);
            Assert.Equal(1, ReferenceKpiCommand.Run(strict));

            using var document = JsonDocument.Parse(File.ReadAllText(summaryPath));
            var set = document.RootElement.GetProperty("sets")[0];
            Assert.Equal(2, set.GetProperty("parses").GetInt32());
            Assert.Equal(1, set.GetProperty("considered").GetInt32());
            Assert.Equal(1, set.GetProperty("measured").GetInt32());
            Assert.Equal(1, set.GetProperty("missing").GetInt32());

            var lenient = CliOptions.Parse(
            [
                "eval", "kpi-reference", $"--out={root}", "--sets=refset",
                $"--json={summaryPath}", "--limit=1",
            ]);
            Assert.Equal(0, ReferenceKpiCommand.Run(lenient));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    // 造一份最小可跑的参考集：两条序列 + 一份 12 发 GCD 的 v2 缓存（身份校验 100%）。
    private static void WriteSyntheticSet(string root, string setName, int sequences)
    {
        var setRoot = Path.Combine(root, setName);
        Directory.CreateDirectory(setRoot);
        const string code = "TESTCODE000001";
        var meta = new FflogsDatasetMeta
        {
            ReportCode = code,
            FightId = 1,
            Realm = "cn",
            FightName = "synthetic",
            StartTime = 1_000,
            EndTime = 61_000,
            DurationMs = 60_000,
            BardActorId = 1,
            Kill = true,
        };
        var cache = new FflogsRawCache(setRoot);
        cache.Write(new FflogsCachedDataset(
            meta,
            [new FflogsActor { Id = 1, GameId = 1_000_001, Name = "bard", SubType = "Bard" }],
            SyntheticEvents()));

        var rows = new List<FflogsReferenceSequence>(sequences);
        for (var rank = 1; rank <= sequences; rank++)
        {
            rows.Add(new FflogsReferenceSequence
            {
                Rank = rank,
                Player = "tester",
                ReportId = code,
                FightId = 1,
                BardActorId = 1,
                DurationMs = 60_000,
                Kill = true,
                Actions = SyntheticActions(),
            });
        }

        FflogsSequenceImporter.WriteJsonl(Path.Combine(setRoot, FflogsSequenceImporter.SequencesFileName), rows);
    }

    private static List<FflogsEvent> SyntheticEvents()
    {
        var events = new List<FflogsEvent>(16);
        for (var index = 0; index < 12; index++)
        {
            events.Add(new FflogsEvent
            {
                Timestamp = 1_000 + (index * 2_500),
                Type = FflogsEventType.Cast,
                SourceId = 1,
                TargetId = 10,
                Ability = new FflogsAbility { Guid = Canonical(BardAction.BurstShot) },
            });
        }

        return events;
    }

    private static List<FflogsReferenceSequence.ActionRow> SyntheticActions()
    {
        var rows = new List<FflogsReferenceSequence.ActionRow>(12);
        for (var index = 0; index < 12; index++)
        {
            rows.Add(new FflogsReferenceSequence.ActionRow
            {
                T = index * 2_500L,
                Id = Canonical(BardAction.BurstShot),
                Kind = "gcd",
                Mapped = true,
                Target = "boss",
            });
        }

        return rows;
    }

    // ── 夹具 ───────────────────────────────────────────────────────────────

    private static BardKpiFrame Frame(BardKpiInput input, long atMs) =>
        input.Samples.Frames[(int)(atMs / BardReferenceKpiInputBuilder.FrameStepMs)];

    private static BardKpiActionSample Action(BardKpiInput input, long atMs, BardAction action) =>
        input.Samples.ActionSample((int)(atMs / BardReferenceKpiInputBuilder.FrameStepMs), action);

    private static uint Canonical(BardAction action) => BardActions.Of(action).CanonicalId;

    // 够出全部 9 条 measured 指标的事实：有 GCD（abc 的机制仍在，只是参考侧掩码）、
    // 有交叠爆发（窗 + 高威力 GCD）、有两条 DoT（带快照倍率）、有两发九天连箭（间隔与首发两条诊断）。
    private static BardReferenceKpiFacts MeasurableFacts()
    {
        var trace = new List<EpisodeTrace>();
        var gcdTimes = new List<long>();
        for (var index = 0; index < 12; index++)
        {
            var atMs = index * 2_500L;
            gcdTimes.Add(atMs);
            trace.Add(new EpisodeTrace(atMs, Canonical(BardAction.BurstShot), true));
        }

        gcdTimes.Add(29_000);
        trace.Add(new EpisodeTrace(29_000, Canonical(BardAction.BlastArrow), true));
        trace.Add(new EpisodeTrace(1_000, Canonical(BardAction.EmpyrealArrow), false));
        trace.Add(new EpisodeTrace(20_000, Canonical(BardAction.EmpyrealArrow), false));

        return Facts(
            durationMs: 60_000,
            trace: trace,
            gcdCastAtMs: gcdTimes,
            gcdCastCount: 13,
            raging: [new BardReferenceKpiSpan(0, 25_000)],
            battleVoice: [new BardReferenceKpiSpan(0, 25_000)],
            radiantFinale: [new BardReferenceKpiSpan(0, 25_000)],
            caustic: [Dot(0, 40_000, 1.1f)],
            storm: [Dot(0, 40_000, 1.1f)],
            dotUptime: 0.65);
    }

    private static BardReferenceKpiDotSpan Dot(long startMs, long endMs, float multiplier = 1f) =>
        new(new BardReferenceKpiSpan(startMs, endMs), multiplier);

    private static BardReferenceKpiFacts Facts(
        long durationMs = 60_000,
        IReadOnlyList<EpisodeTrace>? trace = null,
        IReadOnlyList<long>? gcdCastAtMs = null,
        long gcdRecastMs = 2_500,
        int gcdCastCount = 0,
        IReadOnlyList<BardReferenceKpiSpan>? raging = null,
        IReadOnlyList<BardReferenceKpiSpan>? battleVoice = null,
        IReadOnlyList<BardReferenceKpiSpan>? radiantFinale = null,
        IReadOnlyList<BardReferenceKpiSpan>? hawksEye = null,
        IReadOnlyList<BardReferenceKpiDotSpan>? caustic = null,
        IReadOnlyList<BardReferenceKpiDotSpan>? storm = null,
        IReadOnlyList<BardReferenceKpiSpan>? forcedIdle = null,
        double dotUptime = 0d) => new()
    {
        ReportCode = "abc",
        FightId = 1,
        Rank = 1,
        Player = "tester",
        DurationMs = durationMs,
        FightName = "test fight",
        BardActorId = 1,
        Trace = trace ?? [],
        GcdCastCount = gcdCastCount,
        GcdCastAtMs = gcdCastAtMs ?? [],
        GcdRecastMs = gcdRecastMs,
        Raging = raging ?? [],
        BattleVoice = battleVoice ?? [],
        RadiantFinale = radiantFinale ?? [],
        HawksEye = hawksEye ?? [],
        Caustic = caustic ?? [],
        Storm = storm ?? [],
        ForcedIdle = forcedIdle ?? [],
        Untargetable = [],
        DotUptime = dotUptime,
        Readings = [],
    };
}

