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
    private long _retryAtMs = long.MinValue;

    public static bool OwnsKey(ActionCatalogKey key) => key == SecondWindKey;

    public void NoteFailure(long nowMs) => _retryAtMs = nowMs + RetryDelayMs;

    public void Reset() => _retryAtMs = long.MinValue;

    public (ActionIntent Intent, uint ActionId)? Select(in CombatFrame frame)
    {
        var threshold = settings.EffectiveSecondWindHpThresholdPercent;
        if (threshold == 0 || frame.Header.SampledAtMs < _retryAtMs || frame.Encounter.IsPvp != false
            || frame.Player is not { Role: JobRole.MeleeDps or JobRole.RangedDps, InCombat: true,
                IsDead: not true, CurrentHp: > 0 and var hp, MaxHp: > 0 and var maxHp }
            || hp * 100L > maxHp * (long)threshold
            || !actions.IsUnlocked(SecondWindId) || !actions.IsLevelEnough(SecondWindId) || !actions.IsReady(SecondWindId))
            return null;

        return (new(SecondWindKey, ContractActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Source: "host.action"), SecondWindId);
    }
}
