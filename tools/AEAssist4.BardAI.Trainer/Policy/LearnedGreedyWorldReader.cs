using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// 从世界读出贪心打分的输入（只读，不改世界）：两条 DoT 的剩余跳数（<see cref="BardDotValuation.TicksLeft"/>，ceil，P0 口径）、
/// 快照倍率（从未观察到按 1.0）、当前增伤倍率、诗心、灵魂之声、纷乱箭（自身 status 128）。
/// </summary>
public static class LearnedGreedyWorldReader
{
    // 模拟玩家（自身）的对象 id：`SimulatedCombatWorld` 默认玩家为 1，自身状态挂在该 id 上。
    private const uint SelfObjectId = 1;

    // 纷乱箭状态 id（与 SimulatedActionSpec 的 OwnsStatus(128) 同一条件）。
    private const uint StraightShotStatusId = 128;

    /// <summary>读取主目标上的贪心输入。</summary>
    public static LearnedGreedyInputs Read(SimulatedCombatWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        var main = (uint)TrainingWorld.MainTargetObjectId;
        var caustic = Dot(world, BardStatusIds.CausticBite, main);
        var storm = Dot(world, BardStatusIds.Stormbite, main);
        var multiplier = world.CurrentDamageMultiplierFor(TrainingWorld.MainTargetObjectId);
        var status128 = world.TryGetStatus(StraightShotStatusId, SelfObjectId, out _);
        return new LearnedGreedyInputs(
            caustic.Ticks,
            storm.Ticks,
            caustic.Snapshot,
            storm.Snapshot,
            multiplier,
            world.Repertoire,
            world.SoulVoice,
            status128);
    }

    // 单条 DoT：不在场 = (0 跳, 快照 1.0)；在场 = (剩余跳数, 世界记录的快照倍率)。
    private static (int Ticks, float Snapshot) Dot(SimulatedCombatWorld world, uint statusId, uint target)
    {
        if (!world.TryGetStatus(statusId, target, out var remainingMs))
            return (0, 1f);
        var ticks = BardDotValuation.TicksLeft(remainingMs);
        var snapshot = world.TryGetStatusSnapshotMultiplier(statusId, target, out var multiplier) ? (float)multiplier : 1f;
        return (ticks, snapshot);
    }
}

