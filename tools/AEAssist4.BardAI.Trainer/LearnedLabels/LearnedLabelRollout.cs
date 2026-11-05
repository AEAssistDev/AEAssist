using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 续跑：把已截到同步点的序列按 CRN 种子重放，读世界的伤害账与遗留资源。
/// 与 <see cref="LearnedCeilingRollout"/> 的区别：同步点由调用方截断（不是整场），并同时返回 SV / Repertoire。
/// 没有任何行被执行时（世界从未出现）返回零价值。
/// </summary>
internal static class LearnedLabelRollout
{
    /// <summary>续跑一次。<paramref name="sequence"/> 应已用 <see cref="LearnedLabelSyncPoint.Truncate"/> 截到同步点。</summary>
    public static LearnedLabelRolloutOutcome Run(FflogsReferenceSequence sequence, long? gcdMs, bool secondTarget, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        var capture = new LearnedCeilingWorldCapture();
        DirectWorldReplay.Run(
            sequence,
            FightSchedule.Free,
            gcdDurationMs: gcdMs,
            dotPhaseMs: 0,
            stepMs: 10,
            secondTarget: secondTarget,
            observer: capture,
            procSeed: seed);
        var world = capture.World;
        if (world is null)
            return new LearnedLabelRolloutOutcome(0d, 0, 0);
        return new LearnedLabelRolloutOutcome(
            world.TotalExpectedDamage + world.PartyBuffDamage,
            world.SoulVoice,
            world.Repertoire);
    }
}
