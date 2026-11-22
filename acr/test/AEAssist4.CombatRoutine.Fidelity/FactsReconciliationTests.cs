
using AEAssist4.JobPack.Bard;
using AEAssist4.JobPack.Machinist;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>两个包暴露的 <c>FactsHash</c> 与各自事实内容算出来的一致。</summary>
public sealed class FactsReconciliationTests
{
    /// <summary>
    /// 两个包对宿主暴露的 <c>FactsHash</c> 必须非空，且等于各自事实内容算出来的那个值。
    ///
    /// <para>
    /// 诗人是生成物：包的常量直接读 <see cref="GeneratedFacts.FactsHash"/>。
    /// 机工没有生成物，事实是手写的 <see cref="MachinistJobFacts"/>：hash 由那份字面量自己算，
    /// 常量与算法若分叉（比如改了数值忘了更新常量）这条就红。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryJobPackExposesAFactsHashMatchingItsOwnFacts()
    {
        var bard = new BardJobPack();
        Assert.Equal(GeneratedFacts.FactsHash, bard.FactsHash);
        Assert.Equal(BardJobPack.FactsHashValue, bard.FactsHash);

        var machinist = new MachinistJobPack();
        Assert.False(string.IsNullOrWhiteSpace(machinist.FactsHash));
        Assert.Equal(MachinistJobFacts.FactsHash, machinist.FactsHash);
        Assert.Equal(MachinistJobFacts.ComputeFactsHash(), machinist.FactsHash);
    }
}

