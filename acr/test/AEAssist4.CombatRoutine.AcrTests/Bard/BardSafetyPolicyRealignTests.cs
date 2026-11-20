using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 安全层对「病态错相」的整对重铺。真机日志 Log-2026111109.log 里两条 DoT 相差约 9.6 秒
/// （stormbite@19243 / caustic-bite@28869），之后每逢续期都在单补较短那条：单补把相位差
/// 从 d 推到 45000−d，两个值都进不了合并窗，于是伶牙俐齿整场交不出来。这里把「相位差
/// 超过两个合并带、且较长那条还没攒到半条存量」钉成一次性重铺——顶掉较长那条约 12 秒
/// 存量，换后续同相、快照能刷新、每周期少一个 GCD。离线跑道的开场形状两条天然差一个
/// GCD，走不到这条分支，所以基线逐位不变。
/// </summary>
public sealed class BardSafetyPolicyRealignTests
{
    private const long SafetyMs = BardSafetyPolicy.DefaultIronJawsSafetyMs;

    // 三条增伤剩余都给 0，钉相位分支不成立；NowMs 取 90 秒（已过 PinPhaseAfterMs），
    // 于是返回的动作只由「较短那条快断 + 两条的相位差」决定。
    private static BardState Frame(int causticMs, int stormMs, long nowMs = 90_000, long buffsMs = 0) =>
        new(nowMs, nowMs, BardSong.None, 0, 0, 0, 0,
            causticMs, stormMs, buffsMs, buffsMs, buffsMs, 0,
            false, false, false, false, false, 0,
            1, 0f, 100, 100, 0, 2, true);

    /// <summary>真机 t=62648 的形状：stormbite 剩 1595ms、caustic-bite 剩 11221ms，相位差 9626ms。</summary>
    [Fact]
    public void AStuckPhaseLikeTheRealMachineLogRealignsWithIronJaws()
    {
        var state = Frame(causticMs: 11_221, stormMs: 1_595);
        Assert.True(BardSafetyPolicy.TryGetForcedRefresh(in state, SafetyMs, out var action));
        Assert.Equal(BardAction.IronJaws, action);
    }

    [Theory]
    // 真机两种朝向都要重铺（改造前分别交 Stormbite / CausticBite，都是单补）。
    [InlineData(11_221, 1_595, (int)BardAction.IronJaws)]
    [InlineData(3_000, 12_626, (int)BardAction.IronJaws)]
    // 历史红线：另一条还有 8 秒时不许动它，只补快断那条。
    [InlineData(1_000, 8_000, (int)BardAction.CausticBite)]
    // 既有 1-GCD 合并：相差 4 秒，合并。
    [InlineData(1_000, 5_000, (int)BardAction.IronJaws)]
    // 离线跑道的开场形状：相差 2.3 秒，本来就该合并（此改动对它 no-op）。
    [InlineData(2_300, 4_800, (int)BardAction.IronJaws)]
    // 护栏：较长那条已攒到 36 秒（近满存量），不许为对齐把它顶掉。
    [InlineData(3_000, 36_779, (int)BardAction.CausticBite)]
    public void ForcedRefreshUsesThePhaseGapAndStockGuard(int causticMs, int stormMs, int expected)
    {
        var state = Frame(causticMs, stormMs);
        Assert.True(BardSafetyPolicy.TryGetForcedRefresh(in state, SafetyMs, out var action));
        Assert.Equal((BardAction)expected, action);
    }

    /// <summary>窗**尾**的钉相位分支：三条增伤都还挂着但只差一个 GCD 槽就关窗时，整对重铺。</summary>
    [Fact]
    public void TheWindowTailStillForcesIronJaws()
    {
        var state = Frame(causticMs: 20_000, stormMs: 21_000, buffsMs: 2_000);
        Assert.True(BardSafetyPolicy.TryGetForcedRefresh(in state, SafetyMs, out var action));
        Assert.Equal(BardAction.IronJaws, action);
    }

    /// <summary>窗刚开时不再抢这一格：DoT 还有 20 秒，窗开刷新只会把增伤覆盖在本来就有增伤的时间上。</summary>
    [Fact]
    public void TheWindowOpeningDoesNotForceIronJaws()
    {
        var state = Frame(causticMs: 20_000, stormMs: 21_000, buffsMs: 19_000);
        Assert.False(BardSafetyPolicy.TryGetForcedRefresh(in state, SafetyMs, out _));
    }
}
