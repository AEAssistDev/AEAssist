
using AEAssist4.JobPack.Bard;
using AEAssist4.JobPack.Machinist;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>两个包暴露的 <c>FactsHash</c> 与各自事实内容算出来的一致。</summary>
public sealed class FactsReconciliationTests
{
    /// <summary>两个包暴露的 <c>FactsHash</c> 必须等于各自事实内容算出来的值；常量与算法分叉这条就红。</summary>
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
