using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 前瞻模型的战斗口径：这条副本有多长、DoT 落在哪条 3 秒网格上、命中率与信念是多少、队伍支援窗怎么给。
///
/// <para>
/// 口径是模型的**输入**而不是模型的推断：它必须与真实回放的世界逐项同源，否则"模型预测"
/// 与"世界结算"的差会变成一堆无法归因的残差。取值全部来自世界自己的事实
/// （<see cref="SimulatedCombatStats.Level100Base"/>、<c>ScenarioLandscape.DotPhaseMs</c>、
/// <see cref="SimulatedPartySpec"/>），不在这里另写一份"差不多"的常量。
/// </para>
/// </summary>
internal sealed record PriorityModelProfile(
    // 战斗结束时刻（毫秒）：模型只结算到这之前发生的伤害。
    long FightEndMs,
    // DoT 跳伤间隔；与世界的 `DefaultDotTickMs` 同源（3000）。
    long DotTickIntervalMs,
    // DoT 全局相位：世界用 `SetDotTickPhase` 把这把尺子的相位钉住的同一个数。
    long DotTickPhaseMs,
    // 基准暴击率／暴击倍率／直击率／直击倍率（未加发动率增益之前）。
    double CriticalHitRate,
    double CriticalHitMultiplier,
    double DirectHitRate,
    double DirectHitMultiplier,
    // 信念倍率。
    double DeterminationMultiplier,
    // DoT 速度倍率（只乘 DoT）。
    double DotSpeedMultiplier,
    // 队伍剖面：支援窗（×1.15）的周期与长度从这里读。
    SimulatedPartySpec Party,
    // 同一条 DoT 同时挂在几个敌对目标上（1 = 单目标）。
    //
    // 世界按"状态挂在具体目标上"结算：这条轴有小怪格时，诗人会把 DoT 分给主目标与小怪，
    // 两条 DoT 同时跳，总跳伤就是两倍。模型不区分是哪一个目标，只按口径把同一条 DoT 的跳伤
    // 乘上宿主数；宿主的 DoT 快照差异不在模型里（见报告的已知边界）。
    int DotHosts = 1)
{
    /// <summary>100 级基准属性 + 默认队伍剖面；<paramref name="dotPhaseMs"/> 与 DoT 宿主数由副本尺子给。</summary>
    public static PriorityModelProfile Default(long fightEndMs, long dotPhaseMs, int dotHosts = 1) =>
        FromStats(fightEndMs, dotPhaseMs, SimulatedCombatStats.Level100Base, SimulatedPartySpec.Default, dotHosts);

    /// <summary>按一份属性快照造口径：命中率三条与信念、DoT 速度都走世界那套换算。</summary>
    public static PriorityModelProfile FromStats(
        long fightEndMs,
        long dotPhaseMs,
        SimulatedCombatStats stats,
        SimulatedPartySpec party,
        int dotHosts = 1)
    {
        var rates = stats.ToHitRates();
        return new PriorityModelProfile(
            fightEndMs,
            SimulatedActionTiming.DefaultDotTickMs,
            NormalizePhase(dotPhaseMs, SimulatedActionTiming.DefaultDotTickMs),
            rates.CriticalHitRate,
            rates.CriticalHitMultiplier,
            rates.DirectHitRate,
            rates.DirectHitMultiplier,
            stats.DeterminationMultiplier,
            SimulatedCombatStats.DotSpeedMultiplier(stats.CriticalHit),
            party,
            Math.Max(1, dotHosts));
    }

    /// <summary>把相位规整到 <c>[0, interval)</c>：世界 <c>SetDotTickPhase</c> 的同一判据。</summary>
    public static long NormalizePhase(long phaseMs, long intervalMs)
    {
        if (intervalMs <= 0)
            return 0;
        var phase = phaseMs % intervalMs;
        return phase < 0 ? phase + intervalMs : phase;
    }

    /// <summary>
    /// 给定时刻的队伍支援窗倍率（1 或 <c>SupportFactor</c>）。
    ///
    /// <para>
    /// 与世界的 <c>PartySupportMultiplier</c> 同一判据：锚点是战斗开始（本模型约定战斗从 0 起算），
    /// 有绝对时刻表时按表判，否则按 <c>CycleMs</c> 的相位判。它只乘玩家的伤害。
    /// </para>
    /// </summary>
    public double PartySupportMultiplier(long atMs)
    {
        if (Party.SupportWindows is { Count: > 0 } table)
        {
            for (var index = 0; index < table.Count; index++)
            {
                if (atMs >= table[index].StartMs && atMs < table[index].EndMs)
                    return Party.SupportFactor;
            }

            return 1d;
        }

        if (Party.CycleMs <= 0)
            return 1d;

        var cycle = Party.CycleMs;
        var phase = ((atMs % cycle) + cycle) % cycle;
        var active = phase >= Party.SupportStartMs && phase < Party.SupportStartMs + Party.SupportDurationMs;
        return active ? Party.SupportFactor : 1d;
    }
}
