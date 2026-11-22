using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 编译载体的机械护栏：它是规划状态之外的类、不带动作身份，它的门只读状态事实。
/// </summary>
public sealed class QuotaCompiledShapeTests
{
    private const int CountedAction = 97;

    [Fact]
    public void AnEmptyCompilationIsANoOp()
    {
        var compiled = new CompiledQuota([], (in PlannerState _, long _) => true);
        var state = new BardPlanningKernel(360_000).CreateStart();

        Assert.True(compiled.IsEmpty);
        Assert.Null(compiled.ResourceAt(in state, 0));
        Assert.Null(compiled.ResourceAt(in state, 360_000));
    }

    [Fact]
    public void BindingsArePhaseOrderedAndGatedByThePredicate()
    {
        // 故意乱序：载体必须按相位排序，不是按声明顺序。
        var compiled = new CompiledQuota(
            [
                new QuotaBinding(10_000, QuotaResource.SoulVoice, 1),
                new QuotaBinding(0, QuotaResource.Repertoire, 1),
                new QuotaBinding(5_000, QuotaResource.BurstCooldown, 0),
            ],
            (in PlannerState _, long _) => true);
        var state = new BardPlanningKernel(360_000).CreateStart();

        Assert.Equal(0L, compiled.Bindings[0].PhaseMs);
        Assert.Equal(5_000L, compiled.Bindings[1].PhaseMs);
        Assert.Equal(10_000L, compiled.Bindings[2].PhaseMs);

        // 5000ms 那条的 Amount 是 0，所以 0ms 那条一直生效到 10000ms。
        Assert.Equal(QuotaResource.Repertoire, compiled.ResourceAt(in state, 4_000));
        Assert.Equal(QuotaResource.Repertoire, compiled.ResourceAt(in state, 5_000));
        Assert.Equal(QuotaResource.SoulVoice, compiled.ResourceAt(in state, 10_000));
        Assert.Null(compiled.ResourceAt(in state, -1));
    }

    [Fact]
    public void AStateFactAloneChangesTheUnlockedResource()
    {
        var kernel = new BardPlanningKernel(360_000);
        var untouched = kernel.CreateStart();
        var used = kernel.CreateStart();
        used.RecordActionUse(CountedAction);

        QuotaGate gate = (in PlannerState state, long _) => state.ActionUseCountOf(CountedAction) == 0;
        var compiled = new CompiledQuota(
            [new QuotaBinding(0, QuotaResource.Repertoire, 1)], gate);

        Assert.Equal(QuotaResource.Repertoire, compiled.ResourceAt(in untouched, 0));
        Assert.Null(compiled.ResourceAt(in used, 0));
    }
}
