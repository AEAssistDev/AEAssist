using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 固定团队模板（<c>docs/contracts/planner-v1.md</c> "固定团队模板"）：基线数值冻结，
/// 内容改了哈希必须跟着变，哈希对不上就拒绝使用。
///
/// <para>
/// 冻结的基线是三条：**120 秒循环**、**玩家伤害 ×1.15 落在 <c>[5 s, 25 s)</c>**、
/// **团队 DPS = DpsRatio × ReferencePlayerDps**。它们是"输入数据"而不是"现场估出来的事实"，
/// 所以必须有一个能证明"你用的是哪一份"的哈希。
/// </para>
/// </summary>
public sealed class PlanPartyProfileTests
{
    /// <summary>基线数值与契约逐项一致。</summary>
    [Fact]
    public void BaselineMatchesFrozenContractValues()
    {
        var profile = PlanPartyProfile.Baseline;

        Assert.Equal(120_000, profile.CycleMs);
        Assert.Equal(120_000, PlanPartyProfile.BaselineCycleMs);
        Assert.Equal(5_000, profile.SupportStartMs);
        Assert.Equal(25_000, profile.SupportEndMs);
        Assert.Equal(1.15f, profile.PlayerDamageFactor);
        Assert.Equal(3f, profile.DpsRatio);
        Assert.Equal(210f, profile.ReferencePlayerDps);
    }

    /// <summary>团队 DPS 就是 DpsRatio × ReferencePlayerDps（不额外乘支援系数）。</summary>
    [Fact]
    public void PartyDpsIsRatioTimesReference()
    {
        Assert.Equal(630f, PlanPartyProfile.Baseline.PartyDps, 3);

        var custom = PlanPartyProfile.Create(2, dpsRatio: 2.5f, referencePlayerDps: 200f);
        Assert.Equal(500f, custom.PartyDps, 3);
    }

    /// <summary>支援窗口是半开的：<c>[5 s, 25 s)</c> 里 25 s 那一刻**不在**窗口内。</summary>
    [Fact]
    public void SupportWindowIsHalfOpen()
    {
        var profile = PlanPartyProfile.Baseline;

        Assert.False(profile.IsInSupportWindow(4_999));
        Assert.True(profile.IsInSupportWindow(5_000));
        Assert.True(profile.IsInSupportWindow(24_999));
        Assert.False(profile.IsInSupportWindow(25_000));
    }

    /// <summary>支援窗口按 120 秒循环展开：第二个循环里也有自己的一份。</summary>
    [Fact]
    public void SupportWindowRepeatsEveryCycle()
    {
        var profile = PlanPartyProfile.Baseline;

        Assert.True(profile.IsInSupportWindow(5_000));
        Assert.True(profile.IsInSupportWindow(125_000));
        // 30 000 在第一个循环里已过窗口终点（25 000），在第二个循环里也还没到起点。
        Assert.False(profile.IsInSupportWindow(30_000));
        Assert.False(profile.IsInSupportWindow(150_000));
        Assert.True(profile.IsInSupportWindow(130_000));
        Assert.Equal(1, profile.CycleIndexAt(125_000));
        Assert.Equal(0, profile.CycleIndexAt(119_999));
    }

    /// <summary>伤害系数：窗口内 1.15、窗口外 1。</summary>
    [Fact]
    public void PlayerDamageFactorAppliesOnlyInsideWindow()
    {
        var profile = PlanPartyProfile.Baseline;

        Assert.Equal(1.15f, profile.PlayerDamageFactorAt(10_000));
        Assert.Equal(1f, profile.PlayerDamageFactorAt(30_000));
        Assert.Equal(1.15f, profile.PlayerDamageFactorAt(130_000));
    }

    /// <summary>负时刻不在任何窗口里（不是"回绕到上一个循环"）。</summary>
    [Fact]
    public void NegativeInstantIsOutsideEveryWindow()
    {
        Assert.False(PlanPartyProfile.Baseline.IsInSupportWindow(-1));
        Assert.Equal(1f, PlanPartyProfile.Baseline.PlayerDamageFactorAt(-1));
    }

    /// <summary>哈希与内容一致，校验通过；内容变了哈希也变。</summary>
    [Fact]
    public void HashIsDerivedFromContent()
    {
        var baseline = PlanPartyProfile.Baseline;
        baseline.ValidateHash();
        Assert.Equal(64, baseline.Hash.Length);

        var changed = PlanPartyProfile.Create(2, dpsRatio: 3f, referencePlayerDps: 210f);
        Assert.NotEqual(baseline.Hash, changed.Hash);
        changed.ValidateHash();
    }

    /// <summary>同一个内容两次构造给出同一个哈希（哈希是内容函数，不是随机量）。</summary>
    [Fact]
    public void SameContentYieldsSameHash()
    {
        var first = PlanPartyProfile.Create(4, 3f, 210f);
        var second = PlanPartyProfile.Create(4, 3f, 210f);
        Assert.Equal(first.Hash, second.Hash);
        Assert.Equal(first.ToCanonicalString(), second.ToCanonicalString());
    }

    /// <summary>参数不合法时拒绝构造：不接受"team dps 为 0"这类会让下游除零或静默失真的输入。</summary>
    [Fact]
    public void InvalidParametersAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanPartyProfile.Create(1, 0f, 210f));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanPartyProfile.Create(1, 3f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanPartyProfile.Create(1, float.NaN, 210f));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanPartyProfile.Create(1, 3f, 210f, cycleMs: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanPartyProfile.Create(1, 3f, 210f, supportEndMs: 4_000, supportStartMs: 5_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanPartyProfile.Create(1, 3f, 210f, supportEndMs: 130_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanPartyProfile.Create(-1, 3f, 210f));
    }
}
