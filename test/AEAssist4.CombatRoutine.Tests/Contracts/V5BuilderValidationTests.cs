using AEAssist4.CombatRoutine.Contracts;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// builder 的注册约束：AOE 目标回调只许注册一次，plan 与热键绑定在 `Freeze` 时校验。
public sealed class V5BuilderValidationTests
{
    [Fact]
    public void AoeTargetingIsOptionalSingleRegistrationAndClearedWithOtherDelegates()
    {
        var builder = Rotation.Create().Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision);
        AoeTargetingCallback callback = (_, _, _) => default;
        builder.AoeTargeting(callback);
        Assert.Throws<InvalidOperationException>(() => builder.AoeTargeting(callback));
        var frozen = builder.Freeze();
        Assert.Same(callback, frozen.AoeTargeting);
        Assert.Throws<InvalidOperationException>(() => builder.AoeTargeting(callback));
        frozen.ClearDelegates();
        Assert.Null(frozen.AoeTargeting);
        Assert.Null(Rotation.Create().Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision).Freeze().AoeTargeting);
    }

    [Fact]
    public void PlanDefinitionWithoutCallbackIsRejectedAtFreeze()
    {
        var plan = PlanDefinition.Create("plan", PlanKind.Sequence, PlanActivationPolicy.Explicit)
            .WithSteps([new("step")]);

        Assert.Throws<InvalidOperationException>(() =>
            Rotation.Create()
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .Plans([plan])
                .Freeze());
    }

    [Fact]
    public void HotkeyBindingWithoutMatchingDeclarationIsRejectedAtFreeze()
    {
        var hotkey = new RotationHotkey("hk.bad", "label", new(VirtualKeys.VK_A), new Binding(BindingKind.Command, "nonexistent"));
        var ui = new RotationUi([], [], [hotkey]);

        Assert.Throws<InvalidOperationException>(() =>
            Rotation.Create()
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .Command((_, _) => NamedCommandResult.Completed)
                .Ui(ui)
                .Freeze());
    }


}
