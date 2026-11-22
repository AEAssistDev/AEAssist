using AEAssist.ACR.BardAI.Runtime;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 终章判据（T3）：恢复期这一发 Radiant Finale 交不交。判据是纯比较（倍率 × 覆盖秒数），
// 所以这里直接摆数字，且只钉三档结论与两条边界——数值细节由 `CastGain`/`WaitGain` 自己表达。
public class RecoveryCodaTests
{
    // 一格典型的恢复格：复活在 55 秒、当前团辅窗到 125 秒（还剩 70 秒，远超 RF 的 30 秒），
    // 下一窗就在本窗结束处（70 秒后，仍在 120 秒恢复预算内——否则判据会先判"等不到，交"）。
    private const long NowMs = 55_000;
    private const long WindowEndMs = 125_000;
    private const long NextWindowStartMs = 125_000;
    private const long BudgetMs = 120_000;

    [Fact]
    public void ZeroLayersHoldsBecauseTheMultiplierIsClampedToOneLayer()
    {
        // 复活把尾声清成 0 层：这一发倍率与 1 层同为 1.02，交出去等于白丢 110 秒复唱。
        Assert.True(BardRecoveryCoda.ShouldHold(0, NowMs, WindowEndMs, NextWindowStartMs, BudgetMs));
        Assert.Equal(BardRecoveryCoda.Bonus(1), BardRecoveryCoda.Bonus(0), 12);
    }

    [Fact]
    public void OneAndTwoLayersHoldBecauseTheRemainingWindowCannotBuyTheFullTier()
    {
        // 1 层：30 秒 × 0.02 = 600 < 1800（下一窗满层的加权覆盖）。
        // 2 层：30 秒 × 0.04 = 1200 < 1800。两档都等。
        Assert.True(BardRecoveryCoda.ShouldHold(1, NowMs, WindowEndMs, NextWindowStartMs, BudgetMs));
        Assert.True(BardRecoveryCoda.ShouldHold(2, NowMs, WindowEndMs, NextWindowStartMs, BudgetMs));
        Assert.True(BardRecoveryCoda.CastGain(2, NowMs, WindowEndMs) < BardRecoveryCoda.WaitGain);
    }

    [Fact]
    public void ThreeLayersCastsImmediately()
    {
        // 满层：倍率到顶，等下去只是把这一发挪晚。
        Assert.False(BardRecoveryCoda.ShouldHold(3, NowMs, WindowEndMs, NextWindowStartMs, BudgetMs));
        Assert.Equal(BardRecoveryCoda.CastGain(3, NowMs, WindowEndMs), BardRecoveryCoda.WaitGain, 9);
    }

    [Fact]
    public void NextWindowOutsideTheBudgetReleasesTheHold()
    {
        // 下一窗在 60 秒之外、而恢复预算只剩 30 秒：等到那时恢复期已经结束了，这一发只能现在交。
        Assert.False(BardRecoveryCoda.ShouldHold(2, NowMs, WindowEndMs, NowMs + 200_000, 30_000));
    }

    [Fact]
    public void WindowAlreadyClosedMeansZeroCoverageSoHoldForTheNextWindow()
    {
        // 团辅窗已经结束（窗终点 = 当帧）：这一发 30 秒全落在窗外，覆盖为 0，等。
        Assert.Equal(0d, BardRecoveryCoda.CastGain(3, NowMs, NowMs), 9);
        Assert.True(BardRecoveryCoda.ShouldHold(1, NowMs, NowMs, NextWindowStartMs, BudgetMs));
    }

    [Fact]
    public void BonusPerLayerMatchesTheDamageModifierTable()
    {
        // 与 `BardDamageModifiers.RadiantFinalePerCoda`（0.02）逐位相同；两者相等由这条钉住。
        Assert.Equal(0.02, BardRecoveryCoda.BonusPerCoda, 12);
        Assert.Equal(3, BardRecoveryCoda.CodaMax);
        Assert.Equal(1.06, 1d + BardRecoveryCoda.Bonus(3), 12);
    }
}
