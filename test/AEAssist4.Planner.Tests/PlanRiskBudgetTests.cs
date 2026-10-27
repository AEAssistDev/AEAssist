using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **风险预算**：按声明的不确定性包络算，不按乐观预期算。
///
/// <para>
/// 契约（<c>planner-v1.md</c> 固定团队模板）原文："生存假设：模板里的治疗量是**声明值**，
/// 不是保证；风险预算按声明的不确定性包络算，**不按乐观预期算**。"
/// </para>
/// <para>
/// 这一组守四件事：① 包络只往坏的方向扩（伤害加、治疗减）；
/// ② <see cref="PlanRiskVerdict.AtRisk"/> 这一档存在且不被当成安全；
/// ③ 未知不猜测；④ 只有 <see cref="PlanRiskVerdict.Survives"/> 能当安全证据。
/// </para>
/// <para>
/// 判据一律是**手算的绝对值**：手算错了测试就该红，而不是"两次调用相等"。
/// </para>
/// </summary>
public sealed class PlanRiskBudgetTests
{
    /// <summary>
    /// **包络同时加在伤害上、从治疗里扣掉**，两个方向都朝坏的一侧。
    ///
    /// <para>
    /// 手算：HP 10 000、伤害 4 000、治疗 1 000、包络 500。
    /// 最坏 = <c>10 000 − (4 000 + 500) + (1 000 − 500) = 6 000</c>；
    /// 最好 = <c>10 000 − 4 000 + 1 000 = 7 000</c>。
    /// </para>
    /// <para>
    /// 只把包络加一边（或干脆忽略）会得到 6 500 / 7 000 之类的数——那些数看起来都合理，
    /// 所以这条测试必须写死两个绝对值。
    /// </para>
    /// </summary>
    [Fact]
    public void TheEnvelopeWidensTowardTheBadSideOnly()
    {
        var budget = PlanRiskBudget.Create(hp: 10_000, incomingDamage: 4_000, declaredHealing: 1_000, envelope: 500);

        Assert.Equal(6_000, budget.WorstCaseRemainingHp);
        Assert.Equal(7_000, budget.BestCaseRemainingHp);
        Assert.Equal(PlanRiskVerdict.Survives, budget.Evaluate());

        // 包络为 0（声明是精确的）时两个口径相等。
        var exact = PlanRiskBudget.Create(hp: 10_000, incomingDamage: 4_000, declaredHealing: 1_000, envelope: 0);
        Assert.Equal(7_000, exact.WorstCaseRemainingHp);
        Assert.Equal(7_000, exact.BestCaseRemainingHp);
    }

    /// <summary>
    /// **"最好情况下活、最坏情况下死"是一档独立的结论，不是"活"。**
    ///
    /// <para>
    /// 手算：HP 5 000、伤害 4 000、治疗 0、包络 1 500。
    /// 最坏 = <c>5 000 − 5 500 + (0 − 1 500) = −2 000</c>（死）；
    /// 最好 = <c>5 000 − 4 000 = 1 000</c>（活）⇒ <see cref="PlanRiskVerdict.AtRisk"/>。
    /// </para>
    /// <para>
    /// 这一档被归到"活"会让方案在"刚好够"的假设下放行；被归到"死"又会在明明有戏时毙掉。
    /// 它的正确处置是报风险——继续搜，但不许当"已证明安全"。
    /// </para>
    /// </summary>
    [Fact]
    public void AtRiskIsItsOwnVerdictAndNeverCountsAsSafe()
    {
        var budget = PlanRiskBudget.Create(hp: 5_000, incomingDamage: 4_000, declaredHealing: 0, envelope: 1_500);

        Assert.Equal(-2_000, budget.WorstCaseRemainingHp);
        Assert.Equal(1_000, budget.BestCaseRemainingHp);
        Assert.Equal(PlanRiskVerdict.AtRisk, budget.Evaluate());

        // **不许当安全证据。**
        Assert.False(budget.CountsAsSafeEvidence);
    }

    /// <summary>
    /// **最好情况下也死 ⇒ Dies。** 与 <see cref="PlanRiskVerdict.AtRisk"/> 必须分得开。
    ///
    /// <para>
    /// 手算：HP 1 000、伤害 4 000、治疗 0、包络 0。
    /// 最坏 = 最好 = <c>1 000 − 4 000 = −3 000</c> ⇒ <see cref="PlanRiskVerdict.Dies"/>。
    /// </para>
    /// </summary>
    [Fact]
    public void DiesWhenEvenTheBestCaseFails()
    {
        var budget = PlanRiskBudget.Create(hp: 1_000, incomingDamage: 4_000, declaredHealing: 0, envelope: 0);
        Assert.Equal(-3_000, budget.BestCaseRemainingHp);
        Assert.Equal(PlanRiskVerdict.Dies, budget.Evaluate());
        Assert.False(budget.CountsAsSafeEvidence);

        // 恰好为 0（撑到但一点不剩）按"死"算：<c>&gt; 0</c> 才是活。
        var exactlyZero = PlanRiskBudget.Create(hp: 4_000, incomingDamage: 4_000, declaredHealing: 0, envelope: 0);
        Assert.Equal(0, exactlyZero.BestCaseRemainingHp);
        Assert.Equal(PlanRiskVerdict.Dies, exactlyZero.Evaluate());
    }

    /// <summary>
    /// **读不到就是 <see cref="PlanRiskVerdict.Unknown"/>，不猜。**
    ///
    /// <para>
    /// 只给 HP（不知道要来多少伤害、也不知道有多少治疗）时，任何"应该没事"的结论都是赌博。
    /// 契约第 106 行对同一件事有明文："解禁时刻未知时规划器必须报风险，不许猜一个时刻。"
    /// </para>
    /// <para>
    /// 判据同时查两个方向：<see cref="PlanRiskBudget.Unknown"/> 必须报 Unknown，
    /// 且**不许**被任何一方归到 Survives / AtRisk / Dies 里。
    /// </para>
    /// </summary>
    [Fact]
    public void UnknownInputsProduceUnknownNotAnOptimisticVerdict()
    {
        Assert.False(PlanRiskBudget.Unknown.IsKnown);
        Assert.Equal(PlanRiskVerdict.Unknown, PlanRiskBudget.Unknown.Evaluate());
        Assert.False(PlanRiskBudget.Unknown.CountsAsSafeEvidence);

        // 剩余血量在未知时是"没有值"，不是 0、不是负数。
        Assert.Equal(PlannerClock.UnknownMs, PlanRiskBudget.Unknown.WorstCaseRemainingHp);
        Assert.Equal(PlannerClock.UnknownMs, PlanRiskBudget.Unknown.BestCaseRemainingHp);

        // 只有一半已知（有伤害、没治疗）也是未知：缺一个就不能算。
        var halfKnown = new PlanRiskBudget { Hp = 10_000, IncomingDamage = 1_000, DeclaredHealing = -1, Envelope = 0 };
        Assert.False(halfKnown.IsKnown);
        Assert.Equal(PlanRiskVerdict.Unknown, halfKnown.Evaluate());
    }

    /// <summary>
    /// **构造器拒绝"看起来像读数"的默认值**：负数伤害/治疗、负包络都必须抛。
    ///
    /// <para>
    /// 理由与 <see cref="PlanDotSnapshot.Lock"/> 同源：把 0 或负数填进去会得到一个
    /// "看起来正常的读数"，而它其实是没人给过值。宁可抛，让调用方显式写
    /// <see cref="PlanRiskBudget.Unknown"/>。
    /// </para>
    /// </summary>
    [Fact]
    public void CreateRejectsImplausibleInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PlanRiskBudget.Create(hp: 1_000, incomingDamage: -1, declaredHealing: 0, envelope: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PlanRiskBudget.Create(hp: 1_000, incomingDamage: 0, declaredHealing: -1, envelope: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PlanRiskBudget.Create(hp: 1_000, incomingDamage: 0, declaredHealing: 0, envelope: -1));

        // 三个量全 0 也拒绝：那不是"零风险"，是"没填"。
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PlanRiskBudget.Create(hp: 0, incomingDamage: 0, declaredHealing: 0, envelope: 0));
    }

    /// <summary>
    /// **`RiskBudget` 不进义务表。** 它既不是"必须做"也不是"不许做"。
    ///
    /// <para>
    /// 这条与 <c>PlanObligationTests.RiskBudgetIsNotAnObligation</c> 互补：
    /// 那条钉种类分类，这条钉"风险有自己的判定面，不共用义务的"。
    /// 把风险塞进义务表会让"风险超预算"与"义务没完成"在状态上同形，
    /// 而前者是接受一个已知风险、后者是方案不合法。
    /// </para>
    /// </summary>
    [Fact]
    public void RiskBudgetHasItsOwnVerdictSurfaceNotTheObligationTable()
    {
        Assert.True(PlanConstraintKind.RiskBudget.IsNeitherKind());

        // 风险结论是四档，与义务的四档（Pending/Triggered/Satisfied/Missed）**不是同一套**：
        // 前者回答"撑不撑得住"，后者回答"做完了没有"。
        Assert.Equal(4, Enum.GetValues<PlanRiskVerdict>().Length);
        Assert.NotEqual(
            Enum.GetNames<PlanRiskVerdict>().Length,
            Enum.GetNames<PlanObligationState>().Length + 1);
    }
}
