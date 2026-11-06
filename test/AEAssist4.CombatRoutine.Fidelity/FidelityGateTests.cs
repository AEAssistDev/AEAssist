using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// B6 对齐器与门的单元测试：窗口 ±1 跳容差、buff 刷新不切段、identity / shift300 两条控制组、
/// 阈值文件校验、以及两次测量产出的报告逐字节相同。
///
/// 不读仓库里的真实缓存：合成数据集写在临时目录，日课（机制 profile / 时间轴）仍走仓库源码路径——
/// 那是数据文件，不是 artifacts。
/// </summary>
public sealed class FidelityGateTests
{
    private static readonly uint BattleVoice = JobIds.Current.Statuses.BattleVoice;
    /// <summary>鹰眼：由武器技能给的自身 proc，认证侧必须能读到它的 apply/remove 区间。</summary>
    private static readonly uint HawksEye = JobIds.Current.Statuses.HawksEye;
    /// <summary>纷乱箭：与鹰眼互斥来源的另一条 proc，10 s。</summary>
    private static readonly uint StraightShotReady = JobIds.Current.Statuses.StraightShotReady;
    private static readonly uint CausticBite = JobIds.Current.Statuses.CausticBite;
    private static readonly uint Stormbite = JobIds.Current.Statuses.Stormbite;
    private static readonly long BossActor = JobIds.Current.Actor("fidelityGate", "boss");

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
    public void WorldTicksOnAnotherTargetAreNeverCountedForThisWindow()
    {
        // 双目标副本里两个 boss 各挂一套 DoT。世界侧的跳必须按目标身份归到自己的窗口，
        // 否则"另一个目标上的跳"会被算进这个窗口，读数只会显示"世界跳多了"，看不出是别人的。
        long secondBoss = JobIds.Current.Actor("fidelityGate", "secondBoss");
        var window = new FidelityDotWindow(CausticBite, BossActor, 0, 30_000);
        var logTicks = Ticks(CausticBite, BossActor, 3_000, 6_000, 9_000);

        // 主目标只有 3 跳，另一个目标在同一窗口里也有 3 跳：按状态算会得到 6 跳。
        var worldTicks = new[]
        {
            new FidelityLogTick(CausticBite, BossActor, 3_000),
            new FidelityLogTick(CausticBite, BossActor, 6_000),
            new FidelityLogTick(CausticBite, BossActor, 9_000),
            new FidelityLogTick(CausticBite, secondBoss, 4_000),
            new FidelityLogTick(CausticBite, secondBoss, 7_000),
            new FidelityLogTick(CausticBite, secondBoss, 10_000),
        };

        var match = FidelityMeasurement.MeasureDotWindows([window], logTicks, worldTicks, BossActor);
        Assert.Equal(1, match.Windows);
        Assert.Equal(1, match.Passed);
        Assert.Equal(0, match.CoverageExcess);
        Assert.Equal(3, match.WorldTicks);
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

        // 同一个 `addTargetId` 一到，同一个窗口就进分母了 —— 这正是全目标口径（§4.4 ③）要的东西。
        // 它与上面那条**不是**互斥的两套实现：同一个测量函数，只是把"这个目标算不算"由调用方决定。
        // 所以两条断言必须并排存在，否则"小怪被排除"和"小怪能进"会看起来像互相矛盾的说法。
        var withAdd = FidelityMeasurement.MeasureDotWindows(
            [bossWindow, addWindow], logTicks, worldTicks, BossActor, null, null, 0, addTargetId: 99);
        Assert.Equal(2, withAdd.Windows);
        Assert.Equal(0, withAdd.OffTargetWindows);
        // 但世界侧那条小怪的跳一条都没有（`worldTicks` 只造了主目标的），所以它**不能**算通过：
        // 把小怪计进分母跟"小怪复现了"是两件事，合起来读才对。
        Assert.Equal(1, withAdd.Passed);
        Assert.Equal(1, withAdd.CoverageDeficit);
    }

    [Fact]
    public void AnAddTargetOnlyCountsWindowsOnThatExactActor()
    {
        // 世界只有一个 add 格。若把"每个小怪 target 都算进门"，就等于把它们合并到同一个实体上——
        // 那正是 §5.2 第 6 条禁止的 "merge an add into a boss"，只是换了个方向。
        // 这条钉住：只有被点名的那个 actor 进分母，另一个小怪仍留在 off-target。
        var bossWindow = new FidelityDotWindow(Stormbite, BossActor, 0, 30_000);
        var chosen = new FidelityDotWindow(Stormbite, 99, 0, 30_000);
        var other = new FidelityDotWindow(Stormbite, 123, 0, 30_000);
        var logTicks = Ticks(Stormbite, BossActor, 3_000, 6_000)
            .Concat(Ticks(Stormbite, 99, 3_000, 6_000))
            .Concat(Ticks(Stormbite, 123, 3_000, 6_000)).ToArray();
        var worldTicks = Ticks(Stormbite, BossActor, 3_000, 6_000);

        var match = FidelityMeasurement.MeasureDotWindows(
            [bossWindow, chosen, other], logTicks, worldTicks, BossActor, null, null, 0, addTargetId: 99);
        Assert.Equal(2, match.Windows);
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
        // 锚点**只认包级证据**：`packetID` 指向的那条 `cast` 事件就是"哪个动作、什么时候发的"。
        // 没有包号时如实报 `unanchored`——不再按"向前 1000 ms 内最近一发同动作"猜一个出来，
        // 那个近似会把说不清原因的事件也凑出一个原因，`AnchoredStartMs` 就不再是观测值。
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH5", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1, packetId: 4_242),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var parse = SyntheticSequence("SYNTH5");

            // 只有 buff、没有对应的 cast：区间照常成立，但锚点为空。
            var unanchored = FidelityLogEvents.Load(root, parse);
            var unanchoredInterval = Assert.Single(unanchored.BuffIntervals);
            Assert.Null(unanchoredInterval.AnchoredStartMs);

            // 补上同一包号的 cast（400 ms 那一发）：锚点就是它的时刻。
            WriteCache(root, "SYNTH5", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1, packetId: 4_242),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1),
                CastEvent(400, 118, packetId: 4_242));
            var anchored = FidelityLogEvents.Load(root, parse);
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
    public void AWorldIntervalThatEndsWhenTheLogRemovesTheBuffAlsoMatches()
    {
        // **止边有两类同样合法的证据**，这条钉住第二类。
        //
        // 第一类（上一条测试）：世界的时长等于 `applybuff → removebuff` 的时长，差值把这个
        // "applybuff 比 cast 晚一个动画锁"的常量抵消掉。
        // 第二类（这条）：世界末端就落在日志的 `removebuff` 上——实测 m2s 有 10/98 段
        // `worldEnd − removebuff = 0`，而 `applybuff` 比 `cast` 晚 600 ms，于是"时长相等"
        // 这条会差出整整一个动画锁、被 300 ms 窗判死，可两侧说的是同一个物理时刻。
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH6", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1, packetId: 4_243),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1),
                CastEvent(400, 118, packetId: 4_243));
            var parse = SyntheticSequence("SYNTH6");
            var log = FidelityLogEvents.Load(root, parse);
            var interval = Assert.Single(log.BuffIntervals);
            Assert.Equal(400L, interval.AnchoredStartMs);

            // 世界从 cast（400）起、到日志 removebuff（19 000）止：时长 18 600 比日志的 18 000
            // 多出 600 ms（= 动画锁），但绝对止边**逐毫秒相同**。
            var match = FidelityMeasurement.MatchAnchoredBuffIntervals(
                log.BuffIntervals, [new FidelityBuffInterval(BattleVoice, 400, 19_000)]);
            Assert.Equal(1, match.Anchored);
            Assert.Equal(1, match.Matched);
            Assert.Equal(0, match.DurationMismatch);
            Assert.Equal(0, match.Missing);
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
        // 全部是 `PacketExact`：两路证据指向同一条 cast，时刻取 cast 的时刻。
        var anchors = new List<FidelityProcGrant>
        {
            Grant(HawksEye, 1_000, burstShot),
            Grant(HawksEye, 3_000, burstShot),
            Grant(HawksEye, 4_500, heavyShot),
            Grant(HawksEye, 6_000, burstShot),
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

    /// <summary>一条"包级两路一致"的 causal grant：时刻就是那条 cast 的时刻。</summary>
    private static FidelityProcGrant Grant(uint statusId, long castAtMs, uint causeActionId) =>
        new(statusId, castAtMs, causeActionId, FidelityProcAttribution.PacketExact);

    [Fact]
    public void OnlyCausalGrantsMayProduceAProcScriptEntry()
    {
        // 计划 §5.2 第 1 条：packet 缺失或原因歧义必须**显式**记 unmatched/ambiguous，
        // 而不是"找最近一发 cast"把猜出来的原因包装成精确。这里钉的是那条边界——
        // 歧义与缺失一律不产生 grant，因为世界无法区分"日志没说"和"日志说不是"。
        var burstShot = 16_495u;
        var rows = new List<FflogsReferenceSequence.ActionRow>
        {
            GcdRow(1_000, burstShot, "burst-shot"),
            GcdRow(3_000, burstShot, "burst-shot"),
        };

        var causal = ProcScriptDeriver.DeriveHawksEyePerAction(rows,
        [
            new(HawksEye, 1_000, burstShot, FidelityProcAttribution.PacketExact),
            // `SingleEvidence` 也算 causal：一路证据也指向这一发，只是没法交叉验证。
            new(HawksEye, 3_000, burstShot, FidelityProcAttribution.SingleEvidence),
        ]);
        Assert.Equal([1, 2], causal[burstShot].Order().ToArray());

        var withNoise = ProcScriptDeriver.DeriveHawksEyePerAction(rows,
        [
            new(HawksEye, 1_000, burstShot, FidelityProcAttribution.Ambiguous),
            new(HawksEye, 3_000, burstShot, FidelityProcAttribution.Unmatched),
        ]);
        Assert.Empty(withNoise);

        // 原因动作没声明这个状态：日志说"是它发的"，而世界不会在它身上发，挂不上。
        var wrongCause = ProcScriptDeriver.DeriveHawksEyePerAction(rows,
        [
            new(HawksEye, 1_000, 7_409u, FidelityProcAttribution.PacketExact),
        ]);
        Assert.Empty(wrongCause);

        // 时刻对不上任何一条记录：不能就近凑一个。
        var offGrid = ProcScriptDeriver.DeriveHawksEyePerAction(rows,
        [
            new(HawksEye, 2_000, burstShot, FidelityProcAttribution.PacketExact),
        ]);
        Assert.Empty(offGrid);
    }

    [Fact]
    public void TheLogReaderJoinsThePacketInASecondPass()
    {
        // 计划 §5.2 第 1 条要求**两遍** join：先收事件、再解析。原因 `cast` 晚于 `applybuff`
        // 到达是常态（同毫秒排序先给 buff，实测 379 条鹰眼、80 条 BlastReady 就是这样），
        // 边读边查会把它们全判成"没有包级证据"，`3861` 的 anchored 数就会从 946 掉到 543。
        //
        // 这条钉的就是"第二遍"：`cast` 事件写在 `applybuff` **之后**，两路仍然必须 join 上。
        var package = NewTempRepository();
        try
        {
            // `cast` 事件写在 `applybuff` **之后**：第一遍 join 会漏掉，第二遍才能配上。
            // 诗人 actor 是 1（与 `SyntheticSequence().BardActorId` 一致，否则 `Locate` 会拒掉这份缓存）。
            WriteCache(package, "SYNTH-JOIN", 1, 1,
                """{"timestamp":1000,"type":"applybuff","sourceID":1,"targetID":1,"ability":{"guid":1003861,"name":"Hawk's Eye"},"packetID":9001,"extraAbility":{"guid":16495,"name":"Burst Shot","type":128},"targetable":1}""",
                """{"timestamp":1000,"type":"cast","sourceID":1,"targetID":1,"ability":{"guid":16495,"name":"Burst Shot"},"packetID":9001,"targetable":1}""");
            var log = FidelityLogEvents.Load(package, SyntheticSequence("SYNTH-JOIN"));
            // 两遍 join 成功：一条 causal grant，时刻是 cast 的（这里是同一时刻）。
            var grant = Assert.Single(log.ProcGrants);
            Assert.Equal(FidelityProcAttribution.PacketExact, grant.Attribution);
            Assert.Equal(16_495u, grant.CauseActionId);
            Assert.Equal(0, log.ProcGrantDiagnostics.Ambiguous);
            Assert.Equal(0, log.ProcGrantDiagnostics.Unmatched);
            // 区间也拿到了同一个锚点：第二遍解析才可能成功。
            var interval = Assert.Single(log.BuffIntervals);
            Assert.Equal(1_000L, interval.AnchoredStartMs);
        }
        finally
        {
            DeleteDirectory(package);
        }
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
    public void ACastWithNoLoggedTargetStaysInBothDenominators()
    {
        // `target: none` 不能进排除表。排除表只削减**日志侧**分母，而世界侧对同一发
        // 照样提交、照样留在 `worldTotal` 里 —— 于是 precision 被"日志侧已经赦免过的那些事件"扣分。
        // 实测 lindwurm 20 份 parse 共 361 条 `target: none`，只砍日志分母这一件事就让
        // precision 从 96.52 % 掉到 90.65 %，而 recall 一分不涨。
        //
        // 现在改成用**世界同一条规则**补目标（非敌对动作落队友、敌对动作落主目标），
        // 两侧目标口径一致。这条测试钉的就是"它还在两边分母里"。
        var root = NewTempRepository();
        try
        {
            var sequence = SyntheticSequence("SYNTH-NO-TARGET") with
            {
                Actions =
                [
                    Action(1_000, 7_406, "gcd"),
                    // 战斗之声是自身 buff，日志里常常没有 target 字段。
                    Action(2_000, 118, "ogcd") with { Target = "none" },
                    Action(3_500, 7_407, "gcd"),
                ],
            };
            WriteSyntheticSequence(root, sequence);
            var request = new FidelityFightRequest(
                root, "synthetic", "lindwurm", new FidelityFightThresholds("lindwurm", 0.99, 0.95, 0.95));
            var strict = FidelityFightRunner.Measure(request).Strict;

            // 三发全在日志分母里，一条都不许进排除表。
            Assert.Equal(3, strict.LogTotal);
            Assert.DoesNotContain(strict.Excluded, item => item.Event.ActionId == 118u);
            // 两条恒等式一起读才是"两侧同粒度"：世界侧交出去的每一发要么配上、要么留在残差里，
            // 而它**没有**被排除表悄悄挪出分母。
            Assert.Equal(strict.LogTotal, strict.Matched + strict.UnmatchedLog.Count);
            Assert.Equal(strict.WorldTotal, strict.Matched + strict.UnmatchedWorld.Count);
            Assert.True(
                strict.WorldTotal >= 3,
                $"the world handed out {strict.WorldTotal} event(s), fewer than the three logged ones");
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
        // `unmatchedWorld` / `excluded` 若是**写死的 0**：它们按列表长度报数，但汇总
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
    public void TheDeltaHistogramCountsEveryWindowExactlyOnce()
    {
        // `tickCountDelta` 是"每个窗口的世界跳数 − 日志跳数"的分布。它的每一档之和必须**等于窗口数**，
        // 否则把分布与 `n` 并排放时两边对不上，而两边各自看起来都很正常：每次循环加两次
        // （m2s 实测各档之和 852 对 426 个窗口），没有任何断言会红。
        var windows = new List<FidelityDotWindow>();
        var logTicks = new List<FidelityLogTick>();
        var worldTicks = new List<FidelityLogTick>();
        for (var index = 0; index < 6; index++)
        {
            var start = index * 30_000L;
            windows.Add(new FidelityDotWindow(CausticBite, BossActor, start, start + 30_000));
            logTicks.AddRange(Ticks(CausticBite, BossActor, start + 3_000, start + 6_000));
            // 交替：偶数窗多一跳、奇数窗正好，制造两种非零档。
            if (index % 2 == 0)
                worldTicks.AddRange(Ticks(CausticBite, BossActor, start + 3_000, start + 6_000, start + 9_000));
            else
                worldTicks.AddRange(Ticks(CausticBite, BossActor, start + 3_000, start + 6_000));
        }

        var match = FidelityMeasurement.MeasureDotWindows(
            windows, logTicks, worldTicks, BossActor);
        Assert.Equal(6, match.Windows);
        var histogram = 0;
        foreach (var bucket in match.TickCountDelta)
            histogram += bucket.Count;
        Assert.Equal(match.Windows, histogram);
        // 三个 +1、三个 0。
        Assert.Equal(3, match.TickCountDelta.Single(bucket => bucket.Delta == 1).Count);
        Assert.Equal(3, match.TickCountDelta.Single(bucket => bucket.Delta == 0).Count);
    }

    [Fact]
    public void TheGlobalTickRecallNeverExceedsProcessedLogTicks()
    {
        // `dot.globalRecall` 的分母是**主目标上的**日志跳，分子就必须同口径。以前世界侧把挂在 add /
        // 另一个 boss 上的跳也递进来，m2s 报出 5522/4720 = 117 % —— 一个召回率不可能超过 100 % 的读数。
        // 这条钉的就是口径：配对函数本身只认同状态、±100 ms，但**不能**拿别人的跳去凑主目标的账。
        var logTicks = Ticks(CausticBite, BossActor, 3_000, 6_000, 9_000);
        var otherTargetTicks = Ticks(CausticBite, 99, 3_000, 6_000, 9_000, 12_000, 15_000);
        var matched = FidelityMeasurement.MatchDotTicksGlobal(logTicks, otherTargetTicks);

        // 目标身份不在这个函数的键里（两侧都只传时刻），所以它会把 add 上的跳算成命中——
        // 这正是调用方必须先按目标筛的原因。断言的是"筛之前会超、筛之后不会"。
        Assert.Equal(3, matched);
        Assert.True(matched <= logTicks.Length);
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
            AssertKeys(rootElement.GetProperty("casts"), ["n", "skipped", "note", "canonical", "direct", "strict", "procGrants"]);
            AssertKeys(rootElement.GetProperty("dot"),
            [
                "n", "emptyWindows", "passedWindows", "passed", "rate", "scope", "coverage", "failures",
                "tickCountDelta", "logTicks", "worldTicks", "worldTickRatio", "globalRecall", "globalMatched",
                "applies", "excess", "offTarget", "allTargets", "perStatus",
            ]);
            // 全目标口径（§4.4 ③）与 `dot` 并列存在，形状固定：外部读者按 key 匹配。
            AssertKeys(rootElement.GetProperty("dot").GetProperty("allTargets"),
                ["n", "emptyWindows", "passedWindows", "rate", "logTicks", "worldTicks", "matchedTicks",
                 "offTargetWindows", "offTargetLogTicks", "note"]);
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

    [Fact]
    public void OneAoEPacketCountsAsOneExecutionAndItsExtraTargetsAreReportedApart()
    {
        // §57：日志对 AoE 按目标各记一条 `damage`（同 `packetID`），而世界一次 `TryUseAction`
        // 只结算一条。分母按命中数、分子按发动数时这一项必然偏低，偏低多少由 AoE 密度决定
        // （实测 lindwurm 2.9 % / m1s 7.7 % / m2s 17.6 %）。这条钉住"折叠成发动数"，
        // 并钉住折叠前的命中数仍然可读——否则"分母为什么变了"无从查起。
        var anchors = new List<FidelityMeasurement.LogCast>();
        var log = new List<FidelityLogDamage>
        {
            new(7_409, 1_000, 700),   // 同一次发动，命中三个目标
            new(7_409, 1_130, 700),
            new(7_409, 1_260, 700),
            new(16_495, 3_000, 701),  // 另一次发动
        };
        foreach (var entry in log)
            anchors.Add(new FidelityMeasurement.LogCast(entry.ActionId, true, entry.AtMs));

        var world = new List<DiagnosticDamageEvent>
        {
            new(1_000, 7_409, 1, 100f),
            new(3_000, 16_495, 1, 100f),
        };

        var match = FidelityMeasurement.MatchDamage(log, world, new HashSet<uint> { 7_409, 16_495 }, anchors);

        // 四条日志行折叠成两次发动，两次都配上了世界。
        Assert.Equal(2, match.LogTotal);
        Assert.Equal(2, match.Matched);
        Assert.Equal(0, match.Missing);
        // 折叠前的命中数单独可读，差额就是 AoE 多出来的那两条。
        Assert.Equal(4, match.TargetHits);
    }

    [Fact]
    public void RowsWithoutAPacketIdAreNeverFoldedTogether()
    {
        // 缺包号的行没有"同一次发动"的证据，逐条各算一次。把它们并成一条会让任何缺包号的
        // 日志看起来都像"世界少打了几发"，方向恰好相反（是分母被缩小）。
        var log = new List<FidelityLogDamage>
        {
            new(7_409, 1_000),
            new(7_409, 1_100),
            new(7_409, 1_200),
        };
        var anchors = new List<FidelityMeasurement.LogCast>
        {
            new(7_409, true, 1_000),
            new(7_409, true, 1_100),
            new(7_409, true, 1_200),
        };

        var match = FidelityMeasurement.MatchDamage(log, [], new HashSet<uint> { 7_409 }, anchors);

        Assert.Equal(3, match.LogTotal);
        Assert.Equal(3, match.TargetHits);
        Assert.Equal(3, match.Missing);
    }


    [Fact]
    public void OneApplyAndTwoRefreshesStayThreeGrantsEvenWhenTheyMergeIntoOneInterval()
    {
        // 计划 §5.3 第一条：一次 apply + 两次 refresh 合成一个持续区间之后，grant 仍然是**三条**。
        // 区间回答的是"这条 buff 什么时候挂着"，回答不了"发过几次"；从合并后的 on 区间反推
        // grant 数会永远得到 1，而 3861 这类高频 proc 的真实发数是认证的主分母。
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH-GRANT", 1, bard: 1,
                CastEvent(1_000, 16_495, packetId: 100),
                BuffEvent(1_000, "applybuff", HawksEye, target: 1, packetId: 100, extraActionId: 16_495),
                // 两次 refresh 都带上自己的包号与效果动作：三条 grant 各有各的原因。
                CastEvent(3_000, 16_495, packetId: 101),
                BuffEvent(3_000, "refreshbuff", HawksEye, target: 1, packetId: 101, extraActionId: 16_495),
                CastEvent(5_000, 97, packetId: 102),
                BuffEvent(5_000, "refreshbuff", HawksEye, target: 1, packetId: 102, extraActionId: 97),
                BuffEvent(9_000, "removebuff", HawksEye, target: 1));
            var log = FidelityLogEvents.Load(root, SyntheticSequence("SYNTH-GRANT"));

            // 区间只有一条（刷新不切段）。
            var interval = Assert.Single(log.BuffIntervals);
            Assert.Equal((HawksEye, 1_000L, 9_000L), (interval.StatusId, interval.StartMs, interval.EndMs));

            // grant 是三条，各自带着自己的原因动作。
            Assert.Equal(3, log.ProcGrants.Count);
            Assert.Equal([(16_495u, 1_000L), (16_495u, 3_000L), (97u, 5_000L)],
                log.ProcGrants.Select(grant => (grant.CauseActionId, grant.CastAtMs)).ToArray());
            Assert.Equal(3, log.ProcGrantDiagnostics.PacketExact);
            Assert.Equal(0, log.ProcGrantDiagnostics.Ambiguous);
            Assert.Equal(0, log.ProcGrantDiagnostics.Unmatched);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void DuplicateLinesFromAPageBoundaryNeitherAddNorRemoveAGrant()
    {
        // 计划 §5.2 ① 的"稳定去重"：同一份 events.jsonl 被分页取回时，边界附近的行会整行重复。
        // 重复行不是"又发了一次 proc"。这里钉两件事：
        //   ① 完全相同的重复行只算一条；
        //   ② **同刻但不同包号**的两条是真事件，不能被压成一条——去重键必须带事件身份，
        //      只按"时刻 + 状态"去重会把同一毫秒里的两次真实发放吞掉一条。
        var root = NewTempRepository();
        try
        {
            var first = CastEvent(1_000, 16_495, packetId: 200);
            var firstGrant = BuffEvent(
                1_000, "applybuff", HawksEye, target: 1, packetId: 200, extraActionId: 16_495);
            var second = CastEvent(1_000, 16_495, packetId: 201);
            var secondGrant = BuffEvent(
                1_000, "applybuff", HawksEye, target: 1, packetId: 201, extraActionId: 16_495);
            WriteCache(root, "SYNTH-DUP", 1, bard: 1,
                first,
                firstGrant,
                // 分页边界：前两行原样又出现一次。
                first,
                firstGrant,
                // 同一毫秒的另一条真事件：包号不同，必须各自留下。
                second,
                secondGrant);
            var log = FidelityLogEvents.Load(root, SyntheticSequence("SYNTH-DUP"));

            // 两条 grant 的时刻与原因动作都相同，凭配对后的字段分不开——这正是去重键
            // 必须带**事件身份**（含包号）而不是"时刻 + 状态"的原因。
            Assert.Equal(2, log.ProcGrants.Count);
            Assert.All(log.ProcGrants, grant => Assert.Equal(1_000L, grant.CastAtMs));
            Assert.Equal(2, log.ProcGrantDiagnostics.PacketExact);

            // 输入顺序变化不改变结果：把重复行挪到文件开头，grant 数与归因不变。
            WriteCache(root, "SYNTH-DUP", 1, bard: 1,
                first,
                second,
                secondGrant,
                firstGrant,
                firstGrant);
            var reordered = FidelityLogEvents.Load(root, SyntheticSequence("SYNTH-DUP"));
            Assert.Equal(2, reordered.ProcGrants.Count);
            Assert.Equal(2, reordered.ProcGrantDiagnostics.PacketExact);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }


    [Fact]
    public void EveryCountStaysConservedWhenAnEventIsMissingOnOneSide()
    {
        // 计划 §5.3 第五条：多段伤害、重复输入、缺一个 log/world 事件 ⇒ **计数守恒**、
        // recall/precision ≤ 1、unmatched 表非空时整场汇总不能把它丢掉。
        // 这三条是同一条不变式的三个面：分母不能靠"少算一点"变小。
        var anchors = new List<FidelityMeasurement.LogCast>
        {
            new(7_409, true, 1_000),
            new(7_409, true, 3_500),
            new(16_495, true, 6_000),
        };
        // 日志：第一发三段的直伤只记成一条（多段在日志侧还是一发），第三发世界没有。
        var log = new List<FidelityLogDamage>
        {
            new(7_409, 1_100),
            new(7_409, 3_600),
            new(16_495, 6_100),
        };
        // 世界：给第一发重复一条（同一动作、同一锚点），第二发缺失。
        var world = new List<DiagnosticDamageEvent>
        {
            new(1_000, 7_409, 1, 100f),
            new(1_000, 7_409, 1, 100f),
            new(6_000, 16_495, 1, 100f),
        };

        var match = FidelityMeasurement.MatchDamage(log, world, new HashSet<uint> { 7_409, 16_495 }, anchors);

        // ① 计数守恒：两侧各自的"总数 = 配上 + 没配上"，一分都不许在汇总时蒸发。
        Assert.Equal(log.Count, match.LogTotal);
        Assert.Equal(match.LogTotal, match.Matched + match.Missing);
        Assert.Equal(match.WorldTotal, match.Matched + match.Extra);

        // ② 率不可能超过 1（这道门以前出过 117 % 的读数，因为分子与分母用了不同口径）。
        Assert.InRange(match.Rate, 0d, 1d);

        // ③ 缺掉的那一发**点名**留在 missing 里（记的是日志里的伤害时刻，不是锚点），
        // 重复的那一条进 extra——不静默丢、也不互相抵。
        Assert.Equal(2, match.Matched);
        Assert.Equal(1, match.Missing);
        Assert.Equal(1, match.Extra);
        Assert.Equal(3_600L, Assert.Single(match.MissingEvents).AtMs);
    }


    [Fact]
    public void AnEmptyGrantStreamStaysAnExplicitZeroInsteadOfBeingBackfilledFromCasts()
    {
        // 计划 §5.3 第二条：v2 明明没有 grant、后面却打了 proc 动作 ⇒ 如实暴露"复现不了"，
        // **不许**从 cast-only 推断回补。这是一条关于"分母从哪里来"的边界：如果把"打过辉煌箭"
        // 倒推成"那之前一定有鹰眼"，认证就会用推断的运气去对账观测的运气，缺的那一段永远看不见。
        var refulgent = 7_409u;
        var burstShot = 16_495u;
        var rows = new List<FflogsReferenceSequence.ActionRow>
        {
            GcdRow(1_000, burstShot, "burst-shot"),
            // 这一发辉煌箭在日志里打出来了，但没有任何 grant 事件支撑它。
            GcdRow(3_500, refulgent, "refulgent-arrow"),
        };

        var observed = ProcScriptDeriver.DeriveFromGrants(rows, []);

        // ① 显式空脚本 = "日志证明零次发放"，不是"没有脚本，请随机"。
        Assert.Equal(SimulatedProcEvidence.GrantObserved, observed.Script.HawksEyeEvidence);
        Assert.Empty(observed.Script.HawksEyeAfterActionUse);
        Assert.Empty(observed.Script.HawksEyeAfterWeaponUse);
        Assert.Equal(0, observed.HawksEyeGrants);
        Assert.Equal(0, observed.Script.ScriptedGrantCount);
        Assert.Equal("grant-observed", observed.HawksEyeEvidenceName);

        // ② 同一份记录走 cast-only 推断会给出"发过"，证据等级也必须**另标一档**——
        // 两条路不能互相冒充，否则"补上了"与"观测到了"在报告里长得一模一样。
        var inferred = ProcScriptDeriver.DeriveWithDiagnostics(rows);
        Assert.NotEmpty(inferred.Script.HawksEyeAfterWeaponUse);
        Assert.Equal(SimulatedProcEvidence.CastOnlyInference, inferred.Script.HawksEyeEvidence);
        Assert.Equal("cast-inference", inferred.HawksEyeEvidenceName);
        // 就是这一条差距：推断说发过 1 次，观测说有 0 次。它必须留在读数里，不能被回补抹平。
        Assert.Equal(1, inferred.HawksEyeGrants);
        Assert.NotEqual(inferred.Script.ScriptedGrantCount, observed.Script.ScriptedGrantCount);
    }


    [Fact]
    public void TwoTargetsAreNeverCrossedAndAMissingDotIsNotInventedByIronJaws()
    {
        // 计划 §5.3 第四条：双目标、两条 DoT 同时到期与错开到期、目标提前消失都要**分别保留**，
        // 绝不串目标；真正缺失的 DoT 不能被新造出来。这条钉的是日志侧窗口的构造，
        // 也就是"哪一条 DoT 在哪一个目标上从什么时候挂到什么时候"。
        var add = 99L;
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH-TWO-TARGETS", 1, bard: 1,
                // 主目标：两条 DoT 同时开、错开关。
                DebuffEvent(1_000, "applydebuff", CausticBite, BossActor),
                DebuffEvent(1_000, "applydebuff", Stormbite, BossActor),
                DebuffEvent(20_000, "removedebuff", CausticBite, BossActor),
                DebuffEvent(30_000, "removedebuff", Stormbite, BossActor),
                // 小怪：只有一条 DoT，且随目标消失而提前关（它不是被刷新，是被移除）。
                DebuffEvent(5_000, "applydebuff", CausticBite, add),
                DebuffEvent(9_000, "removedebuff", CausticBite, add),
                // 小怪身上的另一条 DoT 从头到尾没有：世界不能因为主目标有就替它补一条。
                DebuffEvent(12_000, "refreshdebuff", Stormbite, BossActor),
                // 跳伤：每个窗口都要有自己的跳，否则零跳的窗口会被整窗排除出分母（`dot.emptyWindows`），
                // 那样"窗口分成主目标三条 / 小怪一条"这件事就测不出来了。
                DebuffEvent(3_000, "damage", CausticBite, BossActor),
                DebuffEvent(6_000, "damage", CausticBite, BossActor),
                DebuffEvent(3_000, "damage", Stormbite, BossActor),
                DebuffEvent(6_000, "damage", Stormbite, BossActor),
                DebuffEvent(15_000, "damage", Stormbite, BossActor),
                DebuffEvent(6_000, "damage", CausticBite, add));
            var log = FidelityLogEvents.Load(root, SyntheticSequence("SYNTH-TWO-TARGETS"));

            // 四条窗口：主目标两条 + 小怪一条 + 主目标刷新后的一条。
            Assert.Equal(4, log.DotWindows.Count);
            var onBoss = log.DotWindows.Where(window => window.TargetId == BossActor).ToArray();
            var onAdd = log.DotWindows.Where(window => window.TargetId == add).ToArray();
            Assert.Equal(3, onBoss.Length);
            var addWindow = Assert.Single(onAdd);

            // 小怪那条：起点 5000、终点是它自己的移除时刻（9000），**不是**主目标的 20000/30000。
            Assert.Equal((CausticBite, 5_000L, 9_000L), (addWindow.StatusId, addWindow.StartMs, addWindow.EndMs));

            // 主目标两条同时开、错开关：各自按自己的移除走，谁也不延长谁。
            Assert.Contains(onBoss, window =>
                window.StatusId == CausticBite && window.StartMs == 1_000 && window.EndMs == 20_000);
            Assert.Contains(onBoss, window =>
                window.StatusId == Stormbite && window.StartMs == 1_000 && window.EndMs == 12_000);
            // 12 000 那次刷新给 Stormbite 开了第二段；它挂在主目标上，不挂在小怪上。
            Assert.Contains(onBoss, window =>
                window.StatusId == Stormbite && window.StartMs == 12_000 && window.TargetId == BossActor);

            // 小怪身上从头到尾只有 CausticBite：没有任何一条 Stormbite 窗口落在它身上。
            Assert.DoesNotContain(onAdd, window => window.StatusId == Stormbite);

            // 窗口分组时只数主目标：小怪那一条必须出现在 off-target 一侧，不进认证分母。
            var match = FidelityMeasurement.MeasureDotWindows(
                log.DotWindows, log.DotTicks, log.DotTicks, BossActor);
            Assert.Equal(3, match.Windows);
            Assert.Equal(1, match.OffTargetWindows);
        }
        finally
        {
            DeleteDirectory(root);
        }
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

    /// <param name="extraActionId">
    /// 第二路因果证据（`extraAbility.guid`，日志直接写出"这一发是谁的效果"）。真实缓存里两路
    /// 齐备是常态（实测 91 份、3829 条 grant 全部两路存在），只留包号一路会被降级成
    /// `SingleEvidence`——那是对的，但没有第二路就测不出一条 `PacketExact`。
    /// </param>
    private static string BuffEvent(
        long timestamp, string type, uint status, int target, long? packetId = null, uint? extraActionId = null)
    {
        var payload = new Dictionary<string, object?>
        {
            ["timestamp"] = timestamp,
            ["type"] = type,
            ["sourceID"] = 1,
            ["targetID"] = target,
            ["ability"] = new { guid = 1_000_000 + status },
        };
        if (packetId is { } packet)
            payload["packetID"] = packet;
        if (extraActionId is { } extra)
            payload["extraAbility"] = new { guid = extra };
        return JsonSerializer.Serialize(payload);
    }

    /// <summary>一条诗人自己的 `cast` 事件：`packetID` 就是它与 buff 事件之间的因果链。</summary>
    private static string CastEvent(long timestamp, uint actionId, long? packetId = null)
    {
        var payload = new Dictionary<string, object?>
        {
            ["timestamp"] = timestamp,
            ["type"] = "cast",
            ["sourceID"] = 1,
            ["targetID"] = 1,
            ["ability"] = new { guid = actionId },
        };
        if (packetId is { } packet)
            payload["packetID"] = packet;
        return JsonSerializer.Serialize(payload);
    }

    private static string DamageEvent(long timestamp, uint actionId) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type = "damage",
            sourceID = 1,
            targetID = 9,
            ability = new { guid = actionId },
        });

    // 目标身上的 DoT：日志里按 `ability.guid = 1_000_000 + 状态 id` 编，`sourceID` 是诗人自己
    // （`FidelityLogEvents` 在 `applydebuff` 分支上仍按诗人过滤，只有 `death` 豁免）。
    private static string DebuffEvent(long timestamp, string type, uint status, long target) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type,
            sourceID = 1,
            targetID = target,
            ability = new { guid = 1_000_000u + status },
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
            Path.GetTempPath(), "AEAssist4.CombatRoutine.Fidelity", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
