using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.BardAI.Trainer.Analysis;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 纯事实优先级表：每槽折算率、条件档、refreshOnly 与依赖链都必须从声明复算，不抄死表。
/// 期望值来自 facts / `BardActionTable` 的声明（280/2.5s = 112、220/2.5s = 88 等）。
/// </summary>
public sealed class PriorityFactsTests
{
    private static readonly ActionEffectModel Model = ActionEffectModel.Build();

    private static PriorityFactsRow Row(string key)
    {
        var row = PriorityFactsTable.Build(Model).Single(row => row.Key == key);
        return row;
    }

    [Fact]
    public void RefulgentArrowRecastRateIs112PerSecond()
    {
        var row = Row("refulgent-arrow");
        Assert.Equal(280d, row.BasePotency);
        Assert.Equal(112d, row.RecastRate, 6);
        // 辉煌箭本身有 proc 前提（3861/128），所以折算率不冒充可达速率。
        Assert.Equal("resource-gated", row.RateBasis);
    }

    [Fact]
    public void BurstShotRecastRateIs88PerSecond()
    {
        var row = Row("burst-shot");
        Assert.Equal(88d, row.RecastRate, 6);
    }

    [Fact]
    public void ResourceGatedActionsAreFlagged()
    {
        Assert.Equal("resource-gated", Row("pitch-perfect").RateBasis);
        Assert.Equal("resource-gated", Row("apex-arrow").RateBasis);
        Assert.Equal("recast-bound", Row("caustic-bite").RateBasis);
    }

    [Fact]
    public void IronJawsOnlyRefreshesTheExistingDots()
    {
        var row = Row("iron-jaws");
        Assert.Equal(0d, row.DotNewPotency);
        Assert.Equal(675d, row.DotRefreshOnlyPotency, 6);
        Assert.Equal(100d, row.ApplicationPotency, 6);
        Assert.Contains("refresh-only", row.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void CausticBiteBuysItsOwnDotTicks()
    {
        var row = Row("caustic-bite");
        Assert.Equal(300d, row.DotNewPotency, 6);
        Assert.Equal(0d, row.DotRefreshOnlyPotency);
        Assert.Equal(450d, row.ApplicationPotency, 6);
    }

    [Fact]
    public void MissingFactsRowFailsLoudly()
    {
        var def = new BardActionDef(
            BardAction.BurstShot,
            new ActionCatalogKey("synthetic-missing"),
            999_999u,
            ActionKind.Gcd,
            ActionTargetCompatibility.Hostile,
            2_500f,
            1,
            100f,
            BardActionTag.Gcd);

        var error = Assert.Throws<InvalidDataException>(() => ActionEffectModel.Build([def]));
        Assert.Contains("facts has no action row", error.Message, StringComparison.Ordinal);
    }

}
