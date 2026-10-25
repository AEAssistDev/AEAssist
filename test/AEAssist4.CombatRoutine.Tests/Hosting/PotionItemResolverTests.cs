using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Services;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 爆发药解析：职业 → 主属性（游戏知识，写死）→ 用户为该属性选的物品（读配置）。
// 作者侧只声明"要吃爆发药"，这一层负责把意图翻译成具体物品 id。
public sealed class PotionItemResolverTests
{
    private const uint DexPotion = 49_235;
    private const uint StrengthPotion = 49_236;

    private static PotionItemResolver Resolver(params (PotionStat Stat, uint ItemId)[] choices)
    {
        var configuration = new Configuration();
        foreach (var (stat, itemId) in choices)
            configuration.CombatRoutine.PotionChoices[stat] = itemId;
        return new PotionItemResolver(configuration);
    }

    [Theory]
    [InlineData(JobId.Bard, PotionStat.Dexterity)]
    [InlineData(JobId.Archer, PotionStat.Dexterity)] // 基础职业按它的上位职业算
    [InlineData(JobId.Warrior, PotionStat.Strength)]
    [InlineData(JobId.Gladiator, PotionStat.Strength)]
    [InlineData(JobId.BlackMage, PotionStat.Intelligence)]
    [InlineData(JobId.Arcanist, PotionStat.Intelligence)]
    [InlineData(JobId.WhiteMage, PotionStat.Mind)]
    [InlineData(JobId.Conjurer, PotionStat.Mind)]
    public void JobsMapToTheirMainAttribute(JobId job, PotionStat expected)
        => Assert.Equal(expected, Resolver().StatForJob(job));

    [Theory]
    [InlineData(JobId.Carpenter)]
    [InlineData(JobId.Miner)]
    [InlineData(null)]
    public void CraftersGatherersAndUnknownJobsHaveNoAttribute(JobId? job)
        => Assert.Null(Resolver().StatForJob(job));

    [Fact]
    public void ConfiguredAttributeResolvesToTheChosenItem()
        => Assert.Equal(DexPotion, Resolver((PotionStat.Dexterity, DexPotion)).ResolveForJob(JobId.Bard));

    [Fact]
    public void UnconfiguredAttributeResolvesToNothing()
    {
        // 只有力量配了药，诗人看的是敏捷：解析不出东西，而不是退化成某个写死的默认物品。
        var resolver = Resolver((PotionStat.Strength, StrengthPotion));
        Assert.Null(resolver.ResolveForJob(JobId.Bard));
    }

    [Fact]
    public void ZeroItemIdCountsAsNotConfigured()
        => Assert.Null(Resolver((PotionStat.Dexterity, 0u)).ResolveForJob(JobId.Bard));

    [Fact]
    public void JobWithoutAttributeNeverResolvesEvenWhenThatAttributeIsConfigured()
    {
        // 能工巧匠没有主属性：就算四种药都配齐了也不该给它发药。
        var resolver = Resolver(
            (PotionStat.Strength, StrengthPotion), (PotionStat.Dexterity, DexPotion),
            (PotionStat.Intelligence, 49_237u), (PotionStat.Mind, 49_238u));
        Assert.Null(resolver.ResolveForJob(JobId.Carpenter));
    }
}
