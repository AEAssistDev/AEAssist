using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>各职业共享的控制面减伤、防击退、打断与退避命名命令规格及执行原语。</summary>
public static class AcrCommonCommands
{
    /// <summary>构造标准减伤命令规格声明。</summary>
    public static CommandSpec MitigationSpec(string summary, string commandName) =>
        new(summary, Category: "mitigation", UsageExample: $"context.InvokeCommand(\"{commandName}\");");

    /// <summary>构造标准通用功能命令规格声明。</summary>
    public static CommandSpec UtilitySpec(string summary, string commandName) =>
        new(summary, Category: "utility", UsageExample: $"context.InvokeCommand(\"{commandName}\");");

    /// <summary>执行自身或自身目标 ID 指向的 oGCD 命令。</summary>
    public static NamedCommandResult ExecuteSelfOgcd(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        JobId expectedJob,
        byte minLevel = 1,
        byte maxLevel = 100,
        bool targetPlayerObjectId = false)
    {
        if (!RoutineGuard.TryActiveLevel(frame, expectedJob, minLevel, maxLevel, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
        {
            return NamedCommandResult.Rejected;
        }

        var target = targetPlayerObjectId
            ? ActionTarget.ForObjectId(frame.Player.ObjectId)
            : ActionTarget.Self;
        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: target).Intent with { AllowIdleOgcd = true });
    }

    /// <summary>执行打断可打断敌对读条的能力技命令。</summary>
    public static NamedCommandResult ExecuteInterrupt(
        ICombatFrame frame,
        in ActionCatalogEntry interruptAction,
        float maxRangeYalms,
        JobId expectedJob,
        byte minLevel = 1,
        byte maxLevel = 100) =>
        RoutineGuard.TryActiveLevel(frame, expectedJob, minLevel, maxLevel, out _)
        && InterruptQuery.TryInterrupt(frame, interruptAction, maxRangeYalms) is { Outcome: ResolverOutcome.Execute } interrupt
            ? NamedCommandResult.Execute(interrupt.Intent)
            : NamedCommandResult.Rejected;

    /// <summary>向战斗中最高优先级的可达副坦执行退避（Shirk）命令。</summary>
    public static NamedCommandResult ExecuteShirkCoTank(
        ICombatFrame frame,
        in ActionCatalogEntry shirkAction,
        float maxRangeYalms,
        JobId expectedJob,
        byte minLevel = 1,
        byte maxLevel = 100)
    {
        if (frame.Encounter.InCombat != true
            || !RoutineGuard.TryActiveLevel(frame, expectedJob, minLevel, maxLevel, out _)
            || FrameQuery.Action(frame, shirkAction.Key) is not
                { Availability: Availability.Available, IsUnlocked: true, IsOffCooldown: true })
        {
            return NamedCommandResult.Rejected;
        }

        PartyMemberSnapshot? target = null;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.Role != JobRole.Tank
                || !PartyQuery.IsAllyReachable(frame, member, maxRangeYalms)
                || (target is { } best && member.Slot >= best.Slot))
            {
                continue;
            }

            target = member;
        }

        return target is { } tank
            ? NamedCommandResult.Execute(IntentBuild.Ogcd(shirkAction.Key, target: ActionTarget.ForObjectId(tank.ObjectId)).Intent)
            : NamedCommandResult.Rejected;
    }

    /// <summary>
    /// 执行指向友方的单体减伤/支援能力技命令：优先选中当前显式友方目标，其次按最低血量（或坦克优先）挑选可达队友。
    /// </summary>
    public static NamedCommandResult ExecuteAllyMitigation(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        float maxRangeYalms,
        JobId expectedJob,
        byte actionMinLevel = 1,
        byte minLevel = 1,
        byte maxLevel = 100,
        bool preferTankAndSelfFallback = false)
    {
        if (!RoutineGuard.TryActiveLevel(frame, expectedJob, minLevel, maxLevel, out var level)
            || level < actionMinLevel)
        {
            return NamedCommandResult.Rejected;
        }

        var ready = preferTankAndSelfFallback
            ? ActionReadyQuery.IsOffCooldownForCommand(frame, action)
            : FrameQuery.ActionReadyForExplicitTarget(frame, action.Key);
        if (!ready)
            return NamedCommandResult.Rejected;

        if (frame.CurrentTarget.ObjectId is { } explicitTarget)
        {
            if (explicitTarget == frame.Player.ObjectId)
            {
                if (preferTankAndSelfFallback)
                    return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
            }
            else
            {
                foreach (ref readonly var member in frame.Party.Span)
                {
                    if (member.ObjectId == explicitTarget && PartyQuery.IsAllyReachable(frame, member, maxRangeYalms))
                    {
                        return NamedCommandResult.Execute(
                            IntentBuild.Ogcd(action.Key, target: ActionTarget.ForObjectId(member.ObjectId)).Intent with { AllowIdleOgcd = true });
                    }
                }
            }
        }

        if (preferTankAndSelfFallback)
        {
            PartyMemberSnapshot? chosenTank = null;
            var lowestTankHp = int.MaxValue;
            PartyMemberSnapshot? chosenAny = null;
            var lowestAnyHp = int.MaxValue;

            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.CurrentHp is not > 0 || !PartyQuery.IsAllyReachable(frame, member, maxRangeYalms))
                    continue;

                var hp = FrameQuery.HpPercent(member) ?? 100;
                if (member.Role == JobRole.Tank
                    && (chosenTank is null || hp < lowestTankHp || (hp == lowestTankHp && member.Slot < chosenTank.Value.Slot)))
                {
                    chosenTank = member;
                    lowestTankHp = hp;
                }

                if (chosenAny is null || hp < lowestAnyHp || (hp == lowestAnyHp && member.Slot < chosenAny.Value.Slot))
                {
                    chosenAny = member;
                    lowestAnyHp = hp;
                }
            }

            if ((chosenTank ?? chosenAny) is { } ally)
            {
                var target = ally.ObjectId == frame.Player.ObjectId
                    ? ActionTarget.Self
                    : ActionTarget.ForObjectId(ally.ObjectId);
                return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: target).Intent with { AllowIdleOgcd = true });
            }

            return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        }

        PartyMemberSnapshot? bestAlly = null;
        var lowestHp = int.MaxValue;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.CurrentHp is not > 0
                || FrameQuery.HpPercent(member) is not { } hp
                || !PartyQuery.IsAllyReachable(frame, member, maxRangeYalms))
            {
                continue;
            }

            if (bestAlly is null || hp < lowestHp || (hp == lowestHp && member.Slot < bestAlly.Value.Slot))
            {
                bestAlly = member;
                lowestHp = hp;
            }
        }

        return bestAlly is { } chosen
            ? NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.ForObjectId(chosen.ObjectId)).Intent with { AllowIdleOgcd = true })
            : NamedCommandResult.Rejected;
    }
}
