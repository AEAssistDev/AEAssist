using System.Text.Json;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// A3：五原则 KPI 计算器（`eval kpi` 的纯算术面）。合成采样直接铺在测试里：
// 帧行 100ms 一格、动作行按 `BardActions` 下标铺满，输入用 `BardKpiInput` 的对象初始化器。
// 每个数字都必须能追到「哪一场 + 哪个动作 + 哪个公式」；未测项写 null 而不是 0。
public class BardKpiCalculatorTests
{
    // 机制 profile 仍是研究口径：与命令行 `--allow-research` 同一个开关。
    // `CliOptions.Parse` 顺带注册 boss 轴（与 `BardKpiSamplerTests` 同一条注册链）。
    static BardKpiCalculatorTests()
    {
        TrainingWorld.Configure(allowResearch: true);
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    [Fact]
    public void BurstOverlapNeedsAllThreeBuffs()
    {
        // 只有猛者 + 战斗之声：没有交叠窗，指标是 notApplicable，不是 0。
        var frames = FrameRun(150);
        for (var index = 0; index < frames.Length; index++)
        {
            frames[index] = frames[index] with
            {
                RagingRemainingMs = 20_000,
                BattleVoiceRemainingMs = 20_000,
            };
        }

        var withoutRadiant = Calculate(Input(Samples(frames), durationMs: 15_000));
        var missing = withoutRadiant.Metric("burst-overlap-gcds")!.Value;
        Assert.Equal(BardKpiStatus.NotApplicable, missing.Status);
        Assert.Null(missing.Value);
        Assert.Empty(withoutRadiant.Windows);

        // 三个 buff 同时有剩余：窗从第一帧开始，GCD 按 trace 的 [start, end) 计数。
        for (var index = 0; index < frames.Length; index++)
            frames[index] = frames[index] with { RadiantFinaleRemainingMs = 20_000 };
        var trace = new[]
        {
            Cast(BardAction.BurstShot, 0),
            Cast(BardAction.BurstShot, 2_500),
            Cast(BardAction.BurstShot, 5_000),
            Cast(BardAction.BurstShot, 7_500),
            Cast(BardAction.BurstShot, 10_000),
            Cast(BardAction.BurstShot, 12_500),
        };

        var withRadiant = Calculate(Input(Samples(frames), durationMs: 15_000, trace: trace));
        Assert.Single(withRadiant.Windows);
        var window = withRadiant.Windows[0];
        Assert.True(window.Opening);
        Assert.Equal(6, window.Gcds);
        Assert.Equal(7, window.ExpectedGcds);

        var metric = withRadiant.Metric("burst-overlap-gcds")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(6d, metric.Value);
    }

    [Fact]
    public void TheOpeningWindowDropsApexAndBlastExpectations()
    {
        // 窗在 10 秒：开场窗，初窗没有量谱，绝峰箭 / 爆破箭的期望各减 1（下限 0）。
        // 场次拉到 90 秒，是为了避开收尾豁免（否则 20 秒场次里的 10 秒窗也满足 rushed）。
        var frames = FrameRun(900);
        for (var index = 0; index < frames.Length; index++)
        {
            if (frames[index].AtMs is < 10_000 or >= 30_000)
                continue;
            frames[index] = frames[index] with
            {
                RagingRemainingMs = 20_000,
                BattleVoiceRemainingMs = 20_000,
                RadiantFinaleRemainingMs = 20_000,
            };
        }

        var report = Calculate(Input(Samples(frames), durationMs: 90_000));
        Assert.Single(report.Windows);
        var window = report.Windows[0];
        Assert.True(window.Opening);
        Assert.Equal(0, window.ExpectedActions["apex-arrow"]);
        Assert.Equal(0, window.ExpectedActions["blast-arrow"]);
        Assert.Equal(1, window.ExpectedActions["iron-jaws"]);
    }

    [Fact]
    public void ARushedWindowDropsOgcdExpectations()
    {
        // 30 秒的场次、窗开在 15 秒：距收场 ≤ 20 秒 = 收尾窗，五件 oGCD 期望各减 1。
        var frames = FrameRun(300);
        for (var index = 0; index < frames.Length; index++)
        {
            if (frames[index].AtMs < 15_000)
                continue;
            frames[index] = frames[index] with
            {
                RagingRemainingMs = 20_000,
                BattleVoiceRemainingMs = 20_000,
                RadiantFinaleRemainingMs = 20_000,
            };
        }

        var report = Calculate(Input(Samples(frames), durationMs: 30_000));
        Assert.Single(report.Windows);
        var window = report.Windows[0];
        Assert.True(window.Rushed);
        Assert.Equal(0, window.ExpectedActions["empyreal-arrow"]);
        Assert.Equal(0, window.ExpectedActions["sidewinder"]);
        Assert.Equal(0, window.ExpectedActions["resonant-arrow"]);
        Assert.Equal(0, window.ExpectedActions["radiant-encore"]);
        Assert.Equal(0, window.ExpectedActions["barrage"]);
        Assert.Equal(0, window.ExpectedActions["iron-jaws"]);

        // 30 秒场次里的 15 秒窗同时也是开场窗（Start ≤ 60s），所以爆破箭的 1 被开场豁免拿掉；
        // 收尾豁免本身不碰爆破箭——用 90 秒场次的 80 秒窗单独钉住这一点（opening=false）。
        var lateFrames = FrameRun(900);
        for (var index = 0; index < lateFrames.Length; index++)
        {
            if (lateFrames[index].AtMs < 80_000)
                continue;
            lateFrames[index] = lateFrames[index] with
            {
                RagingRemainingMs = 20_000,
                BattleVoiceRemainingMs = 20_000,
                RadiantFinaleRemainingMs = 20_000,
            };
        }

        var lateReport = Calculate(Input(Samples(lateFrames), durationMs: 90_000));
        Assert.Single(lateReport.Windows);
        var lateWindow = lateReport.Windows[0];
        Assert.False(lateWindow.Opening);
        Assert.True(lateWindow.Rushed);
        Assert.Equal(1, lateWindow.ExpectedActions["blast-arrow"]);
        Assert.Equal(0, lateWindow.ExpectedActions["iron-jaws"]);
    }

    [Fact]
    public void IdleUsesActiveTimeAndWorldCharges()
    {
        // 两帧相隔 1000ms、被迫空转增量 400ms → 有效时长 600ms；
        // 九天满层 + 世界复唱 15000ms → 600 / 15000 = 0.04 个空转；
        // `brd-kpi-v2` 按有效分钟归一（600ms = 0.01 分钟）→ 0.04 / 0.01 = 4.0。
        var frames = new[]
        {
            default(BardKpiFrame) with { AtMs = 0, HostileCount = 1 },
            default(BardKpiFrame) with { AtMs = 1_000, ForcedIdleMs = 400, HostileCount = 1 },
        };

        var atMax = EmptyActions(2);
        SetAction(atMax, 0, BardAction.EmpyrealArrow, charges: 1, maxCharges: 1, recastMs: 15_000f);
        SetAction(atMax, 1, BardAction.EmpyrealArrow, charges: 1, maxCharges: 1, recastMs: 15_000f);
        var idle = Calculate(Input(Samples(frames, atMax), durationMs: 1_000, activeMs: 600));
        var metric = idle.Metric("idle-free")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(4d, metric.Value!.Value, 6);
        var empyreal = PerActionValue(idle, "idle-free", "empyreal-arrow");
        Assert.Equal(4d, empyreal, 6);

        // 层数没满 = 这一帧不是"本来可以按"，不计空转。
        var belowMax = EmptyActions(2);
        SetAction(belowMax, 0, BardAction.EmpyrealArrow, charges: 0, maxCharges: 1, recastMs: 15_000f);
        SetAction(belowMax, 1, BardAction.EmpyrealArrow, charges: 0, maxCharges: 1, recastMs: 15_000f);
        var noIdle = Calculate(Input(Samples(frames, belowMax), durationMs: 1_000, activeMs: 600));
        Assert.Equal(0d, noIdle.Metric("idle-free")!.Value.Value!.Value, 6);
    }

    [Fact]
    public void IdleIsNotCountedWithoutATargetToHit()
    {
        // 没有可打的敌对目标时，九天连箭按不出去——那段不算"本来可以按却没按"。
        // m2s 的两个焦点目标各有自己的可选中区间，并集里有 53 秒空档未被时间轴标成 untargetable，
        // 旧口径把这 53 秒记进 `idle-free[empyreal]`（5.29 vs 参考 1.371）。
        var frames = new[]
        {
            default(BardKpiFrame) with { AtMs = 0, HostileCount = 0 },
            default(BardKpiFrame) with { AtMs = 1_000, HostileCount = 0 },
        };

        var atMax = EmptyActions(2);
        SetAction(atMax, 0, BardAction.EmpyrealArrow, charges: 1, maxCharges: 1, recastMs: 15_000f);
        SetAction(atMax, 1, BardAction.EmpyrealArrow, charges: 1, maxCharges: 1, recastMs: 15_000f);
        var noTarget = Calculate(Input(Samples(frames, atMax), durationMs: 1_000));
        Assert.Equal(0d, PerActionValue(noTarget, "idle-free", "empyreal-arrow"), 6);

        // 同两帧，只要目标是可选的，空转照常记（1 秒满层 / 15 秒复唱 = 0.0667 个空转，
        // 有效时长 1 秒 = 1/60 分钟 → 归一后 4.0）。
        var withTarget = new[]
        {
            default(BardKpiFrame) with { AtMs = 0, HostileCount = 1 },
            default(BardKpiFrame) with { AtMs = 1_000, HostileCount = 1 },
        };
        var counted = Calculate(Input(Samples(withTarget, atMax), durationMs: 1_000));
        Assert.Equal(4d, PerActionValue(counted, "idle-free", "empyreal-arrow"), 6);
    }

    [Fact]
    public void AbcUptimeUsesTheWorldEffectiveGcdRecast()
    {
        // 5000ms 有效、每帧的有效 GCD 复唱 2500ms：预算 = 5000 / 2500 = 2，2 发 GCD → 1.0。
        // 51 帧 = 50 个 dt（最后一帧 dt = 0，与契约口径一致）。
        var frames = FrameRun(51);
        var actions = EmptyActions(51);
        for (var index = 0; index < 51; index++)
            SetAction(actions, index, BardAction.BurstShot, recastMs: 2_500f);

        var report = Calculate(Input(
            Samples(frames, actions), durationMs: 5_000, activeMs: 5_000, gcdSubmissions: 2));
        var metric = report.Metric("abc-uptime")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(1.0, metric.Value!.Value, 6);
        Assert.Contains(BardKpiCalculator.AbcUptimeApproximation, report.Approximate);

        // 同样的场次，有效复唱 2000ms：预算 2.5，2 发 → 0.8（分子分母同一口径，不夹上界）。
        var faster = EmptyActions(51);
        for (var index = 0; index < 51; index++)
            SetAction(faster, index, BardAction.BurstShot, recastMs: 2_000f);
        var fasterReport = Calculate(Input(
            Samples(frames, faster), durationMs: 5_000, activeMs: 5_000, gcdSubmissions: 2));
        Assert.Equal(0.8, fasterReport.Metric("abc-uptime")!.Value.Value!.Value, 6);
    }

    [Fact]
    public void AbcUptimeDropsFramesWithNoSelectableTarget()
    {
        // 5 秒 / 51 帧，其中第 10–19 帧（1 秒）场上没有可选中目标：分母只剩 4 秒。
        // 2 发 GCD ÷ (4000 / 2500) = 1.25；不扣无目标时间会得到 1.0，正是本测试要钉住的旧口径。
        var frames = FrameRun(51);
        for (var index = 10; index < 20; index++)
            frames[index] = frames[index] with { HostileCount = 0 };

        var actions = EmptyActions(51);
        for (var index = 0; index < 51; index++)
            SetAction(actions, index, BardAction.BurstShot, recastMs: 2_500f);

        var report = Calculate(Input(
            Samples(frames, actions), durationMs: 5_000, activeMs: 4_000, gcdSubmissions: 2));
        var metric = report.Metric("abc-uptime")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(1.25, metric.Value!.Value, 6);
        Assert.Contains("noTargetMs=1000", metric.Detail);
    }

    [Fact]
    public void DotClipUsesTheRemainingBeforeTheRefresh()
    {
        // 旧剩余 12 秒被刷回满档：裁掉 12 秒；这一场有效时长 60 秒 → 12 s/min。
        var frames = new[]
        {
            default(BardKpiFrame) with
            {
                AtMs = 0,
                CausticRemainingMs = 12_000,
                CausticSnapshotMultiplier = 1f,
            },
            default(BardKpiFrame) with
            {
                AtMs = 60_000,
                CausticRemainingMs = 44_900,
                CausticSnapshotMultiplier = 1f,
            },
        };

        var report = Calculate(Input(Samples(frames), durationMs: 60_000, activeMs: 60_000));
        var metric = report.Metric("dot-clip-per-min")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(12d, metric.Value!.Value, 6);
        Assert.Equal(12d, PerActionValue(report, "dot-clip-per-min", "caustic-bite"), 6);
        Assert.Equal(0d, PerActionValue(report, "dot-clip-per-min", "stormbite"), 6);
    }

    [Fact]
    public void SnapshotNetUsesOldTicksAndBothMultipliers()
    {
        // n = TicksLeft(12000) = 4；M_old = 1.0、M_new = 1.15：
        // 20 × (15×1.15 − 4×1 − 11) / 1.15 = 20 × 2.25 / 1.15 ≈ 39.1304。
        var frames = new[]
        {
            default(BardKpiFrame) with
            {
                AtMs = 0,
                CausticRemainingMs = 12_000,
                CausticSnapshotMultiplier = 1f,
            },
            default(BardKpiFrame) with
            {
                AtMs = 60_000,
                CausticRemainingMs = 44_900,
                CausticSnapshotMultiplier = 1.15f,
            },
        };

        var report = Calculate(Input(Samples(frames), durationMs: 60_000, activeMs: 60_000));
        // 倍率字段是 float：1.15f 存进去不是精确的 1.15，期望值必须按同一个 float 算，
        // 否则差的是浮点表示（≈5.4e-6），不是公式。
        const float newMultiplier = 1.15f;
        var expected = 20d * ((15d * newMultiplier) - 4d - 11d) / newMultiplier;
        var metric = report.Metric("dot-snapshot-net")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(expected, metric.Value!.Value, 9);
        Assert.Equal(expected, PerActionValue(report, "dot-snapshot-net", "caustic-bite"), 9);
        Assert.Equal(0d, PerActionValue(report, "dot-snapshot-net", "stormbite"), 9);
        Assert.Contains("refreshes=1", metric.Detail);
    }

    [Fact]
    public void RefulgentWasteCountsOverwriteAndDrop()
    {
        // 鹰眼序列：真 真 真 假 真 真 假。
        // - 50ms 打了爆发射击（鹰眼在身且不是辉煌箭）→ overwrote 1；
        // - 200→300ms 的过期里 250ms 打了辉煌箭 → 不算 dropped；
        // - 500→600ms 的过期里没有辉煌箭 → dropped 1。
        var frames = new[]
        {
            default(BardKpiFrame) with { AtMs = 0, HasHawksEye = true },
            default(BardKpiFrame) with { AtMs = 100, HasHawksEye = true },
            default(BardKpiFrame) with { AtMs = 200, HasHawksEye = true },
            default(BardKpiFrame) with { AtMs = 300, HasHawksEye = false },
            default(BardKpiFrame) with { AtMs = 400, HasHawksEye = true },
            default(BardKpiFrame) with { AtMs = 500, HasHawksEye = true },
            default(BardKpiFrame) with { AtMs = 600, HasHawksEye = false },
        };
        var trace = new[]
        {
            Cast(BardAction.BurstShot, 50),
            Cast(BardAction.RefulgentArrow, 250),
        };

        var report = Calculate(Input(Samples(frames), durationMs: 700, trace: trace));
        var metric = report.Metric("refulgent-proc-waste")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(2d, metric.Value!.Value);
        Assert.Contains("overwrote=1", metric.Detail);
        Assert.Contains("dropped=1", metric.Detail);
    }

    [Fact]
    public void RefulgentCastAtTheLastTrueFrameIsNotDropped()
    {
        // 消耗 proc 的那一发与"鹰眼仍为真"的最后一帧同一时刻：trace 在帧采好之前落账，
        // 状态要到下一帧才翻假。区间必须含 fromMs，否则合法的辉煌箭会被记成 dropped。
        var frames = new[]
        {
            default(BardKpiFrame) with { AtMs = 1_000, HasHawksEye = true },
            default(BardKpiFrame) with { AtMs = 1_100, HasHawksEye = false },
        };

        var used = Calculate(Input(
            Samples(frames), durationMs: 1_200, trace: [Cast(BardAction.RefulgentArrow, 1_000)]));
        var usedMetric = used.Metric("refulgent-proc-waste")!.Value;
        Assert.Equal(0d, usedMetric.Value!.Value);
        Assert.Contains("dropped=0", usedMetric.Detail);

        var unused = Calculate(Input(Samples(frames), durationMs: 1_200));
        var unusedMetric = unused.Metric("refulgent-proc-waste")!.Value;
        Assert.Equal(1d, unusedMetric.Value!.Value);
        Assert.Contains("dropped=1", unusedMetric.Detail);
    }

    [Fact]
    public void AoeChoiceFlagsSingleTargetWithReadyAoe()
    {
        // 目标数 2、百首龙牙箭就绪，却打了爆发射击 → 记一次违规。
        var frames = new[]
        {
            default(BardKpiFrame) with { AtMs = 0, HostileCount = 2 },
            default(BardKpiFrame) with { AtMs = 100, HostileCount = 2 },
            default(BardKpiFrame) with { AtMs = 200, HostileCount = 2 },
        };
        var actions = EmptyActions(3);
        for (var index = 0; index < 3; index++)
            SetAction(actions, index, BardAction.Ladonsbite, ready: true);
        var trace = new[] { Cast(BardAction.BurstShot, 100) };

        var report = Calculate(Input(Samples(frames, actions), durationMs: 300, trace: trace));
        var metric = report.Metric("aoe-choice")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(1d, metric.Value!.Value);
        Assert.Contains("eligible=1", metric.Detail);
    }

    [Fact]
    public void ASampleSetWithFewerThanTwoFramesIsAllUntested()
    {
        // 采样不足两帧：没有可用的 dt / 窗口，所有本来可测的指标都写 untested，不补 0。
        var frames = new[] { default(BardKpiFrame) with { AtMs = 0 } };
        var report = Calculate(Input(Samples(frames), durationMs: 0, activeMs: 0));
        Assert.Empty(report.Windows);
        Assert.Empty(report.PerAction);
        Assert.Contains(BardKpiCalculator.NoSamplesReason, report.UntestedReasons);
        foreach (var metric in report.Metrics)
        {
            Assert.Equal(BardKpiStatus.Untested, metric.Status);
            Assert.Null(metric.Value);
            if (metric.Id is "muse-gcds" or "control-blocked-gcds")
                continue;
            Assert.Equal(BardKpiCalculator.NoSamplesReason, metric.Detail);
        }
    }

    [Fact]
    public void UntestedMetricsCarryNoValue()
    {
        var frames = FrameRun(10);
        var report = Calculate(Input(Samples(frames), durationMs: 1_000, activeMs: 1_000));

        var muse = report.Metric("muse-gcds")!.Value;
        Assert.Equal(BardKpiStatus.Untested, muse.Status);
        Assert.Null(muse.Value);
        Assert.Contains(BardKpiCalculator.MuseGcdsReason, report.UntestedReasons);

        var blocked = report.Metric("control-blocked-gcds")!.Value;
        Assert.Equal(BardKpiStatus.Untested, blocked.Status);
        Assert.Null(blocked.Value);
        Assert.Contains(BardKpiCalculator.ControlBlockedGcdsReason, report.UntestedReasons);

        // 契约不变式：value 非 null ⇔ status == measured。
        foreach (var metric in report.Metrics)
        {
            if (metric.Status == BardKpiStatus.Measured)
                Assert.NotNull(metric.Value);
            else
                Assert.Null(metric.Value);
        }
    }

    [Fact]
    public void TheSameEpisodeProducesByteIdenticalJson()
    {
        var frames = FrameRun(20);
        for (var index = 0; index < frames.Length; index++)
        {
            frames[index] = frames[index] with
            {
                RagingRemainingMs = 20_000,
                BattleVoiceRemainingMs = 20_000,
                RadiantFinaleRemainingMs = 20_000,
            };
        }

        var trace = new[] { Cast(BardAction.BlastArrow, 1_000) };
        var first = BardKpiJson.Build(
            [Calculate(Input(Samples(frames), durationMs: 2_000, trace: trace))], "a1");
        var second = BardKpiJson.Build(
            [Calculate(Input(Samples(frames), durationMs: 2_000, trace: trace))], "a1");

        Assert.Equal(first, second);
        Assert.Contains("\"schemaVersion\": 4", first);
        Assert.Contains("\"formulaVersion\": \"brd-kpi-v2\"", first);
        Assert.Contains("\"formulaHash\": ", first);
        // 排班指纹、剖面指纹与被它覆盖的两个容差一起落盘：读数要能自证用的是哪版尺子。
        Assert.Contains($"\"scheduleHash\": \"{ScheduleFingerprint.ProductionDefault}\"", first);
        Assert.Contains($"\"profileHash\": \"{ProfileFingerprint.Default}\"", first);
        Assert.Contains($"\"songCutWeaveLeadMs\": {BardPolicyParameters.Default.SongCutWeaveLeadMs}", first);
        Assert.Contains($"\"burstStepSkipGraceMs\": {BardPolicyParameters.Default.BurstStepSkipGraceMs}", first);
    }

    [Fact]
    public void TheCommandWritesTheContractJson()
    {
        var path = RepositoryRoot.Resolve("artifacts/tmp/kpi-command-test.json");
        try
        {
            if (File.Exists(path))
                File.Delete(path);

            var options = CliOptions.Parse(
            [
                "eval", "kpi", "--schedule=free", "--episode-ms=4000", "--no-timeline", $"--json={path}",
            ]);
            Assert.Equal(0, KpiCommand.Run(options));
            Assert.True(File.Exists(path), $"expected KPI JSON at {path}");

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            Assert.Equal(4, root.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("brd-kpi-v2", root.GetProperty("formulaVersion").GetString());
            Assert.Equal(64, root.GetProperty("formulaHash").GetString()!.Length);
            Assert.Equal(
                ScheduleFingerprint.ProductionDefault,
                root.GetProperty("policy").GetProperty("scheduleHash").GetString());
            Assert.Equal(
                ProfileFingerprint.Default,
                root.GetProperty("policy").GetProperty("profileHash").GetString());

            var metrics = root.GetProperty("episodes")[0].GetProperty("metrics");
            var foundDotUptime = false;
            var foundMuse = false;
            foreach (var metric in metrics.EnumerateArray())
            {
                var id = metric.GetProperty("id").GetString();
                if (id == "dot-uptime")
                    foundDotUptime = true;
                if (id != "muse-gcds")
                    continue;
                foundMuse = true;
                Assert.Equal(JsonValueKind.Null, metric.GetProperty("value").ValueKind);
                Assert.Equal("untested", metric.GetProperty("status").GetString());
            }

            Assert.True(foundDotUptime, "episodes[0].metrics is missing dot-uptime");
            Assert.True(foundMuse, "episodes[0].metrics is missing muse-gcds");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void BurstWindowActionsReportShortfall()
    {
        // 开场窗 + 一个动作都没打：期望 11 项减掉绝峰箭 / 爆破箭各 1 = 9，shortfall 也是 9。
        // 场次拉长到 90 秒，避免窗同时被判成收尾窗（那会再减掉 6 项）。
        var frames = FrameRun(900);
        for (var index = 0; index < frames.Length; index++)
        {
            if (frames[index].AtMs >= 15_000)
                continue;
            frames[index] = frames[index] with
            {
                RagingRemainingMs = 20_000,
                BattleVoiceRemainingMs = 20_000,
                RadiantFinaleRemainingMs = 20_000,
            };
        }

        var report = Calculate(Input(Samples(frames), durationMs: 90_000));
        Assert.Single(report.Windows);
        Assert.Equal(9, report.Windows[0].Shortfall);
        Assert.Equal(9d, report.Metric("burst-window-actions")!.Value.Value!.Value);
    }

    [Fact]
    public void PartyAlignShareWeightsByPotencyAndIgnoresLowPotencyGcds()
    {
        var frames = FrameRun(10);
        for (var index = 0; index < frames.Length; index++)
        {
            var inFirstHalf = index <= 3;
            frames[index] = frames[index] with
            {
                PartyBuffActive = inFirstHalf,
                RagingRemainingMs = inFirstHalf ? 10_000 : 0,
            };
        }

        var trace = new[]
        {
            Cast(BardAction.BlastArrow, 100),      // 700 威力，在窗内
            Cast(BardAction.BurstShot, 500),       // 220 威力，即使窗内也不进高威力集合
            Cast(BardAction.RadiantEncore, 700),   // 700 威力，窗外
        };

        var report = Calculate(Input(Samples(frames), durationMs: 1_000, trace: trace));
        Assert.Equal(0.5d, report.Metric("party-align-share")!.Value.Value!.Value, 9);
        Assert.Equal(0.5d, report.Metric("own-buff-align-share")!.Value.Value!.Value, 9);
    }

    [Fact]
    public void AbcUptimeCanExceedOne()
    {
        // 1 秒有效时长、世界 GCD 复唱 2 500ms → 预算 0.4；2 发 GCD → 5.0（不夹到 1）。
        var frames = FrameRun(11);
        var actions = EmptyActions(frames.Length);
        for (var index = 0; index < frames.Length; index++)
            SetAction(actions, index, BardAction.BurstShot, recastMs: 2_500f);

        var report = Calculate(Input(Samples(frames, actions), durationMs: 1_000, activeMs: 1_000, gcdSubmissions: 2));
        Assert.Equal(5d, report.Metric("abc-uptime")!.Value.Value!.Value, 9);
    }

    [Fact]
    public void MultipleBurstWindowsAggregateMeanAndShortfall()
    {
        var frames = FrameRun(900);
        for (var index = 0; index < frames.Length; index++)
        {
            var atMs = frames[index].AtMs;
            if (atMs is < 0 or >= 5_000 and < 10_000 or >= 15_000)
                continue;
            frames[index] = frames[index] with
            {
                RagingRemainingMs = 5_000,
                BattleVoiceRemainingMs = 5_000,
                RadiantFinaleRemainingMs = 5_000,
            };
        }

        var trace = new[]
        {
            Cast(BardAction.BurstShot, 100),
            Cast(BardAction.BurstShot, 2_600),
            Cast(BardAction.BurstShot, 4_900),
            Cast(BardAction.BurstShot, 10_100),
        };

        var report = Calculate(Input(Samples(frames), durationMs: 90_000, trace: trace));
        Assert.Equal(2, report.Windows.Count);
        Assert.Equal(3, report.Windows[0].Gcds);
        Assert.Equal(1, report.Windows[1].Gcds);
        Assert.Equal(2d, report.Metric("burst-overlap-gcds")!.Value.Value!.Value, 9);
        // 两窗都是开场窗（start ≤ 60s），逐动作期望合计 9；没有交任何被跟踪动作 → shortfall 9×2。
        Assert.Equal(18d, report.Metric("burst-window-actions")!.Value.Value!.Value, 9);
    }

    [Fact]
    public void AGcdExactlyAtTheWindowEndIsExcluded()
    {
        var frames = FrameRun(60);
        for (var index = 0; index < frames.Length; index++)
        {
            if (frames[index].AtMs >= 5_000)
                continue;
            frames[index] = frames[index] with
            {
                RagingRemainingMs = 5_000,
                BattleVoiceRemainingMs = 5_000,
                RadiantFinaleRemainingMs = 5_000,
            };
        }

        var trace = new[]
        {
            Cast(BardAction.BurstShot, 4_900),
            Cast(BardAction.BurstShot, 5_000),   // 窗终点，按 [start, end) 不计
        };

        var report = Calculate(Input(Samples(frames), durationMs: 6_000, trace: trace));
        Assert.Single(report.Windows);
        Assert.Equal(1, report.Windows[0].Gcds);
    }

    [Fact]
    public void EmpyrealDriftWithFewerThanTwoCastsIsNotApplicable()
    {
        var frames = FrameRun(10);
        var trace = new[] { Cast(BardAction.EmpyrealArrow, 200, isGcd: false) };

        var report = Calculate(Input(Samples(frames), durationMs: 1_000, trace: trace));
        var metric = report.Metric("empyreal-drift")!.Value;
        Assert.Equal(BardKpiStatus.NotApplicable, metric.Status);
        Assert.Null(metric.Value);
        Assert.Contains("need at least two casts", metric.Detail);
    }

    [Fact]
    public void ResourceWasteCountsApexPitchPerfectAndBarrage()
    {
        var frames = FrameRun(200);
        frames[1] = frames[1] with { SoulVoice = 40 };
        frames[2] = frames[2] with { Repertoire = 1 };

        var trace = new[]
        {
            Cast(BardAction.ApexArrow, 100),
            Cast(BardAction.PitchPerfect, 200, isGcd: false),
            Cast(BardAction.Barrage, 300, isGcd: false),
            Cast(BardAction.BurstShot, 400),
            // 第二发纷乱箭后面接辉煌箭：合法，不计浪费。
            Cast(BardAction.Barrage, 10_000, isGcd: false),
            Cast(BardAction.RefulgentArrow, 10_100),
        };

        var report = Calculate(Input(Samples(frames), durationMs: 20_000, trace: trace));
        var metric = report.Metric("resource-waste")!.Value;
        Assert.Equal(3d, metric.Value!.Value);
        Assert.Contains("apexLowSoulVoice=1", metric.Detail);
        Assert.Contains("pitchPerfectLowRepertoire=1", metric.Detail);
        Assert.Contains("barrageBadFollowUp=1", metric.Detail);
    }

    [Fact]
    public void BlockedActionsAreNotCountedAsIdle()
    {
        var frames = FrameRun(10);
        var actions = EmptyActions(frames.Length);
        for (var index = 0; index < frames.Length; index++)
            SetAction(actions, index, BardAction.EmpyrealArrow, charges: 1, maxCharges: 1, recastMs: 15_000f);

        var blockedMask = 1UL << (int)BardAction.EmpyrealArrow;
        var free = Calculate(Input(Samples(frames, actions), durationMs: 1_000));
        var blocked = Calculate(Input(Samples(frames, actions), durationMs: 1_000, blockedActions: blockedMask));

        Assert.True(free.Metric("idle-free")!.Value.Value!.Value > 0d);
        Assert.Equal(0d, blocked.Metric("idle-free")!.Value.Value!.Value, 9);
        Assert.Equal(0d, blocked.Metric("idle-aligned")!.Value.Value!.Value, 9);
    }

    [Fact]
    public void TheJsonCarriesTagSamplingDetailsAndUntestedSubItems()
    {
        var frames = FrameRun(10);
        var report = Calculate(Input(Samples(frames), durationMs: 1_000));
        var json = BardKpiJson.Build([report], "round1");
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal("round1", root.GetProperty("tag").GetString());
        Assert.Equal(1, root.GetProperty("episodes").GetArrayLength());
        var episode = root.GetProperty("episodes")[0];
        var sampling = episode.GetProperty("sampling");
        Assert.Equal(10, sampling.GetProperty("frames").GetInt32());
        Assert.Equal(0, sampling.GetProperty("gapCount").GetInt32());
        Assert.Equal(0, sampling.GetProperty("maxGapMs").GetInt64());
        Assert.True(episode.GetProperty("metrics")[0].TryGetProperty("detail", out _));

        var statuses = new HashSet<string>();
        foreach (var row in episode.GetProperty("metrics").EnumerateArray())
            statuses.Add(row.GetProperty("status").GetString()!);
        Assert.Contains("measured", statuses);
        Assert.Contains("not-applicable", statuses);   // 这一场没有爆发交叠窗

        var untestedIds = new HashSet<string>();
        foreach (var row in episode.GetProperty("untested").EnumerateArray())
            untestedIds.Add(row.GetProperty("id").GetString()!);
        Assert.Contains("muse-gcds", untestedIds);
        Assert.Contains("control-blocked-gcds", untestedIds);
        Assert.Contains("burst-overlap-gcds.muse-adjustment", untestedIds);
        Assert.Contains("idle-aligned.threshold", untestedIds);
    }

    [Fact]
    public void TheKpiCommandRejectsHandwrittenAndFailBelow()
    {
        TrainingWorld.Configure(allowResearch: true);
        var handwritten = CliOptions.Parse(["eval", "kpi", "--rotation=handwritten", "--allow-research"]);
        Assert.Throws<ArgumentException>(() => KpiCommand.Run(handwritten));

        var failBelow = CliOptions.Parse(["eval", "kpi", "--fail-below=1", "--allow-research"]);
        Assert.Throws<ArgumentException>(() => KpiCommand.Run(failBelow));
    }

    [Fact]
    public void TheSuiteResolverMatchesTheEvalSuites()
    {
        TrainingWorld.Configure(allowResearch: true);
        var options = CliOptions.Parse(["eval", "kpi", "--schedule=lindwurm", "--allow-research"]);
        Assert.Equal(5, EvalCommand.ResolveSuite(options, "selection").Length);
        Assert.Equal(4, EvalCommand.ResolveSuite(options, "heldout").Length);
        Assert.Throws<ArgumentException>(() => EvalCommand.ResolveSuite(options, "bogus"));
    }

    [Fact]
    public void AnUnmeasuredIdThatIsNotAMetricThrows()
    {
        // 掩码表里拼错一个 id 必须当场抛：静默丢掉一条掩码 = 那条指标悄悄回到 measured。
        var frames = FrameRun(10);
        var masked = Input(
            Samples(frames),
            durationMs: 1_000,
            unmeasured: new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["party-align-shaer"] = "typo",
            });

        var exception = Assert.Throws<ArgumentException>(() => BardKpiCalculator.Calculate(masked));
        Assert.Contains("party-align-shaer", exception.Message);
    }

    [Fact]
    public void AnUnmeasuredMetricBecomesUntestedAndDropsItsPerActionRows()
    {
        // 掩码机制本身：原地换成 untested（direction / unit 位置不变）、逐动作行丢掉、
        // 原因进未测清单，报告仍能通过 Validate（value 非 null ⇔ measured）。
        var frames = FrameRun(20);
        var masked = Input(
            Samples(frames),
            durationMs: 2_000,
            unmeasured: new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["idle-free"] = "no idle surface in this source",
            },
            approximateNotes: ["input note"]);

        var report = BardKpiCalculator.Calculate(masked);
        var idle = report.Metric("idle-free")!.Value;
        Assert.Equal(BardKpiStatus.Untested, idle.Status);
        Assert.Null(idle.Value);
        Assert.Equal("no idle surface in this source", idle.Detail);
        Assert.Equal(BardKpiDirection.Lower, idle.Direction);   // 方向不变：公式面哈希才没变
        Assert.Equal("casts/min", idle.Unit);
        Assert.DoesNotContain(report.PerAction, row => row.Metric == "idle-free");
        Assert.Contains("no idle surface in this source", report.UntestedReasons);
        Assert.Contains("input note", report.Approximate);
        report.Validate();
    }

    [Fact]
    public void ActionPotencyAccumulatesBasePotencyPerSuccessfulCast()
    {
        // 执行侧审计：每个提交按动作表的基础威力累加，不归一、不含 DoT 跳伤与增伤。
        // 分档动作（绝峰箭）只按基础档记 140；映射不到动作表的提交（药水）只计 unknown。
        var frames = FrameRun(10);
        var trace = new[]
        {
            Cast(BardAction.BurstShot, 0),
            Cast(BardAction.RefulgentArrow, 2_500),
            Cast(BardAction.ApexArrow, 5_000),
            Cast(BardAction.IronJaws, 7_500, isGcd: false),
            new EpisodeTrace(9_000, 4_553u, false),
        };

        var report = Calculate(Input(Samples(frames), durationMs: 1_000, trace: trace));
        var metric = report.Metric("action-potency")!.Value;
        Assert.Equal(BardKpiStatus.Measured, metric.Status);
        Assert.Equal(BardKpiDirection.Report, metric.Direction);
        Assert.Equal("potency", metric.Unit);
        // 220 + 280 + 140 + 100；unknown 不猜威力。
        Assert.Equal(740d, metric.Value);
        Assert.Contains("unknown=1", metric.Detail);
        Assert.Contains("basis=base-potency", metric.Detail);

        Assert.Equal(220d, PerActionValue(report, "action-potency", "burst-shot"));
        Assert.Equal(280d, PerActionValue(report, "action-potency", "refulgent-arrow"));
        Assert.Equal(140d, PerActionValue(report, "action-potency", "apex-arrow"));
        Assert.Equal(100d, PerActionValue(report, "action-potency", "iron-jaws"));
        Assert.Equal(740d, report.PerAction.Where(row => row.Metric == "action-potency").Sum(row => row.Value));
    }

    // ── 合成输入 ────────────────────────────────────────────────────────────

    private static BardKpiReport Calculate(BardKpiInput input) => BardKpiCalculator.Calculate(input);

    private static BardKpiInput Input(
        BardKpiSamples samples,
        long durationMs = 60_000,
        long? activeMs = null,
        long forcedIdleMs = 0,
        int gcdSubmissions = 0,
        double dotUptime = 1d,
        long wastedBurstMs = 0,
        int controlViolations = 0,
        IReadOnlyList<EpisodeTrace>? trace = null,
        ulong blockedActions = 0,
        IReadOnlyDictionary<string, string>? unmeasured = null,
        IReadOnlyList<string>? approximateNotes = null) => new()
    {
        Scenario = "free",
        Schedule = "free (no windows)",
        DurationMs = durationMs,
        ActiveMs = activeMs ?? durationMs,
        ForcedIdleMs = forcedIdleMs,
        InvulnerableMs = 0,
        GcdSubmissions = gcdSubmissions,
        DotUptime = dotUptime,
        WastedBurstMs = wastedBurstMs,
        ControlViolations = controlViolations,
        Trace = trace ?? [],
        Samples = samples,
        BlockedActions = blockedActions,
        Unmeasured = unmeasured ?? new SortedDictionary<string, string>(StringComparer.Ordinal),
        ApproximateNotes = approximateNotes ?? [],
    };

    private static BardKpiSamples Samples(
        BardKpiFrame[] frames, BardKpiActionSample[]? actions = null, bool truncated = false) =>
        new(frames, actions ?? EmptyActions(frames.Length), truncated);

    private static BardKpiFrame[] FrameRun(int count, long stepMs = 100)
    {
        var frames = new BardKpiFrame[count];
        for (var index = 0; index < count; index++)
        {
            // 目标数默认 1：这些夹具模拟的是"手上有目标、可以正常打"的普通世界；
            // 无目标的那几帧不算空转是另一条判据，单独用 `HostileCount = 0` 的帧去测。
            frames[index] = default(BardKpiFrame) with { AtMs = index * stepMs, HostileCount = 1 };
        }

        return frames;
    }

    private static BardKpiActionSample[] EmptyActions(int frameCount) =>
        new BardKpiActionSample[frameCount * BardActions.Count];

    private static void SetAction(
        BardKpiActionSample[] actions,
        int frameIndex,
        BardAction action,
        bool ready = false,
        byte charges = 0,
        byte maxCharges = 0,
        float recastMs = 0f) =>
        actions[(frameIndex * BardActions.Count) + (int)action] =
            new BardKpiActionSample(ready, 0f, charges, maxCharges, recastMs);

    private static EpisodeTrace Cast(BardAction action, long atMs, bool isGcd = true) =>
        new(atMs, BardActions.Of(action).CanonicalId, isGcd);

    private static double PerActionValue(BardKpiReport report, string metric, string action)
    {
        foreach (var row in report.PerAction)
        {
            if (row.Metric == metric && row.Action == action)
                return row.Value;
        }

        throw new InvalidOperationException($"perAction row {metric}/{action} is missing.");
    }
}

