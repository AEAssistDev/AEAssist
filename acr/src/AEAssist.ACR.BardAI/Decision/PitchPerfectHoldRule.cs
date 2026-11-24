using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 完美音调（PP）的攒层判据：默认生效的机制，不是可开关的策略数据。
/// </summary>
/// <para>PP 威力按诗心层数取 100 / 220 / 360，档位曲线是凸的（边际 120 → 140），所以把同一首歌能拿到的层数集中兑现严格更值。</para>
/// <para>判据放在候选生成这一层而不是裁剪 ledger：这里拿到的是投影后的 <see cref="PlannerState"/>，能直接用职业事实表回答「再攒一层还涨不涨威力」。</para>
/// <para>判据里每个量都是职业事实（档位曲线、歌的判定周期、层数上限），不抄成可调标量。被扣住只是这一帧不进候选域，下一帧重判。</para>
/// <para>到顶、歌只剩一个判定周期（切歌会清层）、或目标不可打时一律放行，绝不把诗心攒到溢出或攒进切歌。</para>
public static class PitchPerfectHoldRule
{
    /// <summary>此刻该不该把 PP 扣住攒层；<paramref name="state"/> 是投影后的规划状态，与候选估值用的是同一份。</summary>
    public static bool ShouldHold(in PlannerState state)
    {
        // 没有歌就没有诗心来源；切歌会把层数清零，攒着必然白攒。
        var song = BardMechanics.SongOf(in state);
        if (song == 0)
            return false;

        var stacks = BardMechanics.GaugeOf(in state, PlanGaugeField.Repertoire);
        if (stacks <= 0)
            return false;

        // 到顶必交：再吃一次判定也涨不了档位时，扣住只是在等溢出。
        var cap = BardMechanics.MaxRepertoireFor(song);
        var next = Math.Min(stacks + 1, cap);
        if (BardDamageModel.PitchPerfectPotency(next) <= BardDamageModel.PitchPerfectPotency(stacks))
            return false;

        // 歌只剩一个判定周期时，下一次判定之后已经没有交出这一发的窗口——
        // 切歌会清层，必须在切之前兑现。
        var remaining = BardMechanics.GaugeOf(in state, PlanGaugeField.SongRemainingMs);
        if (remaining <= BardMechanics.SongProcIntervalMs)
            return false;

        // 目标不可选中时兑现不了伤害，攒层等于把这一发留到下一首歌里被清掉。
        if (state.EnemyCount <= 0 || !state.Enemies[0].IsActionable)
            return false;

        return true;
    }
}
