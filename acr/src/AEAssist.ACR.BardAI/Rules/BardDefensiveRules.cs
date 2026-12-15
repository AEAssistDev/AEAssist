using AEAssist.ACR.BardAI.Core;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Rules;

/// <summary>诗人防御与辅助技能规则：响应宿主自动团减请求与时间轴防御命令。</summary>
public static class BardDefensiveRules
{
    /// <summary>检查当前设置上下文是否启用自动减伤。</summary>
    public static bool IsAutoMitigationEnabled(ICallbackContext? context) =>
        SettingQuery.ReadBoolOrDefault(context, BardAiSettings.AutoMitigation, true);

    /// <summary>检查单帧求值上下文是否允许自动减伤。</summary>
    public static bool IsAutoMitigationAllowed(in BardContext ctx) => ctx.AutoMitigationEnabled;

    /// <summary>响应宿主 AoE 减伤请求：开启自动减伤、行吟就绪且尚未被远敏同类团减覆盖时提交行吟。</summary>
    public static MitigationAction? SelectMitigation(
        ICombatFrame frame,
        ICallbackContext context,
        MitigationRequest request)
    {
        if (!IsAutoMitigationEnabled(context)
            || !RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _))
            return null;

        ref readonly var troubadour = ref BardActions.EntryOf(BardAction.Troubadour);
        if (!FrameQuery.ActionReady(frame, troubadour.Key)
            || !RangedMitigationQuery.TryTimeToImpactMs(frame, request, out var remainingMs)
            || remainingMs <= MeleeMitigationQuery.MitigationApplicationMs
            || RangedMitigationQuery.IsCoveredByRangedPartyMitigation(frame, remainingMs))
        {
            return null;
        }

        return new MitigationAction(troubadour.Key, ActionTarget.Self);
    }

    /// <summary>为光阴神的礼赞凯歌选择可达的带可驱散减益队友，无命中时回退自身。</summary>
    public static ActionTarget SelectWardensPaeanTarget(ICombatFrame frame)
    {
        if (FrameQuery.HasDispellableDebuff(frame, frame.Player.ObjectId))
            return ActionTarget.Self;

        foreach (ref readonly var member in frame.Party.Span)
        {
            if (PartyQuery.IsAllyReachable(frame, member, 30f)
                && FrameQuery.HasDispellableDebuff(frame, member.ObjectId))
            {
                return ActionTarget.ForObjectId(member.ObjectId);
            }
        }

        return ActionTarget.Self;
    }

    /// <summary>尝试认领时间轴下发的有效防御请求（排除由框架「技能」页接管的内丹）。</summary>
    public static bool TryResolveRequestedDefensive(in BardContext ctx, out BardAction action)
    {
        if (!ctx.Control.TryPeekRequestedDefensive(ctx.SampledAtMs, out action))
            return false;

        if (action is not (BardAction.Troubadour or BardAction.NaturesMinne or BardAction.WardensPaean or BardAction.ArmsLength))
        {
            ctx.Control.ClearDefensiveRequest();
            action = default;
            return false;
        }

        if (!ctx.IsReady(action))
            return false;

        ctx.Control.ClearDefensiveRequest();
        return true;
    }

    /// <summary>在开启自动打断且未禁用伤头时，尝试对 25 米内可打断敌对读条提交伤头。</summary>
    public static ResolverResult TryAutoInterrupt(in BardContext ctx)
    {
        if (!ctx.AutoInterruptEnabled || ctx.IsBlocked(BardAction.HeadGraze))
            return ResolverResult.NoDecision;

        return InterruptQuery.TryInterrupt(
            ctx.Frame,
            BardActions.EntryOf(BardAction.HeadGraze),
            BardTargetAnalyzer.WeaponRangeYalms) is { } interrupt
            ? interrupt
            : ResolverResult.NoDecision;
    }
}
