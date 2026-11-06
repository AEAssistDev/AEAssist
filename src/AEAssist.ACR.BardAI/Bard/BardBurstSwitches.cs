using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// **开关层**（用户 2026-11-03 的第 ① 条：策略分两层，第一层决定爆发窗的进出时机，
/// 第二层才是行为策略）的唯一事实源：哪些动作算"爆发开关"。
///
/// <para>
/// **为什么这一层要写在核心里、而不是留在包的 <c>BardActionTag.BurstCooldown</c>**
/// </para>
/// <para>
/// 标签是包的决策空间里的分类，规划内核（<c>AEAssist4.CombatRoutine.Ai.Planning</c>）看不见它；
/// 而"非爆发期这一发该不该进候选"是一条**域**层面的问题，必须在
/// <see cref="BardPlanningKernel"/> 里判——那正是内核能管、包不能管的地方。
/// 两份名单若并存会导致分叉，所以这里不复制
/// "哪些 id 是开关"这张表：名单从**事实表的形状**推出来，不写死任何 id。
/// </para>
///
/// <para>
/// **判据：零威力的能力技，且给自己挂了状态，且那些状态不全是歌**
/// </para>
/// <para>
/// 用户的原话是"在不进入爆发时，对于诗人来说，放浪神/双 buff/猛者/纷乱等技能是不会使用的"。
/// 把这些动作在事实表里摊开会发现它们的形状完全一致：<b>威力 0</b>（自身不造成伤害）、
/// <b>能力技</b>、<b><c>AppliedStatuses</c> 全部指向 <c>self</c></b>。按这条形状筛，
/// 100 级事实表里恰好得到七个：`101 raging-strikes`、`107 barrage`、`118 battle-voice`、
/// `25785 radiant-finale`，以及三首歌 `114 mages-ballad` / `116 armys-paeon` / `3559 wanderers-minuet`。
/// <b>减去歌就是开关层的四个</b>。
/// </para>
/// <para>
/// **刻意不按"挂的状态是不是乘区"来判**：`107 barrage` 挂的是 128 与 3862（辉煌箭的 proc），
/// 两条都<b>不</b>出现在 <see cref="BardDamageModifiers"/> / <see cref="BardRateModifiers"/> 里，
/// 但它确实是爆发开关（下一发辉煌箭必暴击必直击）。按"是不是乘区"筛会漏掉它，
/// 而漏掉它的后果是非爆发期猛打纷乱箭——正是用户说要剪掉的那种行为。
/// </para>
///
/// <para>
/// **歌不在这里**：三首歌同样满足上面的形状，但它们"什么时候换"由歌轴
/// （<c>BardSongPlan</c>）决定，且换歌清诗心——把它塞进开关层会让
/// 一次开窗被迫同时决定歌，两件事的代价混进同一个判据。开关层只回答"爆发窗到了没有"。
/// </para>
/// </summary>
public static class BardBurstSwitches
{
    private static readonly uint[] SongStatuses = [2_216u, 2_217u, 2_218u];

    /// <summary>
    /// 这个动作是否是**爆发开关**：零威力的能力技，给自己挂了至少一条状态，
    /// 且这些状态不全是歌（全部是歌的属于歌轴）。
    ///
    /// <para>
    /// 只看 <see cref="BardActionSpec.AppliedStatuses"/> 里目标是 <c>self</c> 的那些——
    /// 挂到敌人身上的（DoT、裂伤）是行为策略层的事，与开窗无关。
    /// </para>
    /// </summary>
    /// <param name="spec">内核侧动作规格。</param>
    public static bool IsSwitch(in BardActionSpec spec)
    {
        if (spec.Kind == PlanActionKind.Gcd || spec.Potency > 0f)
            return false;

        var hasSelfStatus = false;
        var hasNonSongStatus = false;
        foreach (var applied in spec.AppliedStatuses)
        {
            if (!string.Equals(applied.Side, "self", StringComparison.Ordinal))
                continue;
            hasSelfStatus = true;
            if (!IsSongStatus(applied.StatusId))
                hasNonSongStatus = true;
        }

        return hasSelfStatus && hasNonSongStatus;
    }

    /// <summary>
    /// 这个动作开出来的窗**至少要挂上**哪些状态 id（开关层用它判断"窗是否已经在跑"）。
    /// 非开关动作返回 0 条。
    /// </summary>
    /// <param name="spec">内核侧动作规格。</param>
    /// <param name="destination">写入目标；长度不足时只写前若干条。</param>
    /// <returns>写入的条数。</returns>
    public static int StatusesOf(in BardActionSpec spec, Span<uint> destination)
    {
        if (!IsSwitch(in spec))
            return 0;

        var written = 0;
        foreach (var applied in spec.AppliedStatuses)
        {
            if (written >= destination.Length)
                break;
            if (!string.Equals(applied.Side, "self", StringComparison.Ordinal))
                continue;
            if (IsSongStatus(applied.StatusId))
                continue;
            destination[written++] = applied.StatusId;
        }

        return written;
    }

    /// <summary>这个状态 id 是不是三首歌之一（2216 放浪神 / 2217 贤者 / 2218 军神）。</summary>
    /// <param name="statusId">状态 id。</param>
    public static bool IsSongStatus(uint statusId)
    {
        foreach (var song in SongStatuses)
        {
            if (song == statusId)
                return true;
        }

        return false;
    }
}
