using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.BlueMage;

/// <summary>青魔法师客户端量谱适配器：游戏侧无量谱槽位，<see cref="TryReadGauge"/> 恒返回 false。</summary>
public sealed class BlueMageJobClient : IJobClient
{
    public bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)
    {
        payload = default;
        return false;
    }

    public IReadOnlyList<JobGaugeBound> GaugeBounds => [];
    public IJobProbeTracker CreateProbeTracker() => new BlueMageProbeTracker();
    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        return false;
    }

    public IReadOnlyList<JobStatsDebugField> StatsDebugFields => [];
    public uint? RaiseActionId => 18317u;
}
