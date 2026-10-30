using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.BardAI.Fidelity;

/// <summary>
/// B6 对齐器与门的单元测试：窗口 ±1 跳容差、buff 刷新不切段、identity / shift300 两条控制组、
/// 阈值文件校验、以及两次测量产出的报告逐字节相同。
///
/// 不读仓库里的真实缓存：合成数据集写在临时目录，日课（机制 profile / 时间轴）仍走仓库源码路径——
/// 那是数据文件，不是 artifacts。
/// </summary>
public sealed class FidelityGateTests
{
    private const uint BattleVoice = 141;
    /// <summary>鹰眼：由武器技能给的自身 proc，认证侧必须能读到它的 apply/remove 区间。</summary>
    private const uint HawksEye = 3_861;
    /// <summary>纷乱箭：与鹰眼互斥来源的另一条 proc，10 s。</summary>
    private const uint StraightShotReady = 128;
    private const uint CausticBite = 1_200;
    private const uint Stormbite = 1_201;
    private const long BossActor = 46;

    static FidelityGateTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void DotWindowAcceptsOneTickDifferenceButRejectsTwo()
    {
        var window = new FidelityDotWindow(CausticBite, BossActor, 0, 30_000);
        var logTicks = Ticks(CausticBite, BossActor, 3_000, 6_000, 9_000, 12_000, 15_000, 18_000, 21_000, 24_000, 27_000);

        var nineWorldTicks = Ticks(CausticBite, BossActor, 3_000, 6_000, 9_000, 12_000, 15_000, 18_000, 21_000, 24_000, 27_000 + 280);
        var passed = FidelityMeasurement.MeasureDotWindows([window], logTicks, nineWorldTicks, BossActor);
        Assert.Equal(1, passed.Windows);
        Assert.Equal(1, passed.Passed);
        Assert.Equal(0, passed.CoverageDeficit);

        // 少两跳：|world - log| = 2，超出 ±1 的跳数容差 -> coverage-shortfall。
        var sevenWorldTicks = Ticks(CausticBite, BossActor, 3_000, 6_000, 9_000, 12_000, 15_000, 18_000, 21_000);
        var failed = FidelityMeasurement.MeasureDotWindows([window], logTicks, sevenWorldTicks, BossActor);
        Assert.Equal(1, failed.Windows);
        Assert.Equal(0, failed.Passed);
        Assert.Equal(1, failed.CoverageDeficit);
        Assert.Equal(-2, Assert.Single(failed.TickCountDelta).Delta);
    }

    [Fact]
    public void DotWindowWithTheRightTickCountButWrongTimesIsAttributedToTiming()
    {
        var window = new FidelityDotWindow(Stormbite, BossActor, 0, 30_000);
        var logTicks = Ticks(Stormbite, BossActor, 3_000, 6_000, 9_000, 12_000);
        // 跳数相同，但每一跳都晚 400 ms（超出 ±100 ms），且只有 0 跳能配上。
        var worldTicks = Ticks(Stormbite, BossActor, 3_400, 6_400, 9_400, 12_400);
        var match = FidelityMeasurement.MeasureDotWindows([window], logTicks, worldTicks, BossActor);
        Assert.Equal(0, match.Passed);
        Assert.Equal(1, match.Timing);
        Assert.Equal(0, match.CoverageDeficit);
        Assert.Equal(0, match.CoverageExcess);
    }

    [Fact]
    public void DotWindowsOnAddsAreReportedSeparatelyAndExcludedFromTheGate()
    {
        var bossWindow = new FidelityDotWindow(Stormbite, BossActor, 0, 30_000);
        var addWindow = new FidelityDotWindow(Stormbite, 99, 0, 30_000);
        var logTicks = Ticks(Stormbite, BossActor, 3_000, 6_000).Concat(Ticks(Stormbite, 99, 3_000, 6_000)).ToArray();
        var worldTicks = Ticks(Stormbite, BossActor, 3_000, 6_000);
        var match = FidelityMeasurement.MeasureDotWindows([bossWindow, addWindow], logTicks, worldTicks, BossActor);
        Assert.Equal(1, match.Windows);
        Assert.Equal(1, match.Passed);
        Assert.Equal(1, match.OffTargetWindows);
        Assert.Equal(2, match.OffTargetLogTicks);
    }

    [Fact]
    public void BuffRefreshDoesNotSplitTheInterval()
    {
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH1", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(3_000, "refreshbuff", BattleVoice, target: 1),
                BuffEvent(9_000, "removebuff", BattleVoice, target: 1));
            var parse = SyntheticSequence("SYNTH1");
            var log = FidelityLogEvents.Load(root, parse);

            var interval = Assert.Single(log.BuffIntervals);
            Assert.Equal((BattleVoice, 1_000L, 9_000L, true),
                (interval.StatusId, interval.StartMs, interval.EndMs, interval.StartObserved));

            var match = FidelityMeasurement.MatchBuffIntervals(
                log.BuffIntervals, [new FidelityBuffInterval(BattleVoice, 1_050, 9_050)]);
            Assert.Equal(1, match.LogIntervals);
            Assert.Equal(1, match.Matched);
            Assert.Equal(0, match.StartUnobserved);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void BuffStartIsAnchoredToTheApplyingCastAndEndComparesDurations()
    {
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH5", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var parse = SyntheticSequence("SYNTH5");
            var log = FidelityLogEvents.Load(root, parse);

            var interval = Assert.Single(log.BuffIntervals);
            // SyntheticSequence 的 118 在 2000 ms；applybuff 在 1000 ms，向前 1000 ms 内没有 cast，
            // 所以这条是 unanchored 的。把 cast 铺到 400 ms 再测锚点。
            Assert.Null(interval.AnchoredStartMs);

            var anchoredParse = SyntheticSequence("SYNTH5");
            anchoredParse.Actions[1] = Action(400, 118, "ogcd");
            var anchored = FidelityLogEvents.Load(root, anchoredParse);
            var anchoredInterval = Assert.Single(anchored.BuffIntervals);
            Assert.Equal(400L, anchoredInterval.AnchoredStartMs);

            // 世界区间 [400, 18400)：起点对锚点 0 ms，时长与日志（18000 ms）一致 -> matched。
            var match = FidelityMeasurement.MatchAnchoredBuffIntervals(
                anchored.BuffIntervals, [new FidelityBuffInterval(BattleVoice, 400, 18_400)]);
            Assert.Equal(1, match.Anchored);
            Assert.Equal(1, match.Matched);
            Assert.Equal(0, match.DurationMismatch);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void BuffIntervalOpenedByARefreshOnlyIsNotCountedAsAMatch()
    {
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH2", 1, bard: 1,
                BuffEvent(2_000, "refreshbuff", BattleVoice, target: 1),
                BuffEvent(9_000, "removebuff", BattleVoice, target: 1));
            var parse = SyntheticSequence("SYNTH2");
            var log = FidelityLogEvents.Load(root, parse);

            var interval = Assert.Single(log.BuffIntervals);
            Assert.False(interval.StartObserved);

            var match = FidelityMeasurement.MatchBuffIntervals(
                log.BuffIntervals, [new FidelityBuffInterval(BattleVoice, 2_000, 9_000)]);
            Assert.Equal(0, match.LogIntervals);
            Assert.Equal(1, match.StartUnobserved);
            Assert.Equal(0, match.Matched);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void TheReaderCollectsEverySelfAppliedStatusTheWorldModelsNotJustBattleVoice()
    {
        // §4.4 ④：buff 不能只测 141。日志侧的区间读取器原先只认 141 与三首歌，其余状态
        // 在 `IsModelledBuff` 那一支被判成 unmodelled（只计数、不进区间），于是"认证量不到它们"
        // 看起来像"日志里没有事件"。这条测试钉的正是那一步：技能表建模的每个自身状态，
        // 读取器都要真的产出区间。
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH10", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1),
                // 鹰眼 3861：由武器技能给、被辉煌箭吃掉。它持续时间短、频率高，是最容易被漏掉的那个。
                BuffEvent(2_000, "applybuff", HawksEye, target: 1),
                BuffEvent(4_000, "removebuff", HawksEye, target: 1),
                // 纷乱箭 128：只持续 10 s，与鹰眼并存——两者必须各自成段，不能互相吞并。
                BuffEvent(2_500, "applybuff", StraightShotReady, target: 1),
                BuffEvent(4_500, "removebuff", StraightShotReady, target: 1));
            var parse = SyntheticSequence("SYNTH10");
            var log = FidelityLogEvents.Load(root, parse);

            var statuses = log.BuffIntervals.Select(interval => interval.StatusId).Distinct().Order().ToArray();
            Assert.Equal([StraightShotReady, BattleVoice, HawksEye], statuses);
            Assert.Empty(log.UnmodelledBuffs);

            // 药不在 `BardDefaults` 里，读取器也不该收它——它由 `ExcludedBuffStatuses` 显式列出。
            Assert.DoesNotContain(
                AEAssist4.Simulation.SimulatedActionSpecs.BardPotionStatusId,
                FidelityLogData.CertifiedBuffStatuses);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void TheHawksEyeSeamCountsEachActionOnItsOwnAndHonoursTheAcceptedSubset()
    {
        // §19 家族七次尝试都死在同一个键上：全局武器技能序号。世界只给**成功提交**推进它，
        // 记录侧只能数"记录下来的第几发"，漏掉一发之后每个序号整体前移一位。
        //
        // 这条钉的是换过之后那个键的三条性质，任意一条错了都会让 3861 掉十几个点：
        //   ① 序号按**动作各自**数（不是全局第几发）；
        //   ② 锚点归因到"时刻 ≤ 锚点"的最近前一发；
        //   ③ 给了 `acceptedGcdIndices` 时只数被接受的那些（世界 `useOrdinal` 的口径）。
        var burstShot = 16_495u; // 声明 Proc: HawksEye 的主力源
        var heavyShot = 97u;     // 同一声明的另一个源
        var refulgent = 7_409u;  // 吃鹰眼的那一发，本身不是 proc 源
        var rows = new List<FflogsReferenceSequence.ActionRow>
        {
            GcdRow(1_000, burstShot, "burst-shot"),
            GcdRow(2_500, refulgent, "refulgent-arrow"),
            GcdRow(3_000, burstShot, "burst-shot"),
            GcdRow(4_500, heavyShot, "heavy-shot"),
            GcdRow(6_000, burstShot, "burst-shot"),
        };

        // 锚点落在三发 burst-shot 与那一发 heavy-shot 上（`Repertoire` 不参与）。
        var anchors = new List<FidelityProcAnchor>
        {
            new(HawksEye, 1_000),
            new(HawksEye, 3_000),
            new(HawksEye, 4_500),
            new(HawksEye, 6_000),
        };

        var all = ProcScriptDeriver.DeriveHawksEyePerAction(rows, anchors);
        // burst-shot 的第 1/2/3 次 + heavy-shot 的第 1 次。若退回"全局第几发 GCD"，
        // 这里会变成 {1,2,5} 与 {4} —— 那正是修掉的那个 bug。
        Assert.Equal([1, 2, 3], all[burstShot].Order().ToArray());
        Assert.Equal([1], all[heavyShot].Order().ToArray());
        // 吃鹰眼的那一发不是 proc 源，收进来世界也挂不上。
        Assert.False(all.ContainsKey(refulgent));

        // 拒绝一发**别的**动作（第 2 发是 refulgent，不是 proc 源）：逐动作计数不受影响，
        // 序号仍然是 {1,2,3}。这正是换键的理由——旧的全程序号在这里会整体前移。
        var rejectedOther = new HashSet<int> { 1, 3, 4, 5 };
        var unaffected = ProcScriptDeriver.DeriveHawksEyePerAction(rows, anchors, rejectedOther);
        Assert.Equal([1, 2, 3], unaffected[burstShot].Order().ToArray());
        Assert.Equal([1], unaffected[heavyShot].Order().ToArray());

        // 拒绝的是**同一动作**的一发（第 1 发 burst-shot）：世界只给成功提交推进 `useOrdinal`，
        // 所以记录里的第 2/3 发在世界看来是第 1/2 次。锚点必须跟着重编号，否则整段错开。
        var rejectedSame = new HashSet<int> { 2, 3, 4, 5 };
        var renumbered = ProcScriptDeriver.DeriveHawksEyePerAction(rows, anchors, rejectedSame);
        Assert.Equal([1, 2], renumbered[burstShot].Order().ToArray());
        Assert.Equal([1], renumbered[heavyShot].Order().ToArray());
    }

    [Fact]
    public void TheProcScriptPrefersThePerActionSeamAndFallsBackToTheOrdinalSeam()
    {
        // 世界侧的分流：逐发通道命中就发；声明了任一通道之后**不再回落到概率采样**
        // （否则那条随机源会在同一次提交里与脚本争谁说了算）。
        var perAction = new Dictionary<uint, IReadOnlySet<int>>
        {
            [16_495u] = new HashSet<int> { 2 }.ToFrozenSet(),
        };
        var script = new SimulatedProcScript(hawksEyeAfterActionUse: perAction);
        Assert.Equal(1, script.ScriptedGrantCount);
        Assert.Equal([2], script.HawksEyeAfterActionUse[16_495u].Order().ToArray());
        Assert.Empty(script.HawksEyeAfterWeaponUse);

        // 序号为 0 是"1-based 被用错"，必须当场抛而不是静默差一位。
        Assert.Throws<ArgumentOutOfRangeException>(() => new SimulatedProcScript(
            hawksEyeAfterActionUse: new Dictionary<uint, IReadOnlySet<int>>
            {
                [16_495u] = new HashSet<int> { 0 }.ToFrozenSet(),
            }));
    }

    [Theory]
    [InlineData("""{"fights":{"lindwurm":{"cast":0.9,"dot":0.9,"buff":0.9}}}""")]    [InlineData("""{"schema":"brd-fidelity-thresholds-v1","fights":{"unknown":{"cast":0.9,"dot":0.9,"buff":0.9}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v1","fights":{"lindwurm":{"cast":0.9,"dot":0.9,"buff":0.9,"extra":1.0}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v1","fights":{"lindwurm":{"cast":0.9,"dot":0.9,"buff":1.5}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v1","fights":{"lindwurm":{"cast":0.0,"dot":0.9,"buff":0.9}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v0","fights":{"lindwurm":{"cast":0.9,"dot":0.9,"buff":0.9}}}""")]
    public void ThresholdsFileValidationRejectsBadInput(string json)
    {
        Assert.Throws<InvalidDataException>(() => FidelityThresholds.Parse(json, "test"));
    }

    [Fact]
    public void ThresholdsFileAcceptsTheContractShape()
    {
        var thresholds = FidelityThresholds.Parse(
            """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.83,"dot":0.72,"buff":0.9}}}""",
            "test");
        var fight = thresholds.For("lindwurm");
        Assert.Equal(0.83, fight.Cast);
        Assert.Equal(0.72, fight.Dot);
        Assert.Equal(0.90, fight.Buff);
    }

    [Fact]
    public void IdentityControlPassesAndShift300ControlFails()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, SyntheticSequence("SYNTH3"));
            var request = new FidelityFightRequest(
                root, "synthetic", "lindwurm", new FidelityFightThresholds("lindwurm", 0.99, 0.95, 0.95));
            var measurement = FidelityFightRunner.Measure(request);

            Assert.True(measurement.Controls.IdentityCast.Passed,
                $"identity cast={measurement.Controls.IdentityCast.Rate}");
            Assert.True(measurement.Controls.IdentityDot.Passed,
                $"identity dot={measurement.Controls.IdentityDot.Rate}");
            Assert.True(measurement.Controls.ShiftCast.Passed,
                $"shift300 cast={measurement.Controls.ShiftCast.Rate}");
            Assert.True(measurement.Controls.ShiftCast.Rate < 0.5,
                $"shift300 cast should collapse, got {measurement.Controls.ShiftCast.Rate}");
            Assert.True(measurement.Controls.DotShift400.Passed,
                $"dotShift400 windows={measurement.Controls.DotShift400.Total}, rate={measurement.Controls.DotShift400.Rate}");
            Assert.True(measurement.Controls.DotShift50.Passed,
                $"dotShift50 windows={measurement.Controls.DotShift50.Total}, rate={measurement.Controls.DotShift50.Rate}");
            Assert.Equal(1d, measurement.Controls.DotShift50.Rate);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void TheFightSummaryKeepsTheUnmatchedEventsItCounts()
    {
        // 汇总层的 `matched` / `logTotal` / `worldTotal` 一直是真数，而 `unmatchedLog` /
        // `unmatchedWorld` / `excluded` 曾经是**写死的 0**：它们按列表长度报数，但汇总
        // 只把逐 parse 的 `.Count` 加进 `int`，构造 `StrictMatch` 时又把三个列表位置填成
        // 字面量 `[]`。于是"世界侧有几百发没配上"这件事在整场读数里看不见，precision 的
        // 分母也解释不了自己。
        //
        // **夹具必须让世界真的产生一条配不上的事件**，否则两边完全复现、`unmatchedWorld`
        // 天然为空，把列表换成 `[]` 也不会红——前两版都踩了这个坑（逐条命中 / 同刻 GCD+oGCD
        // 后者直接被拒，只留下 `unmatchedLog`）。这里用"oGCD 录在 GCD 中间、动画锁还剩
        // 400 ms"：重排队把它推到 1 600 ms 之后才提交，与日志的 1 200 ms 差 400 ms，
        // 超过 100 ms 窗口 ⇒ 两条事件各自留在未配对表里。
        var root = NewTempRepository();
        try
        {
            var sequence = SyntheticSequence("SYNTH-UNMATCHED") with
            {
                Actions =
                [
                    Action(1_000, 7_406, "gcd"),
                    Action(1_200, 118, "ogcd"),
                    Action(3_500, 7_407, "gcd"),
                ],
            };
            WriteSyntheticSequence(root, sequence);
            var request = new FidelityFightRequest(
                root, "synthetic", "lindwurm", new FidelityFightThresholds("lindwurm", 0.99, 0.95, 0.95));
            var strict = FidelityFightRunner.Measure(request).Strict;

            // 只钉加法恒等式：`matched + 未配对` 必须回到各自的**总数**。变异（把
            // `UnmatchedWorld` 换回字面量 `[]`）让右侧少一条 ⇒ 2 + 0 ≠ 3，直接红。
            // 不要另外先断言"未配对表非空"：那个断言问的也是汇总层的转发，与这条恒等式
            // 同源，失败时还会报成"夹具没造出未配对事件"——而夹具其实造出来了，是汇总丢了。
            Assert.Equal(strict.LogTotal, strict.Matched + strict.UnmatchedLog.Count);
            Assert.Equal(strict.WorldTotal, strict.Matched + strict.UnmatchedWorld.Count);
            Assert.Equal(strict.LogTotal, strict.GcdLogTotal + strict.OgcdLogTotal);
            Assert.Equal(strict.WorldTotal, strict.GcdWorldTotal + strict.OgcdWorldTotal);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void DotWindowsWithNoLogTicksAreExcludedFromTheDenominator()
    {
        // 空窗口（有施加、但窗口内一条日志跳都没有）不能算 coverage-shortfall，也不能进分母。
        var empty = new FidelityDotWindow(Stormbite, BossActor, 0, 30_000);
        var filled = new FidelityDotWindow(CausticBite, BossActor, 30_000, 60_000);
        var logTicks = Ticks(CausticBite, BossActor, 33_000, 36_000);
        var worldTicks = Ticks(Stormbite, BossActor, 3_000, 6_000)
            .Concat(Ticks(CausticBite, BossActor, 33_000, 36_000))
            .ToArray();

        var match = FidelityMeasurement.MeasureDotWindows([empty, filled], logTicks, worldTicks, BossActor);
        Assert.Equal(1, match.Windows);
        Assert.Equal(1, match.EmptyWindows);
        Assert.Equal(1, match.Passed);
        Assert.Equal(2, match.LogTicks);
    }

    [Fact]
    public void ExtraTickBucketsArePriorityOrderedAndAdditive()
    {
        var world = Ticks(CausticBite, BossActor, 5_000, 7_000);
        var extra = FidelityMeasurement.AttributeExtraTicks(
            [], world, [], BossActor, [(3_000, 6_000)], [new FidelityLogDeath(BossActor, 4_000)]);

        Assert.Equal(2, extra.Total);
        // 5 s 同时落在 untargetable 与 death 之后：按 dead > idle > afterRemoval 只记 dead。
        Assert.Equal(2, extra.TargetDead);
        Assert.Equal(0, extra.InUntargetable);
        Assert.Equal(0, extra.AfterLogRemoval);
        Assert.Equal(0, extra.Unclassified);
        Assert.Equal(
            extra.Total,
            extra.TargetDead + extra.InUntargetable + extra.AfterLogRemoval + extra.Unclassified);
    }

    [Fact]
    public void DeathEventsAreNotFilteredByTheBardSource()
    {
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH9", 1, bard: 1,
                DeathEvent(5_000, target: (int)BossActor, source: 999),
                DeathEvent(6_000, target: 99, source: 1));
            var log = FidelityLogEvents.Load(root, SyntheticSequence("SYNTH9"));

            Assert.Equal(2, log.Deaths.Count);
            Assert.Contains(log.Deaths, death => death.TargetId == BossActor && death.AtMs == 5_000);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Theory]
    [InlineData(0.60, 0.99, 0.80, "recalibrated")]
    [InlineData(0.95, 0.95, 0.99, "frozen-above-rule")]
    [InlineData(0.85, 0.99, 0.80, "invalid")]
    [InlineData(0.79, 0.99, 0.80, "invalid")]
    public void RecalibrationStatusIsDerivedFromTheMeasuredValue(
        double value, double initial, double measured, string expected) =>
        Assert.Equal(expected, FidelityCommand.RecalibrationStatus(value, initial, measured));

    [Fact]
    public void ReportOnlyTurnsTheGateOffAndEmitsNoPassedValue()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, "reference", SyntheticSequence("SYNTH6"));
            WriteCache(root, "SYNTH6", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var thresholdsPath = Path.Combine(root, "thresholds.json");
            File.WriteAllText(
                thresholdsPath,
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""");

            var exit = FidelityCommand.Run(
                ["--set=reference", "--report-only", "--generated-on=2026-10-26", "--thresholds=" + thresholdsPath],
                root);
            Assert.Equal(0, exit);

            using var document = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(root, "artifacts", "reports", "fidelity", "lindwurm.json")));
            Assert.Equal("off", document.RootElement.GetProperty("gate").GetString());
            AssertAllPassedNull(document.RootElement);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void BadThresholdsFileExitsWithTwo()
    {
        var root = NewTempRepository();
        try
        {
            var path = Path.Combine(root, "bad-thresholds.json");
            File.WriteAllText(path, """{"schema":"brd-fidelity-thresholds-v1","fights":{}}""");
            Assert.Equal(2, FidelityCommand.Run(["--generated-on=2026-10-26", "--thresholds=" + path], root));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void AllWithExplicitOutExitsWithTwo()
    {
        var root = NewTempRepository();
        try
        {
            Assert.Equal(2, FidelityCommand.Run(
                ["--all", "--out=" + Path.Combine(root, "one.json"), "--generated-on=2026-10-26"], root));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void AllPreChecksEveryFightThresholdBeforeWritingAnyReport()
    {
        var root = NewTempRepository();
        try
        {
            var path = Path.Combine(root, "partial-thresholds.json");
            File.WriteAllText(
                path,
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""");
            Assert.Equal(2, FidelityCommand.Run(
                ["--all", "--generated-on=2026-10-26", "--thresholds=" + path], root));
            Assert.False(Directory.Exists(Path.Combine(root, "artifacts", "reports", "fidelity")));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void DefaultThresholdsFileIsDiscoveredUnderConfig()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, "reference", SyntheticSequence("SYNTH7"));
            WriteCache(root, "SYNTH7", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var configDirectory = Path.Combine(root, "config");
            Directory.CreateDirectory(configDirectory);
            var thresholdsPath = Path.Combine(configDirectory, "fidelity-thresholds.json");
            File.WriteAllText(
                thresholdsPath,
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""");

            var exit = FidelityCommand.Run(
                ["--set=reference", "--report-only", "--generated-on=2026-10-26"], root);
            Assert.Equal(0, exit);

            using var document = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(root, "artifacts", "reports", "fidelity", "lindwurm.json")));
            var thresholds = document.RootElement.GetProperty("thresholds");
            var expectedHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(thresholdsPath)))
                .ToLowerInvariant();
            Assert.Equal(expectedHash, thresholds.GetProperty("hash").GetString());
            Assert.EndsWith("fidelity-thresholds.json", thresholds.GetProperty("source").GetString());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void ReportPinsTheSchemaKeySet()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, SyntheticSequence("SYNTH8"));
            WriteCache(root, "SYNTH8", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var thresholdsFile = FidelityThresholds.Parse(
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""",
                "test");
            var measurement = FidelityFightRunner.Measure(
                new FidelityFightRequest(root, "synthetic", "lindwurm", thresholdsFile.For("lindwurm")));
            var report = FidelityCommand.BuildReport(
                measurement, thresholdsFile, "config/fidelity-thresholds.json", "hash", "2026-10-26",
                reportOnly: false);
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(report, FidelityCommand.JsonOptions));
            var rootElement = document.RootElement;

            AssertKeys(rootElement,
            [
                "schema", "fight", "set", "generatedOn", "mode", "reportOnly", "gate", "definitions", "thresholds",
                "casts", "dot", "buff", "dotExtraTicks", "damage", "controls", "parses", "reasons",
                "blockedByHarness", "certification", "untested",
            ]);
            AssertKeys(rootElement.GetProperty("casts"), ["n", "skipped", "note", "canonical", "direct", "strict"]);
            AssertKeys(rootElement.GetProperty("dot"),
            [
                "n", "emptyWindows", "passedWindows", "passed", "rate", "scope", "coverage", "failures",
                "tickCountDelta", "logTicks", "worldTicks", "worldTickRatio", "globalRecall", "globalMatched",
                "applies", "excess", "offTarget", "perStatus",
            ]);
            AssertKeys(rootElement.GetProperty("dot").GetProperty("coverage"),
                ["onTargetWindows", "totalWindows", "offTargetWindows", "onTargetTicks", "offTargetTicks", "excludedShare"]);
            AssertKeys(rootElement.GetProperty("buff"),
            [
                "statusId", "n", "matched", "rate", "unanchored", "startDeltaP50Ms", "startDeltaP90Ms",
                "endDeltaP50Ms", "endDeltaP90Ms", "missing", "durationMismatch", "extra", "semantic", "perStatus",
                "rawDiagnostic", "diagnostics", "unmodelled",
            ]);
            AssertKeys(rootElement.GetProperty("buff").GetProperty("rawDiagnostic").GetProperty("perStatus")[0],
                ["statusId", "log", "world", "matched", "startDeltaP50Ms", "startDeltaP90Ms", "endDeltaP50Ms", "endDeltaP90Ms"]);
            AssertKeys(rootElement.GetProperty("damage"), ["threshold", "canonical", "direct", "note"]);
            AssertKeys(rootElement.GetProperty("damage").GetProperty("canonical"),
                ["arm", "available", "n", "unmeasured", "reason", "meanRatio", "spread", "passed", "gated", "note"]);
            AssertKeys(rootElement.GetProperty("controls"), ["identity", "shift300", "dotShift400", "dotShift50"]);
            AssertKeys(rootElement.GetProperty("controls").GetProperty("identity"), ["cast", "dot", "passed"]);
            AssertKeys(rootElement.GetProperty("controls").GetProperty("shift300"), ["cast", "threshold", "passed"]);
            AssertKeys(rootElement.GetProperty("controls").GetProperty("dotShift400"), ["dot", "threshold", "passed"]);
            AssertKeys(rootElement.GetProperty("controls").GetProperty("dotShift50"), ["dot", "threshold", "passed"]);
            AssertKeys(rootElement.GetProperty("thresholds"),
                ["schema", "version", "generatedOn", "source", "hash", "cast", "dot", "buff", "damageSpread"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("cast"),
                ["value", "initial", "measured", "n", "passed", "recalibration"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("dot"),
                ["value", "initial", "measured", "n", "passed", "recalibration"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("buff"),
                ["value", "initial", "measured", "n", "passed", "recalibration"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("cast").GetProperty("recalibration"),
                ["status", "compliant", "rule", "metric", "initial", "measured", "threshold", "margin"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("damageSpread"),
                ["value", "measured", "n", "gated", "passed", "note"]);
            AssertKeys(rootElement.GetProperty("parses")[0],
                ["report", "fight", "n", "cast", "direct", "strict", "dot", "buffAnchored", "buffRaw", "damage", "events"]);
            // R1.4 认证门：与上面的 gate 并列，形状固定。items 的每一项也逐字段钉住——
            // 外部读者按 key 匹配，key 顺序与字段名都是契约。
            AssertKeys(rootElement.GetProperty("certification"),
                ["verdict", "certifies", "note", "items"]);
            AssertKeys(rootElement.GetProperty("certification").GetProperty("items")[0],
                ["key", "target", "measured", "numerator", "denominator", "status", "detail"]);
            // R1.4 严格口径：分母双侧、遗漏双侧、排除单列。字段集合本身就是契约的一部分。
            AssertKeys(rootElement.GetProperty("parses")[0].GetProperty("strict"),
                ["matched", "logTotal", "worldTotal", "recall", "precision", "missRate", "unmatchedLog", "unmatchedWorld", "excluded"]);
            AssertKeys(rootElement.GetProperty("casts").GetProperty("strict"),
                ["matched", "logTotal", "worldTotal", "recall", "precision", "missRate", "unmatchedLog", "unmatchedWorld", "excluded"]);
            AssertKeys(rootElement.GetProperty("parses")[0].GetProperty("buffAnchored"),
                ["n", "matched", "rate", "missing", "durationMismatch"]);

            // buff 门只看 141：顶层分母是 141 的 anchored 区间，歌曲只出现在 diagnostics 里。
            var gateStatus = rootElement.GetProperty("buff").GetProperty("statusId").GetUInt32();
            Assert.Equal(BattleVoice, gateStatus);
            var gateRow = measurement.BuffAnchored.Statuses.First(status => status.StatusId == BattleVoice);
            Assert.Equal(gateRow.Anchored, rootElement.GetProperty("buff").GetProperty("n").GetInt32());
            Assert.Equal(gateRow.Matched, rootElement.GetProperty("buff").GetProperty("matched").GetInt32());
            Assert.Equal(3, rootElement.GetProperty("buff").GetProperty("diagnostics")
                .GetProperty("statuses").GetArrayLength());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void TheDamageReaderKeepsDirectHitsAndAutoAttacksOnSeparateTracks()
    {
        // §4.4 ⑤：直伤原先在读取器里被整段丢掉（`case "damage"` 只收 DoT）。丢掉之后
        // `critical-mapping` 的分母恒为 0，看起来像"没有可比数据"，其实是"没读"。
        //
        // 这条测试同时钉住三件事：直伤留在原始 guid 空间（**不能**减掉 1_000_000 那套 DoT 偏移）、
        // DoT 伤害仍走 DoT 那一本账、自动攻击单独一条通道（世界不建模它，必须能点名排除）。
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH11", 1, bard: 1,
                DamageEvent(1_000, 7_409),
                DamageEvent(2_000, 16_495),
                // DoT 伤害：guid 是 1_000_000 + statusId，归 DoT 覆盖率的账。
                DamageEvent(3_000, 1_000_000 + 1_200),
                // 自动攻击 guid 8：世界没有这个动作，必须进 autoAttacks 而不是 damageEvents。
                DamageEvent(4_000, 8),
                DamageEvent(5_000, 8));
            var parse = SyntheticSequence("SYNTH11");
            var log = FidelityLogEvents.Load(root, parse);

            Assert.Equal([(7_409u, 1_000L), (16_495u, 2_000L)],
                log.DamageEvents.Select(entry => (entry.ActionId, entry.AtMs)).ToArray());
            Assert.Equal([1_200u], log.DotTicks.Select(tick => tick.StatusId).Distinct().ToArray());
            Assert.Equal([4_000L, 5_000L], log.AutoAttacks.ToArray());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void ADirectHitIsMatchedOnItsCastAnchorNotOnTheDamageTimestamp()
    {
        // 日志的 `damage.timestamp` 比它那发 `cast` 晚一个服务器结算节拍（实测中位约 1000 ms、
        // 最长 1955 ms），而世界在提交那一刻结算。直接拿 damage 时刻比会把**每一发**判成没对上，
        // 读数看起来像"世界完全没打伤害"。这条测试钉住"比的是锚点"。
        var anchors = new List<FidelityMeasurement.LogCast>
        {
            new(7_409, true, 1_000),
        };
        // 日志的事件时刻是 2_400（比施法晚 1400 ms），世界的伤害落在 1_000（提交那一刻）。
        var log = new List<FidelityLogDamage> { new(7_409, 2_400) };
        var world = new List<DiagnosticDamageEvent>
        {
            new(1_000, 7_409, 1, 100f),
        };

        var match = FidelityMeasurement.MatchDamage(log, world, new HashSet<uint> { 7_409 }, anchors);

        Assert.Equal(1, match.LogTotal);
        Assert.Equal(1, match.Matched);
        Assert.Equal(0, match.Missing);

        // 没有锚点时退回事件时刻——那一发会判成没对上。"判没对上"是安全方向，
        // 静默放过才是把缺口藏起来，所以这里明确钉住它会红。
        var unanchored = FidelityMeasurement.MatchDamage(log, world, new HashSet<uint> { 7_409 }, []);
        Assert.Equal(1, unanchored.LogTotal);
        Assert.Equal(0, unanchored.Matched);
        Assert.Equal(1, unanchored.Missing);
    }

    [Fact]
    public void AnActionTheWorldDoesNotModelIsNamedInsteadOfCountedAgainstIt()
    {
        // §4.4 ⑤ "非关键未知必须列明确排除名单，不能未知即排除"。药与自动攻击世界根本没有，
        // 计进分母等于用世界不具备的能力扣分——但它们也不能静默消失，要逐条点名。
        var log = new List<FidelityLogDamage>
        {
            new(8, 1_000),                       // 自动攻击
            new(999_001, 2_000),                 // 表外的 id
            new(7_409, 3_000),                   // 正常直伤
            new(1_000_000 + 1_200, 4_000),       // DoT 伤害，不归这一项
        };
        var world = new List<DiagnosticDamageEvent>
        {
            new(3_000, 7_409, 1, 100f),
            // DoT 跳也进同一本诊断账，靠 `IsDot` 分开；世界的 `SourceId` 同样是 `1_000_000 + statusId`。
            new(4_000, 1_000_000 + 1_200, 1, 60f, null, IsDot: true),
        };

        var match = FidelityMeasurement.MatchDamage(log, world, new HashSet<uint> { 7_409 }, []);

        Assert.Equal(1, match.LogTotal);
        Assert.Equal(1, match.Matched);
        Assert.Equal(1, match.DotLog);
        Assert.Equal(1, match.DotMatched);
        Assert.Equal(1, match.AutoAttacks);
        // `Unmapped` 是**逐事件**的（逐 parse 这一层要能点到具体哪一发），按动作汇总的那份
        // 是 `UnmappedByAction`，只在整场聚合时填。
        Assert.Equal([(8u, 1_000L), (999_001u, 2_000L)],
            match.Unmapped.Select(entry => (entry.ActionId, entry.AtMs)).ToArray());
    }

    [Fact]
    public void OneWorldHitCannotBeReusedToMatchSeveralLogHits()
    {
        // 贪心配对必须一条世界事件只配一次（与 `MatchCasts` 同一个做法）。否则世界打 1 发
        // 可以"配"上日志的 5 发，映射率凭空 100 %。
        var anchors = new List<FidelityMeasurement.LogCast>();
        var log = new List<FidelityLogDamage>();
        for (var index = 0; index < 3; index++)
        {
            anchors.Add(new FidelityMeasurement.LogCast(7_409, true, 1_000));
            log.Add(new FidelityLogDamage(7_409, 1_050));
        }

        var world = new List<DiagnosticDamageEvent> { new(1_000, 7_409, 1, 100f) };
        var match = FidelityMeasurement.MatchDamage(log, world, new HashSet<uint> { 7_409 }, anchors);

        Assert.Equal(3, match.LogTotal);
        Assert.Equal(1, match.Matched);
        Assert.Equal(2, match.Missing);
    }

    private static void AssertKeys(JsonElement element, string[] expected)
    {
        var actual = element.EnumerateObject().Select(property => property.Name).ToArray();
        Assert.Equal(expected, actual);
    }

    private static void AssertAllPassedNull(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.NameEquals("passed"))
                {
                    Assert.Equal(JsonValueKind.Null, property.Value.ValueKind);
                    continue;
                }

                AssertAllPassedNull(property.Value);
            }

            return;
        }

        if (element.ValueKind != JsonValueKind.Array)
            return;
        foreach (var item in element.EnumerateArray())
            AssertAllPassedNull(item);
    }

    [Fact]
    public void TwoRunsProduceByteIdenticalReports()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, SyntheticSequence("SYNTH4"));
            var thresholdsFile = FidelityThresholds.Parse(
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""",
                "test");
            var request = new FidelityFightRequest(root, "synthetic", "lindwurm", thresholdsFile.For("lindwurm"));

            var first = FidelityCommand.BuildReport(
                FidelityFightRunner.Measure(request), thresholdsFile, "config/fidelity-thresholds.json", "hash",
                "2026-10-26", reportOnly: false);
            var second = FidelityCommand.BuildReport(
                FidelityFightRunner.Measure(request), thresholdsFile, "config/fidelity-thresholds.json", "hash",
                "2026-10-26", reportOnly: false);

            var firstBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(first, FidelityCommand.JsonOptions));
            var secondBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(second, FidelityCommand.JsonOptions));
            Assert.Equal(firstBytes, secondBytes);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    private static FidelityLogTick[] Ticks(uint status, long target, params long[] times)
    {
        var ticks = new FidelityLogTick[times.Length];
        for (var index = 0; index < times.Length; index++)
            ticks[index] = new FidelityLogTick(status, target, times[index]);
        return ticks;
    }

    private static string BuffEvent(long timestamp, string type, uint status, int target) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type,
            sourceID = 1,
            targetID = target,
            ability = new { guid = 1_000_000 + status },
        });

    private static string DamageEvent(long timestamp, uint actionId) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type = "damage",
            sourceID = 1,
            targetID = 9,
            ability = new { guid = actionId },
        });

    // death 事件不带 ability、也不该由诗人的 sourceID 过滤；这里故意用别人的 source。
    private static string DeathEvent(long timestamp, int target, int source) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type = "death",
            sourceID = source,
            targetID = target,
        });

    // 合成参考序列：5 发动作，覆盖两条 DoT、战斗之声与一首歌。duration 20 s 让窗口/控制组都非空。
    private static FflogsReferenceSequence SyntheticSequence(string report) => new()
    {
        Rank = 1,
        Player = "Synthetic",
        Server = "Test",
        ReportId = report,
        FightId = 1,
        BardActorId = 1,
        BossActorId = (int)BossActor,
        ADps = 0,
        RDps = 0,
        DurationMs = 20_000,
        Actions =
        [
            Action(1_000, 7_406, "gcd"),
            Action(2_000, 118, "ogcd"),
            Action(3_500, 7_407, "gcd"),
            Action(6_000, 3_559, "ogcd"),
            Action(8_500, 7_406, "gcd"),
        ],
    };

    private static FflogsReferenceSequence.ActionRow Action(long t, long id, string kind) => new()
    {
        T = t,
        Id = id,
        Name = string.Empty,
        Kind = kind,
        Mapped = true,
        Target = "boss",
    };

    private static void WriteSyntheticSequence(string root, FflogsReferenceSequence sequence) =>
        WriteSyntheticSequence(root, "synthetic", sequence);

    private static void WriteSyntheticSequence(string root, string set, FflogsReferenceSequence sequence)
    {
        var directory = Path.Combine(root, "artifacts", "fflogs", set);
        Directory.CreateDirectory(directory);
        FflogsSequenceImporter.WriteJsonl(
            Path.Combine(directory, FflogsSequenceImporter.SequencesFileName), [sequence]);
    }

    private static void WriteCache(string root, string report, int fight, int bard, params string[] lines)
    {
        var directory = Path.Combine(root, "artifacts", "fflogs", "v2", report, "f" + fight);
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "meta.json"),
            JsonSerializer.Serialize(new
            {
                reportCode = report,
                fightId = fight,
                startTime = 0L,
                endTime = 100_000L,
                durationMs = 100_000L,
                bardActorId = bard,
            }));
        File.WriteAllText(
            Path.Combine(directory, "actors.json"),
            """[{"id":46,"name":"Boss","subType":"Boss"},{"id":99,"name":"Add","subType":"NPC"}]""");
        File.WriteAllLines(Path.Combine(directory, "events.jsonl"), lines);
    }

    private static FflogsReferenceSequence.ActionRow GcdRow(long atMs, uint actionId, string name) =>
        new() { T = atMs, Id = actionId, Name = name, Kind = "gcd", Mapped = true, Target = "boss" };

    private static string NewTempRepository()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "AEAssist4.BardAI.Fidelity", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
