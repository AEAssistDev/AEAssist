namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// **打分窗口的准备**：把一个重放/求值用的状态裁到"这次打分要覆盖到哪里"，并**如实报出裁没裁**。
///
/// <para>
/// 契约原文是"`t = 当前观测时刻`、`h = min(t + planningHorizon, 已知真实战斗终点)`"，
/// 而 ① 是"**`h` 不是 CombatEnd**；不知道战斗何时结束就编码为 unknown/分布，不能设成 `h`"。
/// 这两句话合起来要求一件事：**打分必须在 `h` 处停，而 `h` 是不是真实终局必须能分辨**。
/// </para>
///
/// <para>
/// <b>为什么不能只是"不写 `CombatEndMs`"。</b> 试过那条路：`BardRewardModel.TerminalValue`
/// 在"战斗还会继续"时返回 `NaN`，于是每一个走到视界的末端都读不出分数，搜索连一个 incumbent
/// 都交不出来（实测 <c>PlanDeadlineSearchTests</c> 与 <c>PlanCheckpointTests</c> 共 10 条红）。
/// 这个内核**没有 `V(h)` 的估计**（统一 G+V 与"叶子 V 进比较"尚未接线），
/// 所以它只能在 `h` 处把分数收住，用"累计 + 区间剩余"当**下界**。
/// </para>
///
/// <para>
/// <b>于是这里把那个约定变成代码而不是默契：</b>
/// </para>
/// <list type="bullet">
/// <item><description>裁了（`h` 早于真实终点，或终点未知）⇒ 返回 <c>true</c>，
/// 并且**只在这个局部副本上**把 `CombatEndMs` 设成 `h`。分数因此是下界，
/// 调用方拿到 <c>true</c> 就必须把它当"下界之间的比较"报出去，不许说成"完整方案"。</description></item>
/// <item><description>没裁（真实终点已知且不晚于 `h`）⇒ 返回 <c>false</c>，
/// `CombatEndMs` 一动不动。分数是精确值：战斗真的在那里结束。</description></item>
/// </list>
///
/// <para>
/// 判据刻意用"<c>CombatEndMs</c> 是否已知且 ≤ `h`"而不是"`CombatEndMs == h`"：
/// 后来的 `PlanOracle.Solve` 会把 `CombatEndMs` 收成 `min(CombatEndMs, h)`，
/// 若只认相等，第二次经过这里就会把一次真实终局误报成截断。已知值可以来自时间轴的声明总长
/// （`Inferred`/`Estimated`）：那仍是"这一集到此为止"的声明，只是不是观测到的击杀时刻。
/// </para>
/// </summary>
public static class PlanScoringWindow
{
    /// <summary>
    /// 把 <paramref name="state"/> 的终点裁到 <paramref name="horizonMs"/>，返回**是否发生了截断**。
    ///
    /// <para>
    /// <paramref name="state"/> 必须按引用传入：这个裁剪只对"这一次打分"的局部副本有效，
    /// 不许写回任何跨帧保存的状态（那会让"我裁过"变成"战斗真的在那里结束"）。
    /// </para>
    /// </summary>
    /// <param name="state">打分用的状态副本（就地修改）。</param>
    /// <param name="horizonMs">这次打分的绝对视界。</param>
    /// <returns>
    /// <c>true</c> 表示分数只是下界：视界早于真实终点，或终点根本未知。
    /// </returns>
    public static bool Prepare(ref PlannerState state, long horizonMs)
    {
        if (!PlannerClock.IsKnown(horizonMs))
        {
            // 视界本身未知：连"到哪儿打分"都没定义。这不是截断，是调用方给错了参数；
            // 状态一动不动，让下游的 `HorizonScore` 自己报 NaN。
            return false;
        }

        if (PlannerClock.IsKnown(state.CombatEndMs) && state.CombatEndMs <= horizonMs)
        {
            // 已知终点就在视界之内或正好在视界上 —— 打分闭合在这个终点，不是下界。
            // 它可能是时间轴的**声明总长**（`Inferred`/`Estimated`，不是观测到的击杀）：本判据只看时刻，
            // 来源标注由时间轴事件承载（见 `BardTimelineProjection`）。
            return false;
        }

        state.CombatEndMs = horizonMs;
        return true;
    }
}
