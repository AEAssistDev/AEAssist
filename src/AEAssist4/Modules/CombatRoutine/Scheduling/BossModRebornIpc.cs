using AEAssist4.CombatRoutine.Contracts;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace AEAssist4.CombatRoutine;

// 在当前副本帧读取 BMR 提示；只保留 IPC 句柄，预测本身不跨帧缓存。
internal sealed class BossModRebornIpc(IDalamudPluginInterface plugins)
{
    private ICallGateSubscriber<bool>? _movement;
    private ICallGateSubscriber<float>? _timelineRaidwide;
    private ICallGateSubscriber<float>? _predictedRaidwide;
    private ICallGateSubscriber<float>? _timelineTankBuster;
    private ICallGateSubscriber<float>? _predictedTankBuster;
    private ICallGateSubscriber<float>? _maxCastTime;

    public (long? RaidwideAtMs, bool HoldCasts, long? TankBusterAtMs, long? MaxCastTimeMs) Read(in CombatFrame frame)
    {
        if (frame.Encounter is not { DutyState: DutyState.InProgress, IsPvp: false } || !IsLoaded())
            return default;

        var holdCasts = Read(ref _movement, "BossMod.Movement.IsMoving") == true;
        var castTime = Read(ref _maxCastTime, "BossMod.Hints.MaxCastTime") * 1000f;
        // float.MaxValue 表示不限制，0 表示只允许瞬发。向下取整，避免放行超过时限的读条。
        long? maxCastTimeMs = castTime is >= 0 and < long.MaxValue
            ? (long)MathF.Floor(castTime.Value)
            : null;
        if (frame.Encounter.InCombat != true)
            return (null, holdCasts, null, maxCastTimeMs);

        var now = frame.Header.SampledAtMs;
        var raidwide = ImpactAt(now, Read(ref _timelineRaidwide, "BossMod.Timeline.NextRaidwideIn"),
            Read(ref _predictedRaidwide, "BossMod.Hints.NextRaidwideDamageIn"));
        var tankBuster = ImpactAt(now, Read(ref _timelineTankBuster, "BossMod.Timeline.NextTankbusterIn"),
            Read(ref _predictedTankBuster, "BossMod.Hints.NextTankbusterDamageIn"));
        return (raidwide, holdCasts, tankBuster, maxCastTimeMs);
    }

    private bool IsLoaded()
    {
        try
        {
            return plugins.InstalledPlugins?.Any(static plugin => plugin is { IsLoaded: true, InternalName: "BossModReborn" }) == true;
        }
        catch (Exception)
        {
            // 插件列表不可用时按未接入继续处理当前战斗帧。
            return false;
        }
    }

    private T? Read<T>(ref ICallGateSubscriber<T>? subscriber, string channel) where T : struct
    {
        try
        {
            subscriber ??= plugins.GetIpcSubscriber<T>(channel);
            return subscriber is { HasFunction: true } ? subscriber.InvokeFunc() : null;
        }
        catch (Exception)
        {
            // 插件重载、旧版缺接口或外部回调失败时，只丢弃这个提示。
            return null;
        }
    }

    private static long Normalize(float? seconds) =>
        seconds is > 0 and <= IncomingDamageMitigation.LeadMs / 1000f
            ? (long)Math.Round(seconds.Value * 1000d)
            : long.MaxValue;

    private static long? ImpactAt(long now, float? timeline, float? prediction)
    {
        var remaining = Math.Min(Normalize(timeline), Normalize(prediction));
        return remaining == long.MaxValue ? null : now + remaining;
    }
}
