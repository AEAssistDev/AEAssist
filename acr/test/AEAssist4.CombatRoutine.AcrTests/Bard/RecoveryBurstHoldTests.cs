using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 复活后要不要把没交的开关保持到下一窗：判据是"补交能叠多久 vs 会漂多久"这三个数字的比较。
// 三个采样点取自 design §6 的表：窗内剩 15 秒（补交）、窗内剩 3 秒（保持）、窗前 10 秒（保持/防御分支）。
public sealed class RecoveryBurstHoldTests
{
    private const long WindowStartMs = 3_200;
    private const long WindowEndMs = WindowStartMs + 20_000; // 团辅窗 20 秒
    private const long ReleaseAtMs = WindowStartMs + 120_000; // 下一窗起点
    private const long JustOpenedWindowMs = 5_000;
    private const long RecoveryBudgetMs = 120_000;

    [Fact]
    public void WindowStillOpenWithMoreBehindThanAheadReleasesImmediately()
    {
        // 复活在 12 秒：窗还剩 11.2 秒、已经漂掉 8.8 秒 ⇒ 补交拿回来的更多，立刻补交。
        Assert.False(Hold(nowMs: 12_000));
    }

    [Fact]
    public void WindowStillOpenWithLessAheadThanBehindHoldsUntilTheNextWindow()
    {
        // 复活在 18 秒：窗只剩 5.2 秒、已经漂掉 14.8 秒 ⇒ 补上去盖不住什么，保持到下一窗。
        Assert.True(Hold(nowMs: 18_000));
    }

    [Fact]
    public void NextWindowWithinTheLookaheadReleasesImmediately()
    {
        // 窗已关、下一窗 3.2 秒就到：补交仍能盖住它，不必空等（防御分支，现矩阵不可达）。
        Assert.False(Hold(nowMs: 120_000));
    }

    [Fact]
    public void NextWindowFarAwayKeepsHolding()
    {
        // 窗已关、下一窗还有 63.2 秒，且在恢复预算内 ⇒ 保持。
        Assert.True(Hold(nowMs: 60_000));
    }

    [Fact]
    public void HoldingWouldOverrunTheRecoveryBudgetSoItReleases()
    {
        // 保持到下一窗要 125 秒，超过 120 秒预算 ⇒ 放弃这一窗，立刻补交。
        Assert.False(
            BardRecoveryBurstHold.ShouldHold(
                BardBurstPhase.BurstJustOpened,
                windowStartMs: 1_000,
                windowEndMs: 21_000,
                releaseAtMs: 130_000,
                nowMs: 5_000,
                JustOpenedWindowMs,
                RecoveryBudgetMs));
    }

    [Fact]
    public void OtherPhasesNeverArmTheHold()
    {
        Assert.False(Hold(nowMs: 18_000, phase: BardBurstPhase.BurstPassed));
        Assert.False(Hold(nowMs: 18_000, phase: BardBurstPhase.BurstNotYet));
    }

    [Fact]
    public void UnknownWindowFallsBackToTheNextWindowDistance()
    {
        // 策略没记下窗起点（`NeverMs`）：只剩"下一窗还有多远"这一条判据。
        Assert.True(
            BardRecoveryBurstHold.ShouldHold(
                BardBurstPhase.BurstJustOpened,
                BardRecoveryBurstHold.NeverMs,
                BardRecoveryBurstHold.NeverMs,
                releaseAtMs: 60_000,
                nowMs: 10_000,
                JustOpenedWindowMs,
                RecoveryBudgetMs));
    }

    private static bool Hold(long nowMs, BardBurstPhase phase = BardBurstPhase.BurstJustOpened) =>
        BardRecoveryBurstHold.ShouldHold(
            phase,
            WindowStartMs,
            WindowEndMs,
            ReleaseAtMs,
            nowMs,
            JustOpenedWindowMs,
            RecoveryBudgetMs);
}
