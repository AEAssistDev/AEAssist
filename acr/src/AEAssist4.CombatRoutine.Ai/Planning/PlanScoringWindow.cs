namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 打分窗口的准备：把一个重放/求值用的状态裁到"这次打分要覆盖到哪里"，并如实报出裁没裁。
///
/// <para>
/// 契约要求 <c>h = min(t + planningHorizon, 已知真实战斗终点)</c>，且 <c>h</c> 不是 CombatEnd、
/// 不知道终点就编码为 unknown。于是打分必须在 <c>h</c> 处停，而 <c>h</c> 是不是真实终局必须能分辨：
/// 只"不写 <c>CombatEndMs</c>"不行，奖励模型的终局值在"战斗还会继续"时返回 NaN，
/// 每个走到视界末端的路径都会撞上它，搜索连一个 incumbent 都交不出来。本内核没有 <c>V(h)</c> 的估计，
/// 所以只能在 <c>h</c> 处把分数收住，用"累计 + 区间剩余"当下界。
/// </para>
/// <para>
/// 判据用"<c>CombatEndMs</c> 是否已知且 ≤ <c>h</c>"而不是"<c>CombatEndMs == h</c>"：<c>PlanOracle.Solve</c> 会把
/// <c>CombatEndMs</c> 收成 <c>min(CombatEndMs, h)</c>，只认相等会把第二次经过的真实终局误报成截断。
/// 已知终点可以来自时间轴声明的总长（<c>Inferred</c>/<c>Estimated</c>）：那仍是"这一集到此为止"的声明。
/// </para>
/// </summary>
public static class PlanScoringWindow
{
    /// <summary>
    /// 把 <paramref name="state"/> 的终点裁到 <paramref name="horizonMs"/>，返回是否发生了截断。
    /// 裁了（<c>h</c> 早于真实终点，或终点未知）⇒ true，且只在这次打分的局部副本上把 <c>CombatEndMs</c> 设成
    /// <c>h</c>，分数只是下界，调用方必须按"下界之间的比较"报出去；没裁 ⇒ false，分数是精确值。
    /// <paramref name="state"/> 按引用传入，因为裁剪不许写回任何跨帧保存的状态（那会让"我裁过"变成"战斗真的在那里结束"）。
    /// </summary>
    /// <param name="state">打分用的状态副本（就地修改）。</param>
    /// <param name="horizonMs">这次打分的绝对视界。</param>
    /// <returns><c>true</c> 表示分数只是下界：视界早于真实终点，或终点根本未知。</returns>
    public static bool Prepare(ref PlannerState state, long horizonMs)
    {
        if (!PlannerClock.IsKnown(horizonMs))
        {
            // 视界未知：连"到哪儿打分"都没定义。这不是截断，是调用方给错了参数；状态一动不动，让下游自己报 NaN。
            return false;
        }

        if (PlannerClock.IsKnown(state.CombatEndMs) && state.CombatEndMs <= horizonMs)
        {
            // 已知终点就在视界之内或正好在视界上 —— 打分闭合在这个终点，不是下界。
            // 它可能是时间轴的声明总长（本判据只看时刻，来源标注由时间轴事件承载）。
            return false;
        }

        state.CombatEndMs = horizonMs;
        return true;
    }
}
