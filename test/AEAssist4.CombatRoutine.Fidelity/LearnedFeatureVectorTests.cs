using AEAssist4.BardAI.Trainer.Learned;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 学习策略 P0 ③：决策点特征向量（计划 §2、§4 D1–D3）的逐维手算、确定性、维数、字段清单与边界。
/// 手算例见 <see cref="HandSnapshot"/> 的注释；期望表按 <see cref="LearnedFeatureVector"/> 类注释的维度布局书写。
/// </summary>
public sealed class LearnedFeatureVectorTests
{
    // 手算例快照（时基 now = 1000 ms）：
    //   SV=50；Repertoire=2；Coda=1；歌=军神(2)剩余 22500 ms；放血 2/3、满层 30000 ms；烈毒/心神风不可用（MaxCharges=0）。
    //   距窗起 10000、距窗止 30000（超出 20 s 截断到 1）；窗内剩余 4 GCD；距下一 GCD 1250 ms。
    //   SV 溢出 40000 ms（比值 40000/10000 = 4）；Repertoire 溢出 5000 ms（5000 < 10000 → 窗前溢出，比值 0.5）。
    //   烈毒咬：剩余 30000、快照 1.0、可选中、存活 +∞ → 有效跳数 10。
    //   狂风蚀：剩余 0、快照 1.0（不在场）。当前倍率 M_now = 1.2。
    //   permitUntil = 4000（距 3000）；下一 Forbidden 起点 = 61000（距 60000）；距战斗结束 300000，已知；
    //   可选中、存活 +∞；队友窗在场、相位 60000。
    private static LearnedDecisionSnapshot HandSnapshot(
        double distStart = 10_000d, double distEnd = 30_000d, double alive = double.PositiveInfinity) => new()
    {
        SoulVoice = 50,
        Repertoire = 2,
        CodaCount = 1,
        ActiveSong = 2,
        SongRemainingMs = 22_500d,
        BloodletterCharge = new LearnedChargeReading(Charges: 2, MaxCharges: 3, FullInMs: 30_000d),
        CausticBiteCharge = new LearnedChargeReading(0, 0, 0d),
        MindWindCharge = new LearnedChargeReading(0, 0, 0d),
        DistToWindowStartMs = distStart,
        DistToWindowEndMs = distEnd,
        GcdsRemainingInWindow = 4,
        SoulVoiceOverflowMs = 40_000d,
        RepertoireOverflowMs = 5_000d,
        MsToNextGcd = 1_250d,
        CausticBiteDot = new LearnedDotReading(RemainingMs: 30_000d, SnapshotMultiplier: 1d),
        StormbiteDot = new LearnedDotReading(RemainingMs: 0d, SnapshotMultiplier: 1d),
        CurrentMultiplier = 1.2d,
        TargetSelectable = true,
        TargetAliveMs = alive,
        MsToFightEnd = 300_000d,
        FightEndKnown = true,
        NowMs = 1_000d,
        PermitUntilMs = 4_000d,
        NextForbiddenStartMs = 61_000d,
        PartyBuffActive = true,
        PartyWindowPhaseMs = 60_000d,
    };

    // ── (a) 手算例：逐维断言 ──────────────────────────────────────────────────

    [Fact]
    public void HandComputedExampleMatchesEveryDimension()
    {
        var v = LearnedFeatureVector.Build(HandSnapshot());
        Assert.Equal(LearnedFeatureVector.FeatureCount, v.Length);

        // 资源 0–21
        AssertDim(v, 0, 0.5f);          // SV 50/100
        AssertDim(v, 1, 0.4f);          // Repertoire 2/5
        AssertDim(v, 2, 1f / 3f);       // Coda 1/3
        AssertDim(v, 3, 0f);            // songEnum0
        AssertDim(v, 4, 0f);            // songEnum1
        AssertDim(v, 5, 1f);            // songEnum2 = 军神
        AssertDim(v, 6, 0f);            // songEnum3
        AssertDim(v, 7, 0.5f);          // 歌剩余 22500/45000
        AssertDim(v, 8, 2f / 3f);       // 放血 2/3 层
        AssertDim(v, 9, 0.5f);          // 放血满层 30000/60000
        AssertDim(v, 10, 0f);           // 烈毒咬 MaxCharges=0
        AssertDim(v, 11, 0f);
        AssertDim(v, 12, 0f);           // 心神风 MaxCharges=0
        AssertDim(v, 13, 0f);
        AssertDim(v, 14, 0.5f);         // 距窗起 10000/20000
        AssertDim(v, 15, 1f);           // 距窗止 30000/20000 = 1.5 截断到 1
        AssertDim(v, 16, 0.5f);         // 窗内 4/8 GCD
        AssertDim(v, 17, 0.5f);         // 距下一 GCD 1250/2500
        AssertDim(v, 18, 0.4f);         // SV 溢出比 4，/10
        AssertDim(v, 19, 0.05f);        // Repertoire 溢出比 0.5，/10
        AssertDim(v, 20, 1f);           // Repertoire 5000 < 距窗 10000：窗前溢出
        AssertDim(v, 21, 0f);           // SV 40000 不早于窗口

        // 烈毒咬 22–30
        AssertDim(v, 22, 2f / 3f);      // 剩余 30000/45000
        AssertDim(v, 23, 10f / 15f);    // 有效跳数 10（存活 +∞）/15
        AssertDim(v, 24, 5f / 15f);     // 续满增量 (45000-30000)/3000 = 5，/15
        AssertDim(v, 25, 0.246711f);    // M_now/1.216 = 1.2/1.216 = 0.98684，/4
        AssertDim(v, 26, 0.246667f);    // M_now/M*，M* = 3(15+10·0)/37 = 1.216216，/4
        AssertDim(v, 27, 0.25f);        // M_old 1.0 /4
        AssertDim(v, 28, 0.444444f);    // (30000-10000)/45000
        AssertDim(v, 29, 0f);           // 30000 不早于下一 GCD 1250 过期
        AssertDim(v, 30, 1f);           // 在场

        // 狂风蚀箭 31–39（不在场）
        AssertDim(v, 31, 0f);
        AssertDim(v, 32, 0f);           // 有效跳数 0
        AssertDim(v, 33, 1f);           // 续满增量 45000/3000=15，/15
        AssertDim(v, 34, 0.246711f);    // M_now/1.216
        AssertDim(v, 35, 0.246667f);    // M_now/M*，ticks=0 → M*=45/37
        AssertDim(v, 36, 0.25f);
        AssertDim(v, 37, -0.222222f);   // (0-10000)/45000 截断于 [-1,1] 内
        AssertDim(v, 38, 0f);
        AssertDim(v, 39, 0f);           // 不在场

        // 时间轴 / 目标 / 队友 40–47
        AssertDim(v, 40, 0.025f);       // permitUntil-now = 3000 / 120000
        AssertDim(v, 41, 0.5f);         // 下一 Forbidden 距 60000 / 120000
        AssertDim(v, 42, 0.5f);         // 战斗结束 300000 / 600000
        AssertDim(v, 43, 1f);           // 已知
        AssertDim(v, 44, 1f);           // 可选中
        AssertDim(v, 45, 1f);           // 存活 +∞ 饱和
        AssertDim(v, 46, 1f);           // 队友窗在场
        AssertDim(v, 47, 0.5f);         // 相位 60000 / 120000

        // 未读指示 48–54：手算例的烈毒咬 / 心神风 MaxCharges=0（读不出），其余输入均已读出。
        AssertDim(v, 48, 0f);           // 放血 MaxCharges=3，已读
        AssertDim(v, 49, 1f);           // 烈毒咬 MaxCharges=0，读不出 → 10 维已写 0
        AssertDim(v, 50, 1f);           // 心神风 MaxCharges=0，读不出 → 12 维已写 0
        AssertDim(v, 51, 0f);           // SV 溢出 40000 已读
        AssertDim(v, 52, 0f);           // Repertoire 溢出 5000 已读
        AssertDim(v, 53, 0f);           // 烈毒咬在场且快照 1.0 已读
        AssertDim(v, 54, 0f);           // 狂风蚀箭不在场（快照 1.0 已读）
    }

    // ── (f) 未读指示：读不出的输入数值维写 0 且指示为 1；已读（含真实 0）指示为 0 ─────────

    [Fact]
    public void UnreadInputsWriteZeroAndRaiseTheirIndicatorDimension()
    {
        var snapshot = HandSnapshot() with
        {
            BloodletterCharge = new LearnedChargeReading(-1, -1, double.NaN),
            SoulVoiceOverflowMs = double.NaN,
            RepertoireOverflowMs = double.NaN,
            CausticBiteDot = new LearnedDotReading(RemainingMs: 30_000d, SnapshotMultiplier: double.NaN),
            StormbiteDot = new LearnedDotReading(RemainingMs: 10_000d, SnapshotMultiplier: double.NaN),
        };
        var v = LearnedFeatureVector.Build(snapshot);

        // 放血未读：充能两维写 0，指示 48 = 1。
        AssertDim(v, 48, 1f);
        AssertDim(v, 8, 0f);
        AssertDim(v, 9, 0f);
        // SV / Repertoire 溢出未读：比值与"窗前溢出"写 0，指示 51 / 52 = 1。
        AssertDim(v, 51, 1f);
        AssertDim(v, 18, 0f);
        AssertDim(v, 21, 0f);
        AssertDim(v, 52, 1f);
        AssertDim(v, 19, 0f);
        AssertDim(v, 20, 0f);
        // 烈毒咬在场且快照未读：+4、+5（26、27）写 0，指示 53 = 1；剩余 / 跳数 / 续满增量等已读维保持。
        AssertDim(v, 53, 1f);
        AssertDim(v, 26, 0f);
        AssertDim(v, 27, 0f);
        AssertDim(v, 22, 2f / 3f);
        AssertDim(v, 23, 10f / 15f);
        // 狂风蚀箭在场（剩余 10000）且快照未读：+4、+5（35、36）写 0，指示 54 = 1；剩余与有效跳数（3 跳）仍写出。
        AssertDim(v, 54, 1f);
        AssertDim(v, 35, 0f);
        AssertDim(v, 36, 0f);
        AssertDim(v, 31, 10_000f / 45_000f);
        AssertDim(v, 32, 3f / 15f);
    }

    [Fact]
    public void FullyReadInputsLeaveEveryIndicatorDimensionAtZero()
    {
        // 所有输入组都读出（含真实 0 的充能 / 溢出）：48–54 全为 0。
        var snapshot = HandSnapshot() with
        {
            CausticBiteCharge = new LearnedChargeReading(1, 1, 0d),
            MindWindCharge = new LearnedChargeReading(0, 2, 45_000d),
            SoulVoice = 100,
            Repertoire = 5,
        };
        var v = LearnedFeatureVector.Build(snapshot);
        for (var index = 48; index <= 54; index++)
            AssertDim(v, index, 0f);
        // 真实 0 与读不出区分：心神风 0/2 已读，充能层数维为 0 但指示为 0；满层倒计时 45000/60000 = 0.75。
        AssertDim(v, 12, 0f);
        AssertDim(v, 13, 0.75f);
    }

    [Fact]
    public void FillAndBuildAgree()
    {
        var snapshot = HandSnapshot();
        var fromBuild = LearnedFeatureVector.Build(snapshot);
        var buffer = new float[LearnedFeatureVector.FeatureCount];
        LearnedFeatureVector.Fill(snapshot, buffer);
        Assert.Equal(fromBuild, buffer);
    }

    // ── (b) 确定性：同输入两次逐位相等 ─────────────────────────────────────────

    [Fact]
    public void SameInputTwiceIsBitwiseIdentical()
    {
        var snapshot = HandSnapshot(distStart: -3_333.3d, distEnd: 7_777.7d, alive: 12_345.6d);
        var first = LearnedFeatureVector.Build(snapshot);
        var second = LearnedFeatureVector.Build(snapshot);
        Assert.Equal(first.Length, second.Length);
        for (var i = 0; i < first.Length; i++)
            Assert.Equal(BitConverter.SingleToInt32Bits(first[i]), BitConverter.SingleToInt32Bits(second[i]));
    }

    // ── (c) 长度 == FeatureCount ──────────────────────────────────────────────

    [Fact]
    public void LengthEqualsFeatureCountAndNamesAgree()
    {
        Assert.Equal(55, LearnedFeatureVector.FeatureCount);
        Assert.Equal(LearnedFeatureVector.FeatureCount, LearnedFeatureVector.Build(HandSnapshot()).Length);
        Assert.Equal(LearnedFeatureVector.FeatureCount, LearnedFeatureVector.FeatureNames.Count);
        Assert.Throws<ArgumentException>(() =>
            LearnedFeatureVector.Fill(HandSnapshot(), new float[LearnedFeatureVector.FeatureCount - 1]));
    }

    // ── (d) 不含 boss / rank / player / dataId ───────────────────────────────
    //
    // 断言方式：① 快照类型的每个公开属性名、② FeatureNames 的每一项，都不含禁词（不区分大小写的子串）。
    // 这两份清单与 FeatureCount 对照：属性名清单长度与 FeatureNames 一致不作要求（快照是输入，特征是输出），
    // 但两者都必须不含禁词，且 FeatureNames.Count == FeatureCount。

    private static readonly string[] Forbidden = ["boss", "rank", "player", "dataid", "data_id", "parse"];

    [Fact]
    public void SnapshotPropertiesAndFeatureNamesContainNoIdentityFields()
    {
        var properties = typeof(LearnedDecisionSnapshot).GetProperties().Select(p => p.Name).ToArray();
        Assert.NotEmpty(properties);
        foreach (var name in properties)
            AssertNoForbiddenWord(name);
        foreach (var name in LearnedFeatureVector.FeatureNames)
            AssertNoForbiddenWord(name);
    }

    private static void AssertNoForbiddenWord(string name)
    {
        foreach (var word in Forbidden)
            Assert.DoesNotContain(word, name, StringComparison.OrdinalIgnoreCase);
    }

    // ── (e) 边界 ──────────────────────────────────────────────────────────────

    [Fact]
    public void InfiniteWindowDistancesSaturateTheSignedWindowFeature()
    {
        var before = LearnedFeatureVector.Build(HandSnapshot(distStart: double.NegativeInfinity, distEnd: double.NegativeInfinity));
        Assert.Equal(-1f, before[14]);
        Assert.Equal(-1f, before[15]);

        var after = LearnedFeatureVector.Build(HandSnapshot(distStart: double.PositiveInfinity, distEnd: double.PositiveInfinity));
        Assert.Equal(1f, after[14]);
        Assert.Equal(1f, after[15]);
        // 距窗 +∞：溢出比为 0（溢出 / 无穷窗口）。
        Assert.Equal(0f, after[18]);
        Assert.Equal(0f, after[19]);
    }

    [Fact]
    public void ZeroRemainingMeansAbsentDot()
    {
        var v = LearnedFeatureVector.Build(HandSnapshot());
        // 狂风蚀箭 remaining = 0：remaining 维、有效跳数、present 为 0；续满增量饱和为 1。
        AssertDim(v, 31, 0f);
        AssertDim(v, 32, 0f);
        AssertDim(v, 39, 0f);
        AssertDim(v, 33, 1f);
    }

    [Fact]
    public void EffectiveTicksTakesAliveWhenAliveIsShorterThanRemaining()
    {
        // 烈毒咬剩余 30000、存活 10000：有效跳数取存活，floor(10000/3000)=3，/15 = 0.2。
        var v = LearnedFeatureVector.Build(HandSnapshot(alive: 10_000d));
        AssertDim(v, 23, 3f / 15f);
        Assert.Equal(3, LearnedDotFeatures.EffectiveTicks(45_000, 10_000));
    }

    [Fact]
    public void UnselectableTargetGivesZeroEffectiveTicks()
    {
        var snapshot = HandSnapshot() with { TargetSelectable = false, TargetAliveMs = double.PositiveInfinity };
        var v = LearnedFeatureVector.Build(snapshot);
        AssertDim(v, 23, 0f);   // 不可选中：有效跳数 0
        AssertDim(v, 45, 1f);   // 存活字段仍按读数写出（饱和）
    }

    // ── helpers ───────────────────────────────────────────────────────────────
    //
    // 注：(f) 的未读指示用例与 SnapshotReaderTests 的端到端用例共同钉住 48–54 的语义。

    private static void AssertDim(float[] v, int index, float expected) =>
        Assert.True(
            Math.Abs(v[index] - expected) < 1e-4f,
            $"dim {index} ({LearnedFeatureVector.FeatureNames[index]}): expected {expected}, actual {v[index]}");
}
