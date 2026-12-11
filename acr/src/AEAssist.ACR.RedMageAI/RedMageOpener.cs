using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.RedMage.RedMageActions;
using static AEAssist4.JobPack.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>倒计时起手计划：按实际咏唱时间预读赤暴风（或当前等级最高长读条魔法）对齐零秒开怪。</summary>
internal static class RedMageOpener
{
    internal const string AutoPull = "countdown-pull";
    private const string PrecastStep = "precast-spell";
    private const int PullLeadMs = 5200;

    public static PlanDefinition Build() => PlanDefinition.Create(
            "redmage-countdown", PlanKind.Opener, PlanActivationPolicy.Countdown)
        .WithSteps([
            new(PrecastStep, CountdownOffsetMs: PullLeadMs)
        ]).WithCallback(Advance);

    private static PlanStepResult Advance(ICombatFrame frame, IPlanContext context)
    {
        if (!RedMagePolicy.TryState(frame, out var level, out _)
            || frame.Encounter.InCombat == true || FrameQuery.IsCurrentTargetInCombat(frame))
            return PlanStepResult.Complete;

        if (!context.ReadBool(AutoPull) || frame.Player.IsMoving == true || frame.Player.IsCasting == true
            || !TargetQuery.TryAttackTarget(frame, out _, out var target, SpellRange))
            return PlanStepResult.Skip;

        var opener = PickOpenerSpell(frame, level, target);
        if (opener is not { } spell)
            return PlanStepResult.Skip;

        var remaining = frame.Encounter.CountdownRemainingMs ?? frame.ExecutionWindow.PrePullOpenMs;
        var castMs = FrameQuery.Action(frame, spell.Key)?.CastTimeMs ?? LongSpellCastMs;
        var lead = Math.Min(PullLeadMs, castMs + (frame.ExecutionWindow.EstimatedLatencyMs ?? 0));
        if (remaining > lead)
            return PlanStepResult.Wait;

        return PlanStepResult.Execute(IntentBuild.Gcd(spell.Key, prePull: true).Intent);
    }

    private static ActionCatalogEntry? PickOpenerSpell(ICombatFrame frame, byte level, ulong? target)
    {
        if (level >= VeraeroIIILevel && RedMagePolicy.Ready(frame, VeraeroIII, target))
            return VeraeroIII;
        if (level >= VerthunderIIILevel && RedMagePolicy.Ready(frame, VerthunderIII, target))
            return VerthunderIII;
        if (level >= VeraeroLevel && RedMagePolicy.Ready(frame, Veraero, target))
            return Veraero;
        if (level >= VerthunderLevel && RedMagePolicy.Ready(frame, Verthunder, target))
            return Verthunder;
        if (level >= JoltIIILevel && RedMagePolicy.Ready(frame, JoltIII, target))
            return JoltIII;
        if (level >= JoltIILevel && RedMagePolicy.Ready(frame, JoltII, target))
            return JoltII;
        if (level >= JoltLevel && RedMagePolicy.Ready(frame, Jolt, target))
            return Jolt;
        return null;
    }
}
