using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// R1.4 认证项从测量记录怎么换算出来。
///
/// 这一组钉的是"分母该是谁"：认证失败最常见的伪装不是算错比例，而是**偷偷换分母**
/// （只数已映射的、只数有日志侧读取器的、把没量的维度从清单里删掉）。
/// </summary>
public sealed class FidelityCertificationBuilderTests
{
    private static readonly uint BattleVoice = JobIds.Current.Statuses.BattleVoice;

    /// <summary>强化药（49）。它结构上测不到，认证项只写"排除了、日志里几段"，不进分母。</summary>
    private const uint PotionStatus = AEAssist4.Simulation.SimulatedActionSpecs.BardPotionStatusId;

    [Fact]
    public void TheItemListIsFixedAndOrderedBecauseItIsReadByKey()
    {
        var items = FidelityCertificationBuilder.Build(Measurement(strictMatched: 100, strictLog: 100, strictWorld: 100));

        // 顺序即契约：JSON 里 items 的数组顺序会被逐项比对。
        Assert.Equal(
            [
                "cast-recall",
                "cast-precision",
                "dot-windows-main-target",
                "dot-all-targets",
                "buff-battle-voice",
                "key-buffs-beyond-141",
                "critical-mapping",
                "time-offset-policy",
            ],
            items.Select(item => item.Key).ToArray());
    }

    [Fact]
    public void RecallAndPrecisionUseTheirOwnDenominators()
    {
        // 世界打了 100 发、命中 90；日志有 200 发。两个比例的分母不同，这就是为什么必须分开报。
        var items = FidelityCertificationBuilder.Build(
            Measurement(strictMatched: 90, strictLog: 200, strictWorld: 100));

        var recall = items[0];
        var precision = items[1];
        Assert.Equal(90, recall.Numerator);
        Assert.Equal(200, recall.Denominator);
        Assert.Equal(FidelityCertification.Status.Fail, recall.Status);

        Assert.Equal(90, precision.Numerator);
        Assert.Equal(100, precision.Denominator);
        Assert.Equal(FidelityCertification.Status.Fail, precision.Status);
    }

    [Fact]
    public void AWorldThatInventsCastsIsCaughtByPrecisionEvenWhenRecallLooksFine()
    {
        // 日志 100 发全复现，但世界多打了 900 发：召回 100 %、精确率 10 %。
        // 只报召回的旧口径会给满分，这正是 §4.4 ① 要求双向的理由。
        var items = FidelityCertificationBuilder.Build(
            Measurement(strictMatched: 100, strictLog: 100, strictWorld: 1000));

        Assert.Equal(FidelityCertification.Status.Pass, items[0].Status);
        Assert.Equal(FidelityCertification.Status.Fail, items[1].Status);
        Assert.Equal("untested", FidelityCertification.Verdict(items));
    }

    [Fact]
    public void DotAllTargetsIsNotApplicableOnlyWhenTheLogReallyHasNoOffTargetWindow()
    {
        var none = FidelityCertificationBuilder.Build(Measurement(offTargetWindows: 0, offTargetBoss: 0, offTargetOther: 0));
        Assert.Equal(FidelityCertification.Status.NotApplicable, none[3].Status);
        Assert.Contains("a main-target-only gate cannot hide a shortfall", none[3].Detail, StringComparison.Ordinal);

        // 有窗但全目标口径一个都量不出来（分母 0）⇒ 必须报 UNTESTED，并把"几个在第二 boss、几个在 add"
        // 写出来——不能因为"现在测不了"就从分母里消失。
        var some = FidelityCertificationBuilder.Build(Measurement(offTargetWindows: 88, offTargetBoss: 40, offTargetOther: 48));
        Assert.Equal(FidelityCertification.Status.Untested, some[3].Status);
        Assert.Equal(88, some[3].Denominator);
        Assert.Null(some[3].Measured);
        Assert.Contains("40 on a second boss actor", some[3].Detail, StringComparison.Ordinal);
        Assert.Contains("48 on adds", some[3].Detail, StringComparison.Ordinal);

        // 小怪格与第二 boss 格现在**都默认开**（§48 / §49 / §59），"世界表达不了"这个理由不再成立，
        // 所以 detail 必须写"两个落点都开着"，并且**不得**再声称落点因为"读数变差"被关掉。
        Assert.Contains("still outside the all-target denominator", some[3].Detail, StringComparison.Ordinal);
        Assert.Contains("are both on by default", some[3].Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("SECOND_TARGET=1", some[3].Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("made the reading worse", some[3].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// 全目标口径一旦量得出来，`dot-all-targets` 就**必须**用它的分子分母，不能借门那一份。
    ///
    /// 这条是 §50 的直接延续：读数早就有了（`dot.allTargets` 自 §52 起写进报告），而认证项还在报
    /// `UNTESTED`——"测了但没人读"比"没测"更难发现，因为两者在报告里长得一模一样。
    /// 夹具刻意让两个口径**不同**（门 8/10，全目标 12/20），从而分辨用的是哪一份。
    /// </summary>
    [Fact]
    public void DotAllTargetsReadsTheAllTargetNumbersNotTheGatesOwn()
    {
        var items = FidelityCertificationBuilder.Build(
            Measurement(dotWindows: 10, dotPassed: 8, dotAllWindows: 20, dotAllPassed: 12));

        var allTargets = items[3];
        Assert.Equal(12, allTargets.Numerator);
        Assert.Equal(20, allTargets.Denominator);
        Assert.Equal(0.6, allTargets.Measured!.Value, 6);
        Assert.Equal(FidelityCertification.Status.Fail, allTargets.Status);

        // 门自己那一项仍在报主目标口径，两条不许互相污染。
        Assert.Equal(8, items[2].Numerator);
        Assert.Equal(10, items[2].Denominator);
    }

    /// <summary>
    /// 全目标口径里也含主目标，所以它的分母**永远不小于**门的那个分母。
    ///
    /// 这是最便宜的一条结构不变量：如果哪天有人把 `DotAll` 误接成"只数非主目标"，两个数的相对大小会立刻反过来，
    /// 而率本身可能仍然看起来合理。
    /// </summary>
    [Fact]
    public void TheAllTargetDenominatorNeverShrinksBelowTheMainTargetOne()
    {
        var items = FidelityCertificationBuilder.Build(
            Measurement(dotWindows: 10, dotPassed: 9, dotAllWindows: 31, dotAllPassed: 20));

        Assert.True(items[3].Denominator >= items[2].Denominator);
        Assert.True(items[3].Numerator >= items[2].Numerator);
    }

    [Fact]
    public void BattleVoiceReadsStatus141AndNotTheAggregate()
    {
        // 聚合行是对的（100/100），但 141 自己只对了 1/10：认证必须看 141。
        var items = FidelityCertificationBuilder.Build(
            Measurement(battleVoiceMatched: 1, battleVoiceAnchored: 10, aggregateMatched: 100, aggregateAnchored: 100));

        Assert.Equal(1, items[4].Numerator);
        Assert.Equal(10, items[4].Denominator);
        Assert.Equal(FidelityCertification.Status.Fail, items[4].Status);
    }

    [Fact]
    public void MissingBattleVoiceIntervalIsUntestedRatherThanZeroPercent()
    {
        var items = FidelityCertificationBuilder.Build(Measurement(battleVoiceMatched: 0, battleVoiceAnchored: 0));

        Assert.Equal(FidelityCertification.Status.Untested, items[4].Status);
        Assert.Null(items[4].Measured);
        Assert.Contains("no anchored Battle Voice", items[4].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyBuffsBeyondBattleVoiceIsMeasuredPerStatusInsteadOfFilledWithZero()
    {
        // §4.4 ④：buff 不能只测 141。这一项现在对**其余每个建模状态**都报自己的命中数，
        // detail 里逐条写 `id matched/anchored`——读的人要能立刻看出是哪一个拖累的。
        var items = FidelityCertificationBuilder.Build(
            Measurement(keyBuffs: [(125u, 90, 100), (3_861u, 30, 100)]));
        var beyond = items[5];

        Assert.Equal(120, beyond.Numerator);
        Assert.Equal(200, beyond.Denominator);
        Assert.Equal(FidelityCertification.Status.Fail, beyond.Status);
        Assert.Contains("125 90/100", beyond.Detail, StringComparison.Ordinal);
        Assert.Contains("3861 30/100", beyond.Detail, StringComparison.Ordinal);
        // 141 归上一项，不能在这条里被重复计入分母。
        Assert.DoesNotContain("141 ", beyond.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyBuffsBeyondBattleVoiceNamesTheExcludedPotionsInsteadOfDroppingThem()
    {
        // 排除项不能静默消失：药是道具，重放不投递道具施法，日志侧读取器也不收它。
        // 于是这一行读到的计数必然是 0——**不许把"没读"印成"真机上没吃药"**，
        // 所以 detail 只该说"排除了谁、为什么测不到"。
        var items = FidelityCertificationBuilder.Build(
            Measurement(keyBuffs: [(125u, 100, 100)], excludedPotions: 35));
        var beyond = items[5];

        Assert.Equal(FidelityCertification.Status.Pass, beyond.Status);
        Assert.Contains("excluded: 49", beyond.Detail, StringComparison.Ordinal);
        Assert.Contains("no item casts", beyond.Detail, StringComparison.Ordinal);
        // 关键：不能出现"35 log interval(s)"这类会被读成实测的计数。
        Assert.DoesNotContain("35 log interval", beyond.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void CriticalMappingIsMeasuredInsteadOfHeldUntested()
    {
        // 这一项必须实测，不许留 UNTESTED（只对账 cast 时它恒 UNTESTED）。世界侧记直伤、日志侧读直伤之后，
        // 它有了真正的分母，于是"没测"这个状态不该再出现。
        var items = FidelityCertificationBuilder.Build(Measurement(
            damageMatched: 95,
            damageLog: 100,
            damageMissing: 5));
        var critical = items[6];

        Assert.Equal(FidelityCertification.Status.Fail, critical.Status);
        Assert.Equal(FidelityCertification.CriticalTarget, critical.Target);
        Assert.Equal(95, critical.Numerator);
        Assert.Equal(100, critical.Denominator);
    }

    [Fact]
    public void CriticalMappingAtOneHundredPercentPassesAndSomeGapDoesNot()
    {
        // 判据是 100 %，不是"率够高就行"：99 % 必须红。这一条钉住判据没被悄悄放宽。
        var perfect = FidelityCertificationBuilder.Build(Measurement(damageMatched: 50, damageLog: 50));
        Assert.Equal(FidelityCertification.Status.Pass, perfect[6].Status);

        var almost = FidelityCertificationBuilder.Build(
            Measurement(damageMatched: 99, damageLog: 100, damageMissing: 1));
        Assert.Equal(FidelityCertification.Status.Fail, almost[6].Status);
    }

    [Fact]
    public void CriticalMappingNamesTheUnmappedActionsInsteadOfDroppingThem()
    {
        // "非关键未知必须列明确排除名单"：药与自动攻击世界根本没有，它们不进分母，
        // 但必须在 detail 里点名。写成 "excluded: none" 等于把排除项说没了。
        var items = FidelityCertificationBuilder.Build(Measurement(
            damageMatched: 40,
            damageLog: 40,
            damageAutoAttacks: 351,
            damageUnmapped: [(999_001u, 7)]));
        var critical = items[6];

        Assert.Contains("8 x351 (auto attack: the world does not model it)", critical.Detail, StringComparison.Ordinal);
        Assert.Contains("999001 x7 (not in the action table)", critical.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("excluded: none", critical.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void CriticalMappingIsUntestedWhenTheLogHasNoDirectDamageAtAll()
    {
        // 分母 0 = 这份日志没有可比数据，不是"全都对上了"。`Judge` 的既有约定，这一条钉住它
        // 在改造之后仍然成立。
        var items = FidelityCertificationBuilder.Build(Measurement());
        Assert.Equal(FidelityCertification.Status.Untested, items[6].Status);
    }

    [Fact]
    public void TheOffsetPolicyIsNotApplicableOnlyBecauseNoCalibrationIsApplied()
    {
        var items = FidelityCertificationBuilder.Build(Measurement());
        Assert.Equal(FidelityCertification.Status.NotApplicable, items[7].Status);
        Assert.Contains("t=0 alignment", items[7].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void AFullyMeasuredPassingFightStillCannotCertify()
    {
        // 这是这一组最重要的断言：即使 cast / dot / buff 全达标，只要 key-buffs / critical-mapping
        // 还没接线，整场认证就不成立。R1.4 的"未测不得通过"就落在这里。
        var items = FidelityCertificationBuilder.Build(
            Measurement(
                strictMatched: 1000,
                strictLog: 1000,
                strictWorld: 1000,
                dotWindows: 100,
                dotPassed: 100,
                battleVoiceMatched: 100,
                battleVoiceAnchored: 100,
                aggregateMatched: 100,
                aggregateAnchored: 100));

        Assert.Equal(FidelityCertification.Status.Pass, items[0].Status);
        Assert.Equal(FidelityCertification.Status.Pass, items[1].Status);
        Assert.Equal(FidelityCertification.Status.Pass, items[2].Status);
        Assert.Equal(FidelityCertification.Status.Pass, items[4].Status);

        Assert.False(FidelityCertification.Certifies(items));
        Assert.Equal("untested", FidelityCertification.Verdict(items));
    }

    // ---- 合成测量记录 ----

    private static FidelityFightMeasurement Measurement(
        int strictMatched = 10,
        int strictLog = 10,
        int strictWorld = 10,
        int dotWindows = 10,
        int dotPassed = 9,
        int dotAllWindows = 0,
        int dotAllPassed = 0,
        int offTargetWindows = 0,
        int offTargetBoss = 0,
        int offTargetOther = 0,
        int battleVoiceMatched = 5,
        int battleVoiceAnchored = 5,
        int aggregateMatched = 5,
        int aggregateAnchored = 5,
        (uint StatusId, int Matched, int Anchored)[]? keyBuffs = null,
        int excludedPotions = 0,
        int damageMatched = 0,
        int damageLog = 0,
        int damageMissing = 0,
        int damageExtra = 0,
        int damageAutoAttacks = 0,
        (uint ActionId, int Matched, int Log)[]? damageActions = null,
        (uint ActionId, int Count)[]? damageUnmapped = null)
    {
        var strict = new FidelityStrictMatcher.StrictMatch(
            strictMatched,
            strictLog,
            strictWorld,
            GcdMatched: strictMatched,
            GcdLogTotal: strictLog,
            GcdWorldTotal: strictWorld,
            OgcdMatched: 0,
            OgcdLogTotal: 0,
            OgcdWorldTotal: 0,
            UnmatchedLog: [],
            UnmatchedWorld: [],
            Excluded: []);

        var dot = new FidelityMeasurement.DotMatch(
            Windows: dotWindows,
            Passed: dotPassed,
            LogTicks: dotWindows * 10,
            WorldTicks: dotWindows * 10,
            MatchedTicks: dotPassed * 10,
            Statuses: [],
            CoverageDeficit: 0,
            CoverageExcess: 0,
            Timing: 0,
            TickCountDelta: [],
            OffTargetWindows: offTargetWindows,
            OffTargetLogTicks: offTargetWindows * 10)
        {
            OffTargetBossWindows = offTargetBoss,
            OffTargetOtherWindows = offTargetOther,
        };

        // 全目标口径（§4.4 ③）：与门那一份**分开**，由调用方给的分子分母决定。
        var dotAll = new FidelityMeasurement.DotMatch(
            Windows: dotAllWindows,
            Passed: dotAllPassed,
            LogTicks: dotAllWindows * 10,
            WorldTicks: dotAllWindows * 10,
            MatchedTicks: dotAllPassed * 10,
            Statuses: [],
            CoverageDeficit: 0,
            CoverageExcess: 0,
            Timing: 0,
            TickCountDelta: [],
            OffTargetWindows: 0,
            OffTargetLogTicks: 0);

        FidelityMeasurement.BuffAnchoredStatusMatch Row(uint statusId, int matched, int anchored) =>
            new(statusId, anchored, anchored, 0, matched, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

        var statusRows = new List<FidelityMeasurement.BuffAnchoredStatusMatch>
        {
            Row(BattleVoice, battleVoiceMatched, battleVoiceAnchored),
        };
        if (keyBuffs is not null)
        {
            foreach (var (statusId, keyMatched, keyAnchored) in keyBuffs)
                statusRows.Add(Row(statusId, keyMatched, keyAnchored));
        }

        if (excludedPotions > 0)
            statusRows.Add(Row(PotionStatus, excludedPotions, excludedPotions));

        var anchored = new FidelityMeasurement.BuffAnchoredMatch(
            Log: aggregateAnchored,
            Anchored: aggregateAnchored,
            Unanchored: 0,
            Matched: aggregateMatched,
            Missing: 0,
            DurationMismatch: 0,
            Extra: 0,
            Semantic: 0,
            StartDeltaP50Ms: 0,
            StartDeltaP90Ms: 0,
            EndDeltaP50Ms: 0,
            EndDeltaP90Ms: 0,
            Statuses: statusRows);

        var cast = new FidelityMeasurement.CastMatch(strictMatched, strictLog, strictMatched, strictLog, 0, 0, []);
        var parse = new FidelityParseMeasurement(
            Report: "synthetic",
            FightId: 1,
            CastTotal: strictLog,
            Cast: cast,
            Direct: cast,
            Strict: strict,
            EventsAvailable: true,
            EventsReason: null,
            Dot: dot,
            Buff: new FidelityMeasurement.BuffMatch(0, 0, 0, 0, [], []),
            BuffAnchored: anchored,
            DotExtra: new FidelityMeasurement.ExtraTicks(0, 0, 0, 0, 0, 0, [], []),
            Unmodelled: [],
            DamageMeasured: false,
            CanonicalDamageRatio: 0,
            DirectDamageRatio: 0);

        var controls = new FidelityControls(
            new FidelityControlResult(1, 1, 1d, true),
            new FidelityControlResult(1, 1, 1d, true),
            new FidelityControlResult(0, 1, 0d, true),
            new FidelityControlResult(0, 1, 0d, true),
            new FidelityControlResult(1, 1, 1d, true),
            ShiftThreshold: 0.829);

        var damage = new FidelityDamageArm("canonical", false, 0, 0, "no comparable aDPS", 0, 0, null);

        var actionRows = new List<FidelityMeasurement.DamageActionMatch>();
        if (damageActions is not null)
        {
            foreach (var (actionId, matched, log) in damageActions)
                actionRows.Add(new FidelityMeasurement.DamageActionMatch(actionId, log, log, matched));
        }

        var unmappedRows = new List<FidelityMeasurement.DamageUnmappedAction>();
        if (damageUnmapped is not null)
        {
            foreach (var (actionId, count) in damageUnmapped)
                unmappedRows.Add(new FidelityMeasurement.DamageUnmappedAction(actionId, count));
        }

        var damageMatch = new FidelityMeasurement.DamageMatch(
            LogTotal: damageLog,
            WorldTotal: damageMatched,
            Matched: damageMatched,
            Missing: damageMissing,
            Extra: damageExtra,
            DotLog: 0,
            DotMatched: 0,
            AutoAttacks: damageAutoAttacks,
            Actions: actionRows,
            Unmapped: [],
            MissingEvents: [])
        {
            UnmappedByAction = unmappedRows,
        };

        return new FidelityFightMeasurement(
            Set: "synthetic",
            Fight: "lindwurm",
            ParseCount: 1,
            Cast: cast,
            Direct: cast,
            Dot: dot,
            Buff: new FidelityMeasurement.BuffMatch(0, 0, 0, 0, [], []),
            BuffAnchored: anchored,
            DotExtra: new FidelityMeasurement.ExtraTicks(0, 0, 0, 0, 0, 0, [], []),
            DotApplies: new FidelityDotApplies(0, 0, 0),
            Unmodelled: [],
            Parses: [parse],
            Controls: controls,
            Reasons: [],
            DamageCanonical: damage,
            DamageDirect: damage)
        {
            Strict = strict,
            Damage = damageMatch,
            DotAll = dotAll,
        };
    }
}
