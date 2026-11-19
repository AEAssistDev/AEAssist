using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Bard;

// 诗人真机读数面：从宿主给的量谱来源里读当前诗人量谱，装成契约载荷。
//
// 宿主只认识 `IJobClient`，不认识"诗人"。量谱钳位上界、WORLD 探针、时间轴字段、调试面板字段
// 都是诗人专属读数，所以它们的解释权在包里；宿主只提供通用入口。
public sealed class BardJobClient : IJobClient
{
    // 钳位上界：真机量谱接口偶发读出超过上限的值（2026-01 的 101 灵魂之声）。超上限说明
    // 读数与游戏状态错位，宿主要计数告警。字段名必须与 `IJobWorld.TryReadGaugeField` 的口径一致，
    // 宿主不再自己认识 `Repertoire`/`SoulVoice`。
    private static readonly JobGaugeBound[] Bounds =
    [
        new("Repertoire", 4),
        new("SoulVoice", 100),
    ];

    // 调试面板沿用现有 key：`song` / `repertoire` / `repertoireGcdMultiplier`。
    // 面板是给人看的，键改名等于改文档与用户的对照表，所以保持原样。
    private static readonly JobStatsDebugField[] DebugFields =
    [
        new("song", gauge => gauge.Bard is { } bard ? bard.ActiveSong.ToString() : null),
        new("repertoire", gauge => gauge.Bard is { } bard ? bard.Repertoire : null),
        new(
            "repertoireGcdMultiplier",
            gauge => gauge.Bard is { } bard
                ? bard.ActiveSong == BardSong.ArmysPaeon ? MathF.Max(0.84f, 1f - (0.04f * bard.Repertoire)) : 1f
                : null),
    ];

    /// <summary>读诗人量谱；装成 `JobGaugePayload`（SchemaVersion 固定 1）。</summary>
    public bool TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)
    {
        payload = new(JobGaugeKind.Bard, 1, source.Bard);
        return true;
    }

    /// <summary>钳位诊断的上界；宿主按字段名读同一份量谱再比较。</summary>
    public IReadOnlyList<JobGaugeBound> GaugeBounds => Bounds;

    /// <summary>每个探针实例一只 tracker：跨帧比较状态属于探针，不属于包。</summary>
    public IJobProbeTracker CreateProbeTracker() => new BardProbeTracker();

    /// <summary>时间轴 `jobGauge` 条件的字段解释。名字与量谱字段/探针口径一致。</summary>
    public bool TryReadTimelineField(in JobGaugePayload gauge, string field, out long value)
    {
        value = 0;
        if (gauge.Bard is not { } bard)
            return false;

        switch (field)
        {
            case "ActiveSong":
                value = (byte)bard.ActiveSong;
                return true;
            case "SongRemainingMs":
                value = bard.SongRemainingMs;
                return true;
            case "Repertoire":
                value = bard.Repertoire;
                return true;
            case "SoulVoice":
                value = bard.SoulVoice;
                return true;
            case "CodaCount":
                value = FrameQuery.CodaCount(in bard);
                return true;
            default:
                return false;
        }
    }

    /// <summary>调试面板的诗人字段。</summary>
    public IReadOnlyList<JobStatsDebugField> StatsDebugFields => DebugFields;
}
