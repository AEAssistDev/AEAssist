using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using AEAssist4.JobPack.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `--potion=off` 是整场禁用：它必须同时压住两条会绕过 gate 的路——
// 固定起手里写死的药水步，以及没有起手期望时的稳态药水规则。
public class BardPotionSuppressionTests
{
    static BardPotionSuppressionTests()
    {
        TrainingWorld.Configure(allowResearch: true);
    }

    [Fact]
    public void SuppressionHoldsThePotionWithoutAnOpenerExpectation()
    {
        // 稳态（没有起手期望）本来不该被压；显式禁用必须翻面，否则 `--opener=none --potion=off` 是空操作。
        var defaultGate = new BardOpenerGate(targetBurstGcd: 0, ordinal: 1);
        Assert.True(defaultGate.AllowsPotion);

        var suppressed = new BardOpenerGate(
            targetBurstGcd: 0, ordinal: 1, usePotion: true, suppressPotion: true);
        Assert.False(suppressed.IsActive);
        Assert.False(suppressed.AllowsPotion);
    }

    [Fact]
    public void OpenerPlansDropThePotionStepWhenSuppressed()
    {
        var withPotion = BardAiRotationEntry.CreateOpenerPlans();
        var withoutPotion = BardAiRotationEntry.CreateOpenerPlans(includePotion: false);

        Assert.Contains(
            withPotion.SelectMany(plan => plan.Steps),
            step => step.Key.EndsWith(".potion", StringComparison.Ordinal));
        Assert.DoesNotContain(
            withoutPotion.SelectMany(plan => plan.Steps),
            step => step.Key.EndsWith(".potion", StringComparison.Ordinal));
    }

    [Fact]
    public void SuppressedFreeEpisodeNeverDrinksThePotion()
    {
        var episode = new EpisodeOptions(DurationMs: 60_000, SuppressPotion: true);
        var result = new BardEpisodeRunner(BardPolicy.Create(episode.ToPolicyOptions()))
            .Run(episode, EpisodeScenario.Free with { DurationMs = null });

        Assert.False(result.UsedActions.ContainsKey(BardActionTable.BardPotionItemId));
    }

    [Fact]
    public void DefaultFreeEpisodeStillDrinksThePotion()
    {
        var episode = new EpisodeOptions(DurationMs: 60_000);
        var result = new BardEpisodeRunner(BardPolicy.Create(episode.ToPolicyOptions()))
            .Run(episode, EpisodeScenario.Free with { DurationMs = null });

        Assert.True(result.UsedActions.TryGetValue(BardActionTable.BardPotionItemId, out var count));
        Assert.Equal(1, count);
    }

    [Fact]
    public void SuppressedFixedOpenerNeverDrinksThePotion()
    {
        var episode = new EpisodeOptions(
            DurationMs: 60_000,
            OpenerPlanKey: BardAiRotationEntry.OpenerPlanKey("3g100"),
            SuppressPotion: true);
        var result = new BardEpisodeRunner(BardPolicy.Create(episode.ToPolicyOptions()), episode.OpenerPlanKey)
            .Run(episode, EpisodeScenario.Free with { DurationMs = null });

        Assert.False(result.UsedActions.ContainsKey(BardActionTable.BardPotionItemId));
    }

    [Fact]
    public void DefaultFixedOpenerStillDrinksThePotion()
    {
        var episode = new EpisodeOptions(
            DurationMs: 60_000,
            OpenerPlanKey: BardAiRotationEntry.OpenerPlanKey("3g100"));
        var result = new BardEpisodeRunner(BardPolicy.Create(episode.ToPolicyOptions()), episode.OpenerPlanKey)
            .Run(episode, EpisodeScenario.Free with { DurationMs = null });

        Assert.True(result.UsedActions.TryGetValue(BardActionTable.BardPotionItemId, out var count));
        Assert.Equal(1, count);
    }
}
