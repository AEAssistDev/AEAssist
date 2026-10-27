namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **单方类不可行证据的构造路径**：不需要冲突、不需要穷举，光看状态就能证明"这条路走不通"。
///
/// <para>
/// 契约把单方类分成五种。它们共同的形状是：**元凶是单方的一条事实**，
/// 而不是两个要求互相矛盾，也不是"全都不行"。所以每一族都必须点名那个元凶，
/// 而 <see cref="PlanResult.Validate"/> 会拒收匿名证据。
/// </para>
/// <para>
/// <b>本类型只报"看状态就能确定"的那些</b>，不猜。每一格的理由：
/// </para>
/// <list type="bullet">
/// <item><description><b><see cref="PlanInfeasibilityKind.TargetUnavailable"/></b>：
/// 需要一个敌对目标，而敌人表里没有任何可攻击的。这是**确定的**——域里所有对敌动作都不可用。</description></item>
/// <item><description><b><see cref="PlanInfeasibilityKind.SurvivalImpossible"/></b>：
/// 已死；或风险预算的**最好情况**都活不下来（<see cref="PlanRiskVerdict.Dies"/>）。
/// 注意 <see cref="PlanRiskVerdict.AtRisk"/> **不算**不可行——那是"要报风险"，不是"不行"。</description></item>
/// <item><description><b><see cref="PlanInfeasibilityKind.WindowTooShort"/></b>：
/// 战斗终点已经过去（<c>NowMs &gt;= CombatEndMs</c>）。</description></item>
/// <item><description><b><see cref="PlanInfeasibilityKind.ResourceUnreachable"/></b>：
/// **不做**。判它需要"这个动作要多少资源、视界内能不能凑齐"，而内核不知道资源恢复速率——
/// 猜一个速率会把"暂时打不了"报成"永远打不了"，那是假不可行。</description></item>
/// <item><description><b><see cref="PlanInfeasibilityKind.ObligationUnreachable"/></b>：
/// 由 <see cref="PlanObligationEvaluator.CollectMissedEvidence"/> 负责（它知道每条义务的窗口）。</description></item>
/// </list>
/// <para>
/// <b>三格"不做"是刻意的，不是遗漏。</b> 一个报不出准确理由的不可行比"预算耗尽"更糟：
/// 前者会让上层放弃一个可能可行的方案，而后者至少诚实地说"我没算完"。
/// </para>
/// </summary>
public static class PlanInfeasibilityReasoning
{
    /// <summary>
    /// 从状态里找一条"单方就能确定不可行"的理由。找到返回 <c>true</c> 并给出点名证据。
    ///
    /// <para>
    /// 按"最确定的先说"排序：死亡 → 战斗已结束 → 没有可攻击目标。
    /// 顺序有意义：三条同时成立时，先说**最根本**的那条（死了就不必谈目标）。
    /// </para>
    /// </summary>
    public static bool TryFindSinglePartyReason(
        in PlannerState state,
        in PlanRiskBudget risk,
        out PlanInfeasibilityEvidence evidence)
    {
        // ① 已死：一切动作都不会生效，也谈不上选哪个。
        if (state.IsDead)
        {
            evidence = PlanInfeasibilityEvidence.Single(
                PlanInfeasibilityKind.SurvivalImpossible,
                state.NowMs,
                PlanEvidenceParty.FromSubject(0, "player"),
                "the player is dead, so no action can become effective");
            return true;
        }

        // ② 风险预算"最好情况也活不下来" ⇒ 生存不可能。
        //    **`AtRisk` 不进来**：那是"要报风险"，不是"不行"。
        if (risk.Evaluate() == PlanRiskVerdict.Dies)
        {
            evidence = PlanInfeasibilityEvidence.Single(
                PlanInfeasibilityKind.SurvivalImpossible,
                state.NowMs,
                PlanEvidenceParty.FromSubject(0, "player"),
                "even the best case of the declared risk budget leaves no HP");
            return true;
        }

        // ③ 战斗终点已过：什么都不用排了。
        if (PlannerClock.IsKnown(state.CombatEndMs) && state.NowMs >= state.CombatEndMs)
        {
            evidence = PlanInfeasibilityEvidence.Single(
                PlanInfeasibilityKind.WindowTooShort,
                state.NowMs,
                PlanEvidenceParty.FromSubject((int)Math.Min(state.CombatEndMs, int.MaxValue), "combat-end"),
                "the combat end has already passed");
            return true;
        }

        // ④ **不再从"敌人不可攻击"推不可行。**
        //
        // 这里原本有一条 `EnemyCount > 0 && !AnyActionableEnemy ⇒ TargetUnavailable`。
        // 它被评审判为 blocker，理由是可构造的：**判据与结论之间没有蕴含关系**。
        //
        // "此刻所有敌人都不 `IsActionable`" 只是一个**片刻**的性质——FFXIV 里转阶段、读条、
        // 瞬移、无敌帧都会让它是真，而这些都是常态。而 `IsActionable` 还要求
        // `Stamp.IsReliable`，于是一次掉帧（观测退化成 `Estimated`）也会让它为真。
        //
        // 更要命的是它与"没有方案"无关：候选域里 28 个动作**不需要敌对目标**
        // （歌曲、自身 buff、团队减伤）。实测：敌人表为空时 oracle 给出 10 步可行方案
        // （score 1180），而在"敌人存在但此刻不可攻击"的同一个内核上，
        // **那份方案逐步重放全部合法且全部可应用**——同一个域、同一个搜索能力，结论却相反。
        //
        // 契约把 `Infeasible` 的后果写得很清楚：执行已声明的仲裁政策。为一个本来能跑通的方案
        // 触发仲裁，比"说不出话"糟得多。所以这一格**整段删除**，不做"降级成别的种类"——
        // 降级仍然是在没有蕴含关系的前提下报一个结论。
        //
        // 真正能证明"没有目标"的判据是**域空**（候选一个都没有），而那属于搜索的事：
        // 域空时 oracle 会走到它自己的穷举/预算出口，那里有正确的语义。


        evidence = default;
        return false;
    }

    private static bool AnyActionableEnemy(in PlannerState state)
    {
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].IsActionable)
                return true;
        }

        return false;
    }
}
