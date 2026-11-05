using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的单次续跑：从 t=0 按给定序列与 CRN 种子重放到战斗结束，取世界的期望伤害账
/// <see cref="SimulatedCombatWorld.TotalExpectedDamage"/> + <see cref="SimulatedCombatWorld.PartyBuffDamage"/>。
/// 期望值对相位不敏感（与训练评分同口径），同种子同序列逐位一致。
/// </summary>
internal static class LearnedCeilingRollout
{
    /// <summary>
    /// 续跑一次并返回价值。<paramref name="secondTarget"/> 由调用方按 `DirectWorldReplay.NeedsSecondTarget` 给定，
    /// 同一状态的所有候选必须用同一个值。
    /// </summary>
    public static double Value(FflogsReferenceSequence sequence, long? gcdMs, bool secondTarget, ulong seed)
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
        var world = capture.World
                    ?? throw new InvalidOperationException("the replay executed no row, so no world was observed");
        return world.TotalExpectedDamage + world.PartyBuffDamage;
    }
}
