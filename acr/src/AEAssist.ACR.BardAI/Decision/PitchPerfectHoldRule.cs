using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 完美音调（PP）的攒层判据：**默认生效的机制，不是可开关的策略数据**。
///
/// <para>
/// 事实：PP 的威力按诗心层数取 100 / 220 / 360（1 / 2 / ≥3 层），且它是直伤 oGCD，
/// <c>BardRewardModel.DirectRewardOf</c> 会乘全部增伤乘区。诗心由歌自己的 3 秒判定
/// （<c>BardMechanics.SongProcIntervalMs</c>）与九天连箭补层，一整首歌能拿到的层数是固定的；
/// 把同样的层数拆成多发 1 层交，与攒成少数几发 3 层交，后者每发档位更高而总发数更少——
/// 档位曲线是凸的（边际 120 → 140），所以集中兑现严格更值。
/// </para>
/// <para>
/// <b>为什么在候选生成这一层判，而不是裁剪 ledger</b>：裁剪发生在投影与候选生成之前，
/// 只拿得到观测层的三字段读数（层数 / 歌剩余 / GCD 剩余），看不见投影后的
/// <see cref="PlannerState"/>，更看不见这一发的档位威力与增伤倍率。这里拿到的是同一份
/// <see cref="PlannerState"/>，判据因此能直接用职业事实表回答「再攒一层还涨不涨威力」。
/// </para>
/// <para>
/// <b>为什么没有参数</b>：判据里的每一个量都是职业事实——到顶由
/// <see cref="BardDamageModel.PitchPerfectPotency"/> 的档位曲线给出、歌够不够长由
/// <c>SongProcIntervalMs</c> 给出、层数上限由 <c>BardMechanics.MaxRepertoireFor</c> 给出。
/// 把它们抄成可调标量只会再得到一份「默认关、没人读」的第二权威源；这个机制要么开着，要么没有。
/// </para>
/// <para>
/// <b>扣住不等于丢弃</b>：被扣住的那一发只是这一帧不进候选域，下一帧会重新判。
/// 到顶、歌快结束（切歌会清层数）、或目标不可打时一律放行，绝不把诗心攒到溢出或攒进切歌。
/// </para>
/// </summary>
public static class PitchPerfectHoldRule
{
    /// <summary>
    /// 此刻该不该把 PP 扣住攒层。<paramref name="state"/> 是投影后的规划状态，
    /// 与候选估值用的是同一份。
    /// </summary>
    public static bool ShouldHold(in PlannerState state)
    {
        // 没有歌就没有诗心来源；切歌会把层数清零，攒着必然白攒。
        var song = BardMechanics.SongOf(in state);
        if (song == 0)
            return false;

        var stacks = BardMechanics.GaugeOf(in state, PlanGaugeField.Repertoire);
        if (stacks <= 0)
            return false;

        // **到顶必交**：再吃一次判定也涨不了档位时，扣住只是在等溢出。
        // 档位曲线（100/220/360）与层数上限都从职业事实读，不写死「3」。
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
