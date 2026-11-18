using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **启发式裁剪的裁定**：把"本帧不该考虑的那几件合法动作"算出来，登记进裁剪 ledger。
///
/// <para>
/// 这里只有裁定，没有名单：恢复期锁哪三件由 <see cref="BardRecoveryController.CollectHeldBurstSwitches"/>
/// 回答，排班覆盖时剔哪些换歌、暂缓哪一件绝峰箭、窗头未交齐前扣住哪些动作分别由
/// <see cref="BardScheduler.CollectBlockedSongSwitches"/>、<see cref="BardScheduler.CollectHeldApex"/>、
/// <see cref="BardScheduler.CollectHeldBurstHead"/> 回答——三处都是改造前那条手写过滤的**同一个实现**，
/// 本类只是把它搬到决策面的统一入口上，
/// 于是"裁剪"这件事有唯一位置，也才可能在 <see cref="BardConstraintProfile"/> 里被整体关掉。
/// </para>
/// <para>
/// 裁剪与硬过滤的界线是**能不能被反驳**：这三件开关与换歌动作机制上完全合法、也确实打得出去，
/// 只是"现在不该轮到它"。所以它们进ledger（角色的 <see cref="BardConstraintRole.HeuristicPrune"/> 档），
/// 不进合法性——关掉这一档得到的必须是纯合法集，而不是"多出几张打不出去的动作"。
/// </para>
/// </summary>
public static class BardPruneRules
{
    /// <summary>算出本帧的裁剪项，填进ledger（先清空），返回登记条数。</summary>
    /// <param name="recovery">恢复控制器；null = 这一侧没有恢复期（离线工具/训练器不模拟死亡）。</param>
    /// <param name="scheduler">排班；null = 这一侧不做歌轴覆盖。</param>
    /// <param name="song">此刻正在唱的歌（歌轴覆盖判据与 <see cref="BardScheduler"/> 同一份事实）。</param>
    /// <param name="ragingRemainingMs">猛者剩余毫秒；0 = 没开。</param>
    /// <param name="ragingCooldownMs">猛者冷却剩余毫秒；0 = 已就绪。</param>
    /// <param name="ledger">裁剪 ledger。</param>
    public static int Collect(
        BardRecoveryController? recovery,
        BardScheduler? scheduler,
        BardSong song,
        long ragingRemainingMs,
        long ragingCooldownMs,
        BardConstraintLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ledger.Clear();

        Span<BardAction> buffer = stackalloc BardAction[BardConstraintLedger.Capacity];
        var written = 0;
        if (recovery is not null)
        {
            var count = recovery.CollectHeldBurstSwitches(buffer);
            written += Note(buffer[..count], BardConstraintTag.RecoveryBurstHold, ledger);
        }

        if (scheduler is not null)
        {
            var count = scheduler.CollectBlockedSongSwitches(song, buffer);
            written += Note(buffer[..count], BardConstraintTag.ScheduledSongSwitch, ledger);

            count = scheduler.CollectHeldApex(ragingRemainingMs, ragingCooldownMs, buffer);
            written += Note(buffer[..count], BardConstraintTag.ScheduledApexHold, ledger);

            count = scheduler.CollectHeldBurstHead(buffer);
            written += Note(buffer[..count], BardConstraintTag.ScheduledBurstHeadHold, ledger);
        }

        return written;
    }

    private static int Note(ReadOnlySpan<BardAction> actions, BardConstraintTag tag, BardConstraintLedger ledger)
    {
        var written = 0;
        foreach (var action in actions)
        {
            if (ledger.Add((int)BardActions.Of(action).CanonicalId, tag))
                written++;
        }

        return written;
    }
}
