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
    public void PitchPerfectTiersComeFromTheActionTable()
    {
        var effect = Model.Find("pitch-perfect");
        Assert.NotNull(effect);
        Assert.Contains(effect.Tiers, tier => tier.Potency == 360d && tier.Condition.Contains("3", StringComparison.Ordinal));
        Assert.Contains(effect.Tiers, tier => tier.Potency == 220d);
        Assert.Contains(effect.Tiers, tier => tier.Potency == 100d);
    }

    [Fact]
    public void ApexArrowLinearScalingReaches700AtFullSoulVoice()
    {
        var effect = Model.Find("apex-arrow");
        Assert.NotNull(effect);
        var tier = Assert.Single(effect.Tiers);
        Assert.Equal(700d, tier.Potency);
        Assert.Contains("20", tier.Condition, StringComparison.Ordinal);
    }

    [Fact]
    public void RadiantEncoreReaches1100AtThreeStacks()
    {
        var effect = Model.Find("radiant-encore");
        Assert.NotNull(effect);
        Assert.Contains(effect.Tiers, tier => tier.Potency == 1100d && tier.Condition.Contains("3863", StringComparison.Ordinal));
        Assert.Contains(effect.Tiers, tier => tier.Potency == 800d);
        Assert.Contains(effect.Tiers, tier => tier.Potency == 700d);
    }

    [Fact]
    public void BlastArrowIsEnabledByApexArrow()
    {
        var effect = Model.Find("blast-arrow");
        Assert.NotNull(effect);
        Assert.Contains("apex-arrow", effect.EnabledBy);
        Assert.Contains("2692", effect.Requirement, StringComparison.Ordinal);
        Assert.Contains(Model.Dependencies, edge => edge.From == "apex-arrow" && edge.To == "blast-arrow");
    }

    [Fact]
    public void ResonantArrowIsEnabledByBarrage()
    {
        var effect = Model.Find("resonant-arrow");
        Assert.NotNull(effect);
        Assert.Contains("barrage", effect.EnabledBy);
        Assert.Contains("3862", effect.Requirement, StringComparison.Ordinal);
    }

    [Fact]
    public void BarrageEnablesBothProcConsumers()
    {
        var barrage = Model.Find("barrage");
        Assert.NotNull(barrage);
        Assert.Contains("refulgent-arrow", barrage.Enables);
        Assert.Contains("shadowbite", barrage.Enables);
        Assert.Contains(Model.Dependencies, edge => edge.From == "barrage" && edge.To == "refulgent-arrow");
        Assert.Contains(Model.Dependencies, edge => edge.From == "barrage" && edge.To == "shadowbite");
    }

    [Fact]
    public void WanderersMinuetEnablesPitchPerfect()
    {
        var minuet = Model.Find("wanderers-minuet");
        Assert.NotNull(minuet);
        Assert.Contains("pitch-perfect", minuet.Enables);
        Assert.Contains(Model.Dependencies, edge => edge.From == "wanderers-minuet" && edge.To == "pitch-perfect");
    }

    [Fact]
    public void SetTypeProductionIsListedAsAFactsGap()
    {
        Assert.Contains(Model.Gaps, gap => gap.Contains("set-type gauge production", StringComparison.Ordinal));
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
    public void EveryActionGetsAnEffectRow()
    {
        Assert.Equal(29, Model.Actions.Count);
        Assert.Equal(Model.Actions.Count, Model.Actions.Select(action => action.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.NotNull(Model.Find("grade-4-dexterity-potion"));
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

    [Fact]
    public void MarkdownRendersTheFiveSections()
    {
        var markdown = PriorityFactsMarkdown.Render(Model);
        Assert.Contains("## 一、动作效果账", markdown, StringComparison.Ordinal);
        Assert.Contains("## 二、复唱折算率", markdown, StringComparison.Ordinal);
        Assert.Contains("## 三、静态投影", markdown, StringComparison.Ordinal);
        Assert.Contains("## 四、依赖图", markdown, StringComparison.Ordinal);
        Assert.Contains("## 五、facts 缺口清单", markdown, StringComparison.Ordinal);
    }
}
