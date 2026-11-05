using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0-④ 一次直接重放的全部可比读数：世界结果（攻击记录、伤害日志、状态时间轴、排队发）加逐行状态探针。
/// 固定使用 `FightSchedule.Free` 与 `stepMs: 10`，与 R 读数（`RReadParseRunner`）同口径。
/// </summary>
public sealed record PrefixReplayRun(DirectWorldReplay.Result Result, IReadOnlyList<ReplayStateRow> Rows)
{
    /// <summary>从零开始重放一份 parse（可以是截断后的前缀）。</summary>
    public static PrefixReplayRun Execute(FflogsReferenceSequence parse, long? gcdDurationMs)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var probe = new ReplayStateProbe();
        var result = DirectWorldReplay.Run(
            parse,
            FightSchedule.Free,
            gcdDurationMs: gcdDurationMs,
            dotPhaseMs: 0,
            stepMs: 10,
            statusTimeline: true,
            observer: probe);
        return new PrefixReplayRun(result, probe.Rows);
    }
}
