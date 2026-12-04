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
    private const uint LucidDreamingId = 7562;
    private const uint LucidDreamingStatusId = 1204;
    private const uint PelotonId = 7557;
    private const uint PelotonStatusId = 1199;
    private const long RetryDelayMs = 250;
    private static readonly ActionCatalogKey SecondWindKey = new("host.action.second-wind");
    private static readonly ActionCatalogKey LucidDreamingKey = new("host.action.lucid-dreaming");
    private static readonly ActionCatalogKey PelotonKey = new("host.action.peloton");
    private readonly FrameworkRaiseDecision _raise = new(settings, actions);
    private readonly FrameworkInterruptDecision _interrupt = new(settings, actions);
    private long _secondWindRetryAtMs = long.MinValue;
    private long _lucidDreamingRetryAtMs = long.MinValue;
    private long _pelotonRetryAtMs = long.MinValue;

    public static bool OwnsKey(ActionCatalogKey key) =>
        key == SecondWindKey || key == LucidDreamingKey || key == PelotonKey
        || FrameworkRaiseDecision.OwnsKey(key) || FrameworkInterruptDecision.OwnsKey(key);

    public static bool IsRaise(ActionCatalogKey key) => FrameworkRaiseDecision.IsRaise(key);

    public void NoteFailure(ActionCatalogKey key, long nowMs)
    {
        if (key == SecondWindKey)
            _secondWindRetryAtMs = nowMs + RetryDelayMs;
        else if (key == LucidDreamingKey)
            _lucidDreamingRetryAtMs = nowMs + RetryDelayMs;
        else if (key == PelotonKey)
            _pelotonRetryAtMs = nowMs + RetryDelayMs;
        else if (FrameworkRaiseDecision.OwnsKey(key))
            _raise.DelayRetryUntil(nowMs + RetryDelayMs);
        else if (FrameworkInterruptDecision.OwnsKey(key))
            _interrupt.DelayRetryUntil(nowMs + RetryDelayMs);
    }

    public void Reset()
    {
        _secondWindRetryAtMs = long.MinValue;
        _lucidDreamingRetryAtMs = long.MinValue;
        _pelotonRetryAtMs = long.MinValue;
        _raise.DelayRetryUntil(long.MinValue);
        _interrupt.DelayRetryUntil(long.MinValue);
    }

    public FrameworkActionChoice? Select(in CombatFrame frame, bool canUseOgcd, out bool holdFrame)
    {
        holdFrame = false;
        if (canUseOgcd && (_interrupt.Select(frame) ?? SelectSecondWind(frame)) is { } immediate)
            return immediate;
        var raise = _raise.Select(frame, canUseOgcd, out holdFrame);
        return raise is not null || holdFrame || !canUseOgcd
            ? raise : SelectLucidDreaming(frame) ?? SelectPeloton(frame);
    }

    private FrameworkActionChoice? SelectSecondWind(in CombatFrame frame)
    {
        var threshold = settings.EffectiveSecondWindHpThresholdPercent;
        if (threshold == 0 || frame.Header.SampledAtMs < _secondWindRetryAtMs || frame.Encounter.IsPvp != false
            || frame.Player is not { Role: JobRole.MeleeDps or JobRole.RangedDps, InCombat: true,
                IsDead: not true, CurrentHp: > 0 and var hp, MaxHp: > 0 and var maxHp }
            || hp * 100L > maxHp * (long)threshold
            || !CanUse(SecondWindId))
            return null;

        return SelfAbility(SecondWindKey, SecondWindId);
    }

    private FrameworkActionChoice? SelectLucidDreaming(in CombatFrame frame)
    {
        var threshold = settings.EffectiveLucidDreamingMpThresholdPercent;
        if (threshold == 0 || frame.Header.SampledAtMs < _lucidDreamingRetryAtMs || frame.Encounter.IsPvp != false
            || frame.Player is not { Role: JobRole.Healer or JobRole.MagicDps, InCombat: true, IsDead: false,
                CurrentMp: { } mp, MaxMp: > 0 and var maxMp }
            || mp >= maxMp || mp * 100L > maxMp * (long)threshold
            || FrameQuery.Status(frame, frame.Player.ObjectId, LucidDreamingStatusId) is { RemainingMs: null or > 0 }
            || !CanUse(LucidDreamingId))
            return null;

        return SelfAbility(LucidDreamingKey, LucidDreamingId);
    }

    private FrameworkActionChoice? SelectPeloton(in CombatFrame frame)
    {
        if (!settings.AutoPeloton || frame.Header.SampledAtMs < _pelotonRetryAtMs
            || frame.Encounter is not { IsPvp: false, InCombat: false }
            || frame.Encounter.CountdownRemainingMs is >= 0
            || frame.Player is not { Role: JobRole.RangedDps, InCombat: false, IsDead: false, IsMoving: true }
            || FrameQuery.Status(frame, frame.Player.ObjectId, PelotonStatusId) is { RemainingMs: null or > 0 }
            || !CanUse(PelotonId))
            return null;

        return SelfAbility(PelotonKey, PelotonId);
    }

    private bool CanUse(uint actionId) => actions.IsUnlocked(actionId) && actions.IsLevelEnough(actionId) && actions.IsReady(actionId);

    private static FrameworkActionChoice SelfAbility(ActionCatalogKey key, uint actionId) =>
        new(new(key, ContractActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Source: "host.action"), actionId);
}
