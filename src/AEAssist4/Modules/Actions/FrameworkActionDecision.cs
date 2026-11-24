using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;

namespace AEAssist4.Actions;

// 框架按战斗事实和全局配置选择共通技能，交由战斗调度器校验和提交。
internal sealed class FrameworkActionDecision(CombatRoutineSettings settings, IMemApiAction actions)
{
    private const uint SecondWindId = 7541;
    private const long RetryDelayMs = 250;
    private static readonly ActionCatalogKey SecondWindKey = new("host.action.second-wind");
    private readonly FrameworkRaiseDecision _raise = new(settings, actions);
    private long _retryAtMs = long.MinValue;

    public static bool OwnsKey(ActionCatalogKey key) => key == SecondWindKey || FrameworkRaiseDecision.OwnsKey(key);

    public static bool IsRaise(ActionCatalogKey key) => FrameworkRaiseDecision.IsRaise(key);

    public void NoteFailure(ActionCatalogKey key, long nowMs)
    {
        if (key == SecondWindKey)
            _retryAtMs = nowMs + RetryDelayMs;
        else if (FrameworkRaiseDecision.OwnsKey(key))
            _raise.DelayRetryUntil(nowMs + RetryDelayMs);
    }

    public void Reset()
    {
        _retryAtMs = long.MinValue;
        _raise.DelayRetryUntil(long.MinValue);
    }

    public FrameworkActionChoice? Select(in CombatFrame frame, bool canUseOgcd, out bool holdFrame)
    {
        holdFrame = false;
        if (canUseOgcd && SelectSecondWind(frame) is { } secondWind)
            return secondWind;
        return _raise.Select(frame, canUseOgcd, out holdFrame);
    }

    private FrameworkActionChoice? SelectSecondWind(in CombatFrame frame)
    {
        var threshold = settings.EffectiveSecondWindHpThresholdPercent;
        if (threshold == 0 || frame.Header.SampledAtMs < _retryAtMs || frame.Encounter.IsPvp != false
            || frame.Player is not { Role: JobRole.MeleeDps or JobRole.RangedDps, InCombat: true,
                IsDead: not true, CurrentHp: > 0 and var hp, MaxHp: > 0 and var maxHp }
            || hp * 100L > maxHp * (long)threshold
            || !actions.IsUnlocked(SecondWindId) || !actions.IsLevelEnough(SecondWindId) || !actions.IsReady(SecondWindId))
            return null;

        return new(new(SecondWindKey, ContractActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Source: "host.action"), SecondWindId);
    }
}
