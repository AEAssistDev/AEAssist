using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 完美音调的层数门：**诗心没攒满、又还来得及再攒一层时，这一发不进候选域**。
///
/// <para>
/// <b>为什么这不是第二套策略判据。</b>与 <see cref="BardSongCutGate"/>、<see cref="BardDotRefreshGate"/>
/// 同族：未满层的完美音调**完全合法**（玩家手按照样按得出），只是不该由规划器挑。
/// 判据放在候选域，不放 <see cref="BardPlanningKernel.IsLegal"/>——放进 `IsLegal` 会让内核说"非法"、
/// 世界说"合法"，世界一致性测试当场分叉。
/// </para>
///
/// <para>
/// <b>为什么满层才打。</b>完美音调吃掉**全部**诗心（事实表 <c>add repertoire −4</c>），
/// 而威力是分档的：1 层 100、2 层 220、3 层 360（见 <see cref="BardPotencyScalings.PotencyOf"/>）。
/// 2 层就交等于把"再等一拍就能多 140 威力"的那一拍白送掉；1 层交更是只拿 100。
/// 用户 2026-11-05 的原话："完美音调除非遇到要切歌，否则最好累计 3 层才用，收益最高。"
/// </para>
///
/// <para>
/// <b>实测缺口（2026-11-05，lindwurm）。</b>150 秒里 6 发完美音调有 5 发落在放浪神期内的
/// 2 层以下（38.7 / 41.7 / 45.7 / 48.2 / 50.7 秒），KPI 的 <c>resource-waste</c>
/// 逐发记着原因：<c>pitchPerfectLowRepertoire=11</c>、按层数分桶 <c>0/11/1/0</c>。
/// </para>
///
/// <para>
/// <b>"还来得及再攒一层"怎么判。</b>看歌自己的 3 秒判定节拍
/// （<see cref="BardSongCycle.MsToNextProcTick"/>）：下一拍若落在**这首歌被切掉之前**，
/// 就等它；落在之后（或这首歌已经没有下一拍）就现在交——那正是用户说的"除非要切歌"。
/// 判据只用周期算术与量谱，不预测那一拍给不给（那是 <see cref="BardMechanics.ProcPermille"/>
/// 的期望值，属于估值，不属于域）。
/// </para>
///
/// <para>
/// <b>读不到量谱时放行。</b>与其余各门同一条：离线夹具、教师、内核测试未必填
/// <see cref="PlanGaugeField.Repertoire"/>，"缺失"不能被当成 0 层。
/// </para>
/// </summary>
public static class BardPitchPerfectGate
{
    /// <summary>这一发要不要进候选域。</summary>
    /// <param name="state">规划状态。</param>
    /// <param name="spec">候选动作的规格。</param>
    public static bool ShouldOffer(in PlannerState state, in BardActionSpec spec)
    {
        // 不是完美音调 ⇒ 这门不管它。判据取事实表的形状（读诗心、吃诗心），
        // 不写死 7404：形状是"消耗诗心层数的能力技"，数据版本换 id 时这里跟着走。
        if (!ConsumesRepertoire(in spec))
            return true;

        if (!state.TryGetGauge(PlanGaugeField.Repertoire, out var repertoire))
            return true;

        var song = (BardSong)BardMechanics.SongOf(in state);
        var max = BardMechanics.MaxRepertoireFor((int)song);

        // 不是能存诗心的歌（贤者），或者已经满层：交给 IsLegal 与估值。
        if (max <= 0 || repertoire >= max)
            return true;

        // 读不到歌的剩余 ⇒ 不判。
        if (!state.TryGetGauge(PlanGaugeField.SongRemainingMs, out var songRemainingMs))
            return true;

        // 这首歌被切掉之前，下一拍还落得下吗？
        var toNextTick = BardSongCycle.MsToNextProcTick(songRemainingMs);
        var toCut = songRemainingMs - BardSongCycle.CutLeadMs(song, state.BurstCycleMs);

        // 已经过了该切的时刻、或者这首歌再没有下一拍 ⇒ 现在交，不要白等。
        if (toCut <= 0 || toNextTick == long.MaxValue)
            return true;

        // **战斗在这之前就结束**：攒下来的层数没有第二发兑现，等于把威力扔在场外。
        // 判据只看"已知且在将来的"终点（`PlannerClock.IsKnown` + 晚于当前时刻）：默认构造的结构体
        // `CombatEndMs` 是 0，那是"没有读数"而不是"上一秒就结束了"，与 `BardRewardModel` 的
        // "越过已知终点算 0 收益"同源，不另立一套时间语义。
        if (PlannerClock.IsKnown(state.CombatEndMs)
            && state.CombatEndMs > state.NowMs
            && state.NowMs + toNextTick >= state.CombatEndMs)
        {
            return true;
        }

        // 下一拍赶不上切歌点 ⇒ 现在交。
        return toNextTick > toCut;
    }

    /// <summary>
    /// 这一发是否消耗诗心（事实表里对 <c>repertoire</c> 有负向 <c>add</c>）。
    /// 只看形状，不看 id。
    /// </summary>
    private static bool ConsumesRepertoire(in BardActionSpec spec)
    {
        foreach (var effect in spec.GaugeEffects)
        {
            if (!string.Equals(effect.Kind, "add", StringComparison.Ordinal))
                continue;
            if (!string.Equals(effect.Field, "repertoire", StringComparison.Ordinal))
                continue;
            if (effect.Delta < 0)
                return true;
        }

        return false;
    }
}
