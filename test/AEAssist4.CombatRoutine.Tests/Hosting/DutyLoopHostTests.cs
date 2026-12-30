using System.Text.Json;
using AEAssist4.Config;
using AEAssist4.DutyFlow;
using AEAssist4.Framework.MemApi;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Hosting;

public sealed class DutyLoopHostTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"LoopOptions\":null}")]
    public void ExistingPlansKeepPreparationAndNeverSpend(string json)
    {
        var plan = JsonSerializer.Deserialize<DutyRunPlan>(json)!;
        plan.Normalize();
        var mapped = DutyFlowService.BuildCyclePlan(plan);
        Assert.Equal(DutyLoopPhase.Before | DutyLoopPhase.Between, mapped.LoopOptions.RepairPhases);
        Assert.Equal(DutyLoopPhase.None, mapped.LoopOptions.TurnInPhases | mapped.LoopOptions.ExchangePhases);
        Assert.False(mapped.LoopOptions.TravelToCompany);
        Assert.Equal(3f, mapped.CooldownBetweenRunsSec);
    }

    [Fact]
    public void PhaseAndPurchaseSettingsRoundTripAndDoNotAlias()
    {
        var source = new DutyRunPlan();
        source.LoopOptions.ExchangePhases = DutyLoopPhase.After;
        source.LoopOptions.ExchangeItemId = 21072;
        source.LoopOptions.BetweenDelaySec = 12;
        source.LoopOptions.InventoryPhases = DutyLoopPhase.Between;
        var plan = JsonSerializer.Deserialize<DutyRunPlan>(JsonSerializer.Serialize(source))!;
        plan.Normalize();
        var mapped = DutyFlowService.BuildCyclePlan(plan);
        plan.LoopOptions.ExchangePhases = 0;
        Assert.Equal(DutyLoopPhase.After, mapped.LoopOptions.ExchangePhases);
        Assert.Equal(DutyLoopPhase.Between, mapped.LoopOptions.InventoryPhases);
        Assert.Equal(21072u, mapped.LoopOptions.ExchangeItemId);
        Assert.Equal(12f, mapped.CooldownBetweenRunsSec);
    }

    [Fact]
    public void DisabledRepairDoesNotDisplayOrReenableStalePhases()
    {
        var plan = new DutyRunPlan { RepairMode = DutyRepairMode.Disabled };
        Assert.Equal(DutyLoopPhase.None, DutyFlowModule.EffectiveRepairPhases(plan));
        DutyFlowModule.SetRepairPhases(plan, DutyLoopPhase.After);
        Assert.Equal(DutyRepairMode.SelfThenNpc, plan.RepairMode);
        Assert.Equal(DutyLoopPhase.After, DutyFlowModule.EffectiveRepairPhases(plan));
        plan.RepairMode = DutyRepairMode.SelfDarkMatter;
        DutyFlowModule.SetRepairPhases(plan, DutyLoopPhase.Before);
        Assert.Equal(DutyRepairMode.SelfDarkMatter, plan.RepairMode);
    }

    [Fact]
    public void RepairDeadlineOnlyCountsUnpausedTime()
    {
        var timer = new MemApiDutyControl.SelfRepairTimer();
        timer.Start(100);
        timer.SetPaused(true, 1100);
        timer.SetPaused(true, 3100);
        Assert.False(timer.Expired(21100));
        timer.SetPaused(false, 21100);
        Assert.False(timer.Expired(29099));
        Assert.True(timer.Expired(29100));
    }

    [Fact]
    public void LateSelfRepairWindowMustMatchAgentAndNeverBelongToNpc()
    {
        Assert.True(MemApiDutyControl.CanCloseSelfRepairWindow(0, 14, 14, true, false));
        Assert.True(MemApiDutyControl.CanCloseSelfRepairWindow(14, 14, 14, true, false));
        Assert.False(MemApiDutyControl.CanCloseSelfRepairWindow(0, 0, 0, true, false));
        Assert.False(MemApiDutyControl.CanCloseSelfRepairWindow(0, 14, 13, true, false));
        Assert.False(MemApiDutyControl.CanCloseSelfRepairWindow(13, 14, 14, true, false));
        Assert.False(MemApiDutyControl.CanCloseSelfRepairWindow(0, 14, 14, true, true));
        Assert.False(MemApiDutyControl.CanCloseSelfRepairWindow(0, 14, 14, false, false));
    }

    [Fact]
    public void RegisteredCompanyPortAndOfficers()
    {
        var services = new ServiceCollection();
        new DutyFlowModuleStartup().ConfigureServices(services);
        Assert.Contains(services, d => d.ServiceType == typeof(IDutyLoopPort) && d.ImplementationType == typeof(MemApiDutyLoop));
        Assert.Equal(1002388u, MemApiDutyLoop.Officer(1, DutyLoopAction.TurnIn));
        Assert.Equal(1002393u, MemApiDutyLoop.Officer(2, DutyLoopAction.Exchange));
        Assert.Equal(1002391u, MemApiDutyLoop.Officer(3, DutyLoopAction.TurnIn));
        Assert.Equal(0u, MemApiDutyLoop.Officer(0, DutyLoopAction.Exchange));
    }
}
