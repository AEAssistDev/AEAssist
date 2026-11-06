using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// W1：DoT 刷新的**纯函数**定价与玩家侧增伤倍率。
/// <para>
/// 这一组钉的是三件最容易悄悄写错的事：
/// </para>
/// <list type="number">
///   <item>倍率恒 1 时伶牙俐齿的等价威力必须还是 **100**（改造前"剩余 &gt; 8 秒只剩 100"的读数），
///         否则整个 DoT 估值的尺度就变了；</item>
///   <item>赚不赚只看**倍率比**：`M_old = 1` 时剩余跳数会被约掉，"更多跳数所以不能刷"这类说法不成立；</item>
///   <item>倍率本身按世界的技能表乘（猛者 1.15 / 光明神 2%/层 / 支援窗口 1.15 / 药水 1.10），夹在 [1, 2]。</item>
/// </list>
/// </summary>
public class BardDotValuationTests
{
    // 判定式的推导锚点：675 × (1 − M_old/M) > 120 ⇔ M/M_old > 675/555 ≈ 1.2162。
    // 675 = 45 × 15（双 DoT 单跳合计威力 × 满跳数）。
    [Fact]
    public void ThresholdComesFromTheDamageAlgebra()
    {
        Assert.Equal(675f / 555f, BardDotValuation.RefreshRatioThreshold, 3);
        Assert.Equal(1.216f, BardDotValuation.RefreshRatioThreshold);

        // 闭式判据：比值不过 1.216 不刷，过了才刷（这里与"倍率恒 1 = 100"是同一件事的两面）。
        Assert.False(BardDotValuation.ShouldRefresh(1f, 1f));
        Assert.False(BardDotValuation.ShouldRefresh(1.2f, 1f));
        Assert.True(BardDotValuation.ShouldRefresh(1.25f, 1f));
        Assert.True(BardDotValuation.ShouldRefresh(1.54f, 1f));
    }

    // 倍率恒 1：两条 DoT 都在也一样是 100。与改造前"有 DoT 且剩余 > 8 s 时伶牙俐齿 = 100"逐位相同。
    [Fact]
    public void EquivalentPotencyIsOneHundredWhenMultipliersAreFlat()
    {
        Assert.Equal(100f, BardDotValuation.RefreshEquivalentPotency(11, 11, 1f, 1f, 1f));
        Assert.Equal(100f, BardDotValuation.RefreshEquivalentPotency(15, 15, 1f, 1f, 1f));
        Assert.Equal(100f, BardDotValuation.RefreshEquivalentPotency(1, 1, 1f, 1f, 1f));
        // 两条都不在：按"重新铺"处理，不产生刷新收益（补它们的是烈毒咬箭/狂风蚀箭自己）。
        Assert.Equal(100f, BardDotValuation.RefreshEquivalentPotency(0, 0, 1.54f, 1f, 1f));
        Assert.Equal(0f, BardDotValuation.RefreshGainPotency(0, 0, 1.54f, 1f, 1f));
    }

    // 计划 §1 的对照表（n = 11，两条 DoT 都在、快照倍率相同）。**判方向，不判小数**：
    // 这张表的用途是"刷 vs 220 的爆发射击"，四舍五入差几度不改变结论。
    // 注：1.54/1.32 那一格计划表写 +6（226），按公式算实际是 +13.8（233.8）——表的算术有 ~8 的误差，
    // 公式（`RefreshGainPotency`）是唯一口径，所以这一行只钉方向。
    [Theory]
    [InlineData(1.00f, 1.00f, 220f, -1)] // 100：白刷
    [InlineData(1.25f, 1.00f, 220f, +1)] // 235
    [InlineData(1.54f, 1.00f, 220f, +1)] // 336.7
    [InlineData(1.54f, 1.32f, 220f, +1)] // 233.8
    [InlineData(1.54f, 1.54f, 220f, -1)] // 100：比值 1，刷了等于重拍同一份快照
    public void RefreshDirectionFollowsTheRatioTable(float mNow, float mOld, float filler, int direction)
    {
        var equivalent = BardDotValuation.RefreshEquivalentPotency(11, 11, mNow, mOld, mOld);
        if (direction > 0)
            Assert.True(equivalent > filler,
                $"({mNow}, {mOld}) must beat the {filler} filler, got {equivalent}");
        else
            Assert.True(equivalent < filler,
                $"({mNow}, {mOld}) must lose to the {filler} filler, got {equivalent}");
    }

    // 这张表里三个可以逐位复核的锚点（与计划 §1 的手算一致到 1 以内）。
    [Fact]
    public void EquivalentPotencyMatchesTheHandComputedAnchors()
    {
        Assert.Equal(100f, BardDotValuation.RefreshEquivalentPotency(11, 11, 1f, 1f, 1f));
        Assert.Equal(235f, BardDotValuation.RefreshEquivalentPotency(11, 11, 1.25f, 1f, 1f), 0);
        Assert.Equal(337f, BardDotValuation.RefreshEquivalentPotency(11, 11, 1.54f, 1f, 1f), 0);
    }

    // **本轮的核心性质**：`M_old = 1` 时结果与 n 无关。
    // 为什么：增量 = Σ 单跳 × [15M − n·M_old − (15 − n)] / M，代入 M_old = 1 后括号变成
    // `15M − n − 15 + n = 15(M − 1)`——n 被约掉了。所以"还剩 12 跳所以不该刷""跳数越多越赚"
    // 两种说法都不成立：满覆盖率下刷新只改这 15 跳按哪份倍率结算，不增加总跳数。
    [Fact]
    public void GainDoesNotDependOnTicksWhenTheOldMultiplierIsOne()
    {
        var first = BardDotValuation.RefreshGainPotency(1, 1, 1.54f, 1f, 1f);
        for (var ticks = 1; ticks <= BardDotValuation.DotFullTicks; ticks++)
        {
            Assert.Equal(first, BardDotValuation.RefreshGainPotency(ticks, ticks, 1.54f, 1f, 1f), 3);
            Assert.Equal(675f * (1f - (1f / 1.54f)), first, 2);
        }
    }

    // 逐条 DoT 用**各自**的单跳威力（烈毒咬箭 20 / 狂风蚀箭 25）：两条都在的增量 = 两条单独的增量之和，
    // 而只有烈毒咬箭在时只值它的 20/45。这是"某条 DoT 不在时按重新铺处理"的算术表达。
    [Fact]
    public void EachDotIsPricedWithItsOwnTickPotency()
    {
        var causticOnly = BardDotValuation.RefreshGainPotency(11, 0, 1.54f, 1f, 1f);
        var stormOnly = BardDotValuation.RefreshGainPotency(0, 11, 1.54f, 1f, 1f);
        var both = BardDotValuation.RefreshGainPotency(11, 11, 1.54f, 1f, 1f);
        Assert.Equal(both, causticOnly + stormOnly, 3);
        Assert.Equal(20f / 45f, causticOnly / both, 4);
        Assert.Equal(25f / 45f, stormOnly / both, 4);
    }

    // 倍率变低（刷新会丢掉一个更值钱的快照）时增量不为负：这一发只是"白刷"，不是负收益。
    // 夹取在 `RefreshGainPotency` 内部完成（`Math.Max(0f, …)`），也不让动作的 `Potency` 变成负数。
    [Fact]
    public void GainIsNeverNegative()
    {
        Assert.Equal(0f, BardDotValuation.RefreshGainPotency(15, 15, 1f, 1.54f, 1.54f));
        Assert.Equal(100f, BardDotValuation.RefreshEquivalentPotency(15, 15, 1f, 1.54f, 1.54f));
    }

    // TicksLeft：满覆盖 45 000 ms / 15 跳，按 3 000 ms **向上取整**，夹到 0..15。
    [Theory]
    [InlineData(-1L, 0)]
    [InlineData(0L, 0)]
    [InlineData(1L, 1)]        // 剩 1 ms 也还有一跳要结算
    [InlineData(2_999L, 1)]
    [InlineData(3_000L, 1)]    // 边界：正好一跳
    [InlineData(3_001L, 2)]
    [InlineData(6_000L, 2)]
    [InlineData(45_000L, 15)]  // 满覆盖
    [InlineData(45_001L, 15)]  // 重拍当帧可能略多于 45 秒的读数
    [InlineData(90_000L, 15)]
    public void TicksLeftRoundsUpAndClamps(long remainingMs, int expected) =>
        Assert.Equal(expected, BardDotValuation.TicksLeft(remainingMs));

    // 玩家侧增伤倍率：猛者 1.15（`SimulatedActionSpec.BardDamageModifiers` 的 125）、
    // 光明神 2%/层（2964）、队友支援窗口 1.15（`SimulatedPartySpec.SupportFactor`）、药水 1.10（状态 49）。
    [Fact]
    public void CurrentMultiplierStacksTheWorldTable()
    {
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(State()));

        Assert.Equal(1.15f, BardDamageModel.CurrentMultiplier(State(ragingMs: 20_000)), 4);
        Assert.Equal(1.15f, BardDamageModel.CurrentMultiplier(State(party: true)), 4);
        Assert.Equal(1.10f, BardDamageModel.CurrentMultiplier(State(potion: true)), 4);

        // 光明神：层数 = 尾声种类数，每层 +2%（状态不在时不乘，层数为 0 也不乘）。
        Assert.Equal(1.02f, BardDamageModel.CurrentMultiplier(State(radiantMs: 20_000, radiantStacks: 1)), 4);
        Assert.Equal(1.06f, BardDamageModel.CurrentMultiplier(State(radiantMs: 20_000, radiantStacks: 3)), 4);
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(State(radiantMs: 20_000, radiantStacks: 0)));
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(State(radiantMs: 0, radiantStacks: 3)));

        // 叠乘：猛者 ×1.15 × 支援 ×1.15 × 光明神 3 层 ×1.06 = 1.40185（= 计划 §1 的 1.402）。
        var stacked = BardDamageModel.CurrentMultiplier(
            State(ragingMs: 20_000, radiantMs: 20_000, radiantStacks: 3, party: true));
        Assert.Equal(1.40185f, stacked, 4);

        // 再叠药水 = 1.542（= 计划 §1 的满窗读数）。
        var potted = BardDamageModel.CurrentMultiplier(
            State(ragingMs: 20_000, radiantMs: 20_000, radiantStacks: 3, party: true, potion: true));
        Assert.Equal(1.542f, potted, 3);
    }

    // 夹取：叠过头也不许无界放大。今天的技能表最高 1.542，2.0 只是兜"以后又加了一条 buff"。
    [Fact]
    public void CurrentMultiplierIsClampedToTwo()
    {
        // 用 60 层把乘积顶到 1.15 × (1 + 1.20) × 1.15 × 1.10 ≈ 3.2，再夹到 2.0。
        var state = State(ragingMs: 20_000, radiantMs: 20_000, radiantStacks: 60, party: true, potion: true);
        Assert.Equal(2f, BardDamageModel.CurrentMultiplier(in state));
    }

    // ── 脚手架 ──────────────────────────────────────────────────────

    // `default(BardState)` 的零值不走属性初始化器（结构体），所以这里显式给关心的几维；
    // 两条 DoT 的快照倍率不参与 `CurrentMultiplier`。
    private static BardState State(
        long ragingMs = 0,
        long radiantMs = 0,
        int radiantStacks = 0,
        bool party = false,
        bool potion = false) =>
        default(BardState) with
        {
            RagingRemainingMs = ragingMs,
            RadiantFinaleRemainingMs = radiantMs,
            RadiantFinaleStacks = radiantStacks,
            PartyBuffActive = party,
            HasPotionBuff = potion,
        };
}

