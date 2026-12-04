using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;

namespace AEAssist4.Actions;

// 框架按职能选择打断技，并锁定可触达且最先结束的敌方读条。
internal sealed class FrameworkInterruptDecision(CombatRoutineSettings settings, IMemApiAction actions)
{
    private static readonly ActionCatalogKey HeadGrazeKey = new("host.action.head-graze");
    private static readonly ActionCatalogKey InterjectKey = new("host.action.interject");
    private long _retryAtMs = long.MinValue;

    public static bool OwnsKey(ActionCatalogKey key) => key == HeadGrazeKey || key == InterjectKey;

    public static bool IsInterruptibleCast(in EntitySnapshot entity) => entity is
    {
        IsHostile: true, IsCasting: true, IsCastInterruptible: true, CastActionId: > 0, CastRemainingMs: > 0
    };

    public void DelayRetryUntil(long atMs) => _retryAtMs = atMs;

    public FrameworkActionChoice? Select(in CombatFrame frame)
    {
        if (frame.Header.SampledAtMs < _retryAtMs || frame.Encounter.IsPvp != false
            || frame.Player is not { InCombat: true, IsDead: false })
            return null;

        var (key, actionId) = frame.Player.Role switch
        {
            JobRole.RangedDps when settings.AutoHeadGraze => (HeadGrazeKey, 7551u), // 伤头
            JobRole.Tank when settings.AutoInterject => (InterjectKey, 7538u), // 插言
            _ => default
        };
        if (actionId == 0 || !actions.IsUnlocked(actionId) || !actions.IsLevelEnough(actionId) || actions.GetCooldownMs(actionId) > 0)
            return null;

        ResolvedActionTarget? target = null;
        var bestRemainingMs = long.MaxValue;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (!IsInterruptibleCast(entity) || entity.CastRemainingMs is not { } remainingMs
                || remainingMs > bestRemainingMs
                || (remainingMs == bestRemainingMs && target is { } best && entity.ObjectId >= best.ObjectId)
                || TargetSelection.Admit(frame, entity.ObjectId) != TargetAdmission.Admitted)
                continue;

            var candidate = ResolvedActionTarget.ForObjectId(entity.ObjectId) with { FrozenDataId = entity.DataId };
            if (!actions.IsReadyOnTarget(actionId, entity.ObjectId) || actions.CheckActionRange(actionId, candidate) != ActionRangeCheck.Ok)
                continue;

            bestRemainingMs = remainingMs;
            target = candidate;
        }

        return target is { } selected
            ? new(new(key, ContractActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.ForObjectId(selected.ObjectId), Source: "host.action"),
                actionId, Target: selected)
            : null;
    }
}
