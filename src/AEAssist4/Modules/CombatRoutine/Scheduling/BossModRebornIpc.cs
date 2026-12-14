using AEAssist4.CombatRoutine.Contracts;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace AEAssist4.CombatRoutine;

// 在当前副本帧读取 BMR 提示；只保留 IPC 句柄与加载状态缓存，预测本身不跨帧缓存。
internal sealed class BossModRebornIpc : IDisposable
{
    private const int StateUnknown = 0;
    private const int StateNotLoaded = 1;
    private const int StateLoaded = 2;
    // BMR AIHints.SpecialMode.Pyretic = 1（热病 / 加速度炸弹类：停手并关闭自动攻击）。
    private const int SpecialModePyretic = 1;
    // 与 BMR 默认热病保护阈值（1.0s）对齐；<= 0 表示机制已生效，同样需持续停手。
    internal const float PyreticSuppressLeadSeconds = 1f;
    internal const long KnockbackLeadMs = 3_000;

    private readonly IDalamudPluginInterface _plugins;
    private int _bmrLoadedState;
    private bool _subscribed;
    private bool _disposed;
    private ICallGateSubscriber<bool>? _movement;
    private ICallGateSubscriber<float>? _timelineRaidwide;
    private ICallGateSubscriber<float>? _predictedRaidwide;
    private ICallGateSubscriber<float>? _timelineTankBuster;
    private ICallGateSubscriber<float>? _predictedTankBuster;
    private ICallGateSubscriber<float>? _maxCastTime;
    private ICallGateSubscriber<bool>? _forceCancelCast;
    private ICallGateSubscriber<bool>? _forceCancelCastAi;
    private ICallGateSubscriber<int>? _specialModeType;
    private ICallGateSubscriber<float>? _specialModeIn;
    private ICallGateSubscriber<float>? _timelineKnockback;
    private ICallGateSubscriber<float>? _predictedKnockback;

    public BossModRebornIpc(IDalamudPluginInterface plugins)
    {
        _plugins = plugins;
        try
        {
            _plugins.ActivePluginsChanged += OnActivePluginsChanged;
            _subscribed = true;
        }
        catch (Exception)
        {
            // 插件事件不可用时在首次读取时回退为按列表检测。
        }
    }

    public (long? RaidwideAtMs, bool HoldCasts, long? TankBusterAtMs, long? MaxCastTimeMs, bool ForceCancelCast, bool SuppressActions, long? KnockbackAtMs) Read(in CombatFrame frame)
    {
        if (_disposed || frame.Encounter is not { DutyState: DutyState.InProgress, IsPvp: false } || !IsLoaded())
            return default;

        var holdCasts = Read(ref _movement, "BossMod.Movement.IsMoving") == true;
        var forceCancelCast = Read(ref _forceCancelCast, "BossMod.Hints.ForceCancelCastMechanic") == true
            || Read(ref _forceCancelCastAi, "BossMod.Hints.ForceCancelCastMechanicAI") == true;
        var suppressActions = Read(ref _specialModeType, "BossMod.Hints.SpecialModeType") == SpecialModePyretic
            && Read(ref _specialModeIn, "BossMod.Hints.SpecialModeIn") is { } specialModeIn
            && float.IsFinite(specialModeIn)
            && specialModeIn <= PyreticSuppressLeadSeconds;
        var castTime = Read(ref _maxCastTime, "BossMod.Hints.MaxCastTime") * 1000f;
        // float.MaxValue 表示不限制，0 表示只允许瞬发。向下取整，避免放行超过时限的读条。
        long? maxCastTimeMs = castTime is >= 0 and < long.MaxValue
            ? (long)MathF.Floor(castTime.Value)
            : null;
        if (frame.Encounter.InCombat != true)
            return (null, holdCasts, null, maxCastTimeMs, forceCancelCast, suppressActions, null);

        var now = frame.Header.SampledAtMs;
        var raidwide = ImpactAt(now, Read(ref _timelineRaidwide, "BossMod.Timeline.NextRaidwideIn"),
            Read(ref _predictedRaidwide, "BossMod.Hints.NextRaidwideDamageIn"), IncomingDamageMitigation.LeadMs);
        var tankBuster = ImpactAt(now, Read(ref _timelineTankBuster, "BossMod.Timeline.NextTankbusterIn"),
            Read(ref _predictedTankBuster, "BossMod.Hints.NextTankbusterDamageIn"), IncomingDamageMitigation.TankBusterLeadMs);
        var knockback = ImpactAt(now, Read(ref _timelineKnockback, "BossMod.Timeline.NextKnockbackIn"),
            Read(ref _predictedKnockback, "BossMod.Hints.NextKnockbackIn"), KnockbackLeadMs);
        return (raidwide, holdCasts, tankBuster, maxCastTimeMs, forceCancelCast, suppressActions, knockback);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_subscribed)
        {
            _subscribed = false;
            try
            {
                _plugins.ActivePluginsChanged -= OnActivePluginsChanged;
            }
            catch (Exception)
            {
                // 卸载期间忽略插件接口异常。
            }
        }
        Volatile.Write(ref _bmrLoadedState, StateUnknown);
    }

    private void OnActivePluginsChanged(IActivePluginsChangedEventArgs _) =>
        Volatile.Write(ref _bmrLoadedState, StateUnknown);

    private bool IsLoaded()
    {
        var cached = Volatile.Read(ref _bmrLoadedState);
        if (cached != StateUnknown)
            return cached == StateLoaded;

        bool loaded;
        try
        {
            loaded = _plugins.InstalledPlugins?.Any(static plugin => plugin is { IsLoaded: true, InternalName: "BossModReborn" }) == true;
        }
        catch (Exception)
        {
            // 插件列表不可用时按未接入继续处理当前战斗帧。
            Volatile.Write(ref _bmrLoadedState, StateNotLoaded);
            return false;
        }

        Volatile.Write(ref _bmrLoadedState, loaded ? StateLoaded : StateNotLoaded);
        return loaded;
    }

    private T? Read<T>(ref ICallGateSubscriber<T>? subscriber, string channel) where T : struct
    {
        try
        {
            subscriber ??= _plugins.GetIpcSubscriber<T>(channel);
            return subscriber is { HasFunction: true } ? subscriber.InvokeFunc() : null;
        }
        catch (Exception)
        {
            // 插件重载、缺接口或外部回调失败时丢弃该提示。
            return null;
        }
    }

    private static long Normalize(float? seconds, long leadMs) =>
        seconds is > 0 && seconds.Value <= leadMs / 1000f
            ? (long)Math.Round(seconds.Value * 1000d)
            : long.MaxValue;

    private static long? ImpactAt(long now, float? timeline, float? prediction, long leadMs)
    {
        var remaining = Math.Min(Normalize(timeline, leadMs), Normalize(prediction, leadMs));
        return remaining == long.MaxValue ? null : now + remaining;
    }
}
