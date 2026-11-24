using AEAssist4.CombatRoutine.Ai.Planning;
namespace AEAssist.ACR.BardAI.Bard;

/// <summary>开关层的事实源：哪些动作算「爆发开关」。</summary>
/// <para>这一层写在核心里而不是留包里的 <c>BardActionTag.BurstCooldown</c>：标签是包决策空间的分类，规划内核看不见它；
/// 而「非爆发期这一发该不该进候选」是域层面的问题，必须在 <see cref="BardPlanningKernel"/> 里判。名单从事实表的形状推出来、不写死任何 id，避免两份名单分叉。</para>
/// <para>判据：零威力、能力技、给自己挂了状态、且那些状态不全是歌。100 级事实表里按这条形状恰好得到七个（101 / 107 / 118 / 25785 加三首歌），减去歌就是开关层的四个。</para>
/// <para>刻意不按「挂的状态是不是乘区」判：<c>107 barrage</c> 挂的 128 与 3862 都不在 <see cref="BardDamageModifiers"/> / <see cref="BardRateModifiers"/> 里，
/// 但它确实是爆发开关（下一发辉煌箭必暴击必直击）；按乘区筛会漏掉它，后果是非爆发期猛打纷乱箭。</para>
/// <para>歌不在这里：换歌由歌轴决定且会清诗心，塞进开关层会让一次开窗被迫同时决定歌。</para>
public static class BardBurstSwitches
{
    private static readonly uint[] SongStatuses = [2_216u, 2_217u, 2_218u];

    /// <summary>这个动作是否是爆发开关：零威力的能力技，给自己挂了至少一条状态，且这些状态不全是歌（全部是歌的属于歌轴）。</summary>
    /// <para>只看 <see cref="BardActionSpec.AppliedStatuses"/> 里目标是 <c>self</c> 的那些——挂到敌人身上的（DoT、裂伤）是行为策略层的事，与开窗无关。</para>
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

    /// <summary>这个动作开出来的窗至少要挂上哪些状态 id（开关层用它判断「窗是否已经在跑」）；非开关动作返回 0 条。</summary>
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
