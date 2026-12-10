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

    public (long? RaidwideAtMs, bool HoldCasts) Read(in CombatFrame frame)
    {
        if (frame.Encounter is not { DutyState: DutyState.InProgress, IsPvp: false } || !IsLoaded())
            return default;

        var holdCasts = Read(ref _movement, "BossMod.Movement.IsMoving") == true;
        if (frame.Encounter.InCombat != true)
            return (null, holdCasts);

        var timeline = Normalize(Read(ref _timelineRaidwide, "BossMod.Timeline.NextRaidwideIn"));
        var predicted = Normalize(Read(ref _predictedRaidwide, "BossMod.Hints.NextRaidwideDamageIn"));
        var nextRaidwide = Math.Min(timeline, predicted);
        return (nextRaidwide == long.MaxValue ? null : frame.Header.SampledAtMs + nextRaidwide, holdCasts);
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
}
