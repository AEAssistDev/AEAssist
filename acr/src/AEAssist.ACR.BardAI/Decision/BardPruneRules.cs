using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>启发式裁剪的裁定：把「本帧还不该考虑的那几件合法动作」算出来，登记进裁剪 ledger。</summary>
/// <para>这里只有裁定，没有名单：恢复期锁哪三件由 <see cref="BardRecoveryController.CollectHeldBurstSwitches"/> 回答，
/// 换歌、暂缓绝峰箭、窗头未交齐前扣住哪些动作分别由 <see cref="BardScheduler"/> 的三个 Collect 回答。</para>
/// <para>裁剪与硬过滤的界线是能不能被反驳：这些暂缓项机制上完全合法、也确实打得出去，只是「现在不该轮到它」。
/// 所以它们进 ledger（<see cref="BardConstraintRole.HeuristicPrune"/> 档），关掉这一档得到的必须是纯合法集。</para>
public static class BardPruneRules
{
    /// <summary>算出本帧的裁剪项，填进ledger（先清空），返回登记条数。</summary>
    /// <param name="recovery">恢复控制器；null = 这一侧没有恢复期（离线工具/训练器不模拟死亡）。</param>
    /// <param name="scheduler">排班；null = 这一侧不做歌轴覆盖。</param>
    /// <param name="song">此刻正在唱的歌（歌轴覆盖判据与 <see cref="BardScheduler"/> 同一份事实）。</param>
    /// <param name="ragingRemainingMs">猛者剩余毫秒；0 = 没开。</param>
    /// <param name="ragingCooldownMs">猛者冷却剩余毫秒；0 = 已就绪。</param>
    /// <param name="ledger">裁剪 ledger。</param>
    /// <param name="safetyForced">安全层这一拍判出的强制续期动作；null = 安全层不强制。</param>
    /// <param name="exempted">因安全层强制而放行的条数（诊断：扣留给安全层让了几次路）。</param>
    public static int Collect(
        BardRecoveryController? recovery,
        BardScheduler? scheduler,
        BardSong song,
        long ragingRemainingMs,
        long ragingCooldownMs,
        BardConstraintLedger ledger,
        BardAction? safetyForced,
        out int exempted)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ledger.Clear();
        exempted = 0;

        Span<BardAction> buffer = stackalloc BardAction[BardConstraintLedger.Capacity];
        var written = 0;
        if (recovery is not null)
        {
            var count = recovery.CollectHeldBurstSwitches(buffer);
            written += Note(buffer[..count], BardConstraintTag.RecoveryBurstHold, ledger, safetyForced, ref exempted);

            // 复活后按网格选定的第一首起唱之前，别的歌不在候选域里；第一首生效当帧解除。
            count = recovery.CollectRecoverySongSwitches(buffer);
            written += Note(buffer[..count], BardConstraintTag.RecoverySongHold, ledger, safetyForced, ref exempted);

            // 终章判据：尾声层数不够时按住这一发 Radiant Finale，留到下一团辅窗。
            count = recovery.CollectCodaHold(buffer);
            written += Note(buffer[..count], BardConstraintTag.RecoveryCodaHold, ledger, safetyForced, ref exempted);
        }

        if (scheduler is not null)
        {
            var count = scheduler.CollectBlockedSongSwitches(song, buffer);
            written += Note(buffer[..count], BardConstraintTag.ScheduledSongSwitch, ledger, safetyForced, ref exempted);

            count = scheduler.CollectHeldApex(ragingRemainingMs, ragingCooldownMs, buffer);
            written += Note(buffer[..count], BardConstraintTag.ScheduledApexHold, ledger, safetyForced, ref exempted);

            count = scheduler.CollectHeldBurstHead(buffer);
            written += Note(buffer[..count], BardConstraintTag.ScheduledBurstHeadHold, ledger, safetyForced, ref exempted);
        }

        return written;
    }

    // 登记一族裁剪；安全层要的那一发不登记。
    // 裁剪是「这一帧还不该轮到它」的启发式判断，安全层是「这一帧再不续就断了」的硬事实：两者对同一发给出相反结论时后者赢。
    // 否则那一发会被候选门剔出域，而安全层的改判只在域里找它——找不到就静默退回收益排序，DoT 断掉却没有任何读数。
    private static int Note(
        ReadOnlySpan<BardAction> actions,
        BardConstraintTag tag,
        BardConstraintLedger ledger,
        BardAction? safetyForced,
        ref int exempted)
    {
        var written = 0;
        foreach (var action in actions)
        {
            if (safetyForced == action)
            {
                exempted++;
                continue;
            }

            if (ledger.Add((int)BardActions.Of(action).CanonicalId, tag))
                written++;
        }

        return written;
    }
}
