using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 爆发开不出来就别开：离"整个场地打不到东西"不足一个爆发窗时，把团辅键压住。
///
/// <para>
/// <b>为什么要有这一条。</b> 团辅键（猛者/战斗之声/光明神）是一次性投入：开了就要在
/// 20 秒里把载荷与 GCD 都塞进去。如果时间轴声明 12 秒后全队目标都不可选中，那这 20 秒
/// 里有 8 秒白开——参考诗人的做法是**整轮往后挪**（FFLogs 20 份 m2s parse 的四轮团辅
/// 全部落在 123–127 / 244–248 / 393–403 / 513–526 秒，即每一段不可选中结束之后，
/// 没有任何一份在空档前 20 秒内开）。“打不完就推迟”比“能开就开”多赚一整轮。
/// </para>
/// <para>
/// <b>只在没有外部窗禁时生效。</b> 时间轴若已经声明了爆发允许段（<see cref="PlannerState.BurstWindowKnown"/>），
/// 那一段就是权威判据——写轴的人已经把不可选中段排除掉了，这里再叠一层只会把合法窗也压掉。
/// 本规则补的是"轴里没写允许段、只写了不可选中段"的自由战斗场景。
/// </para>
/// </summary>
public static class BardBurstDeferral
{
    /// <summary>
    /// 一个爆发窗的长度。与 `DirectiveFeatures.PartyBuffDurationMs`（20 000）同源：
    /// 三条团辅各自 15–20 秒，取最长的那个决定"要留多久才打得完"。
    /// </summary>
    public const long BurstLengthMs = 20_000;

    /// <summary>
    /// 接下来 <see cref="BurstLengthMs"/> 内是否会整段打不到目标。
    ///
    /// <para>
    /// 只认时间轴声明的 <see cref="PlanTimelineEventKind.UntargetableWindow"/>、只认可靠戳
    /// （<see cref="PlanFactStamp.IsReliable"/>），且只看严格在未来的起点——正在生效的窗
    /// 由各条既有的"能不能打"判据处理，不在这里重复。
    /// </para>
    /// </summary>
    public static bool ShouldDefer(in PlannerState state)
    {
        // 已经开着的窗不压：团辅正挂着，这时候压的是自己的载荷，不是团辅。
        if (state.InBurstWindow)
            return false;

        // 轴里写了允许段：那一段是权威判据，不再叠规则。
        if (state.BurstWindowKnown)
            return false;

        var earliest = long.MaxValue;
        for (var index = 0; index < state.TimelineEventCount; index++)
        {
            var slot = state.TimelineEvents[index];
            if (slot.Kind != PlanTimelineEventKind.UntargetableWindow || !slot.Stamp.IsReliable)
                continue;
            if (slot.AtMs <= state.NowMs)
                continue;
            if (slot.AtMs < earliest)
                earliest = slot.AtMs;
        }

        return earliest != long.MaxValue && earliest - state.NowMs < BurstLengthMs;
    }
}
