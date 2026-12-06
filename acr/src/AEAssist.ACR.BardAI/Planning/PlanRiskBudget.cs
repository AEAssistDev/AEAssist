namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 风险预算：已知伤害之后的存活余量，按声明的不确定性包络算。
///
/// <para>
/// 契约要求"模板里的治疗量是声明值，不是保证；风险预算按声明的不确定性包络算，不按乐观预期算"，
/// 所以每个输入都带一个"能差多少"，而不是点估计。它不是义务也不是禁令（<see cref="PlanConstraintKind.RiskBudget"/>
/// 两侧都为假），回答的是第三个问题："这个方案还撑得住吗"。三种处置完全不同：义务没完成 ⇒ 方案不合法；
/// 被禁令挡住 ⇒ 这个动作此刻不能选；风险超预算 ⇒ 方案可能可行，但要报风险，且不许把"按最好的情况算刚好够"当成"够"。
/// </para>
/// <para>
/// 未知一律按最坏处理：读不到治疗量或伤害时 <see cref="Evaluate"/> 返回 <see cref="PlanRiskVerdict.Unknown"/>，
/// 调用方必须把它当成"不能据此证明安全"，不是"应该没事"。
/// </para>
/// </summary>
public readonly record struct PlanRiskBudget
{
    /// <summary>当前 HP。</summary>
    public uint Hp { get; init; }

    /// <summary>已知即将到来的伤害总量（已经按最坏情况取的声明值）。未知为 -1。</summary>
    public long IncomingDamage { get; init; }

    /// <summary>声明能覆盖这段伤害的治疗/护盾总量。未知为 -1。</summary>
    public long DeclaredHealing { get; init; }

    /// <summary>
    /// 声明的不确定性包络（这是量的误差带，不涉及毫秒）：它从坏的方向扩张两个估计——
    /// 伤害按 <c>IncomingDamage + Envelope</c>、治疗按 <c>DeclaredHealing − Envelope</c>。
    /// 非负；为 0 表示"声明是精确的"，那是声明而不是默认——本类型没有"没给就是 0"的捷径，
    /// <see cref="Unknown"/> 会把两个量都置成未知。
    /// </summary>
    public long Envelope { get; init; }

    /// <summary>三个输入都读不到的风险预算。</summary>
    public static PlanRiskBudget Unknown { get; } = new()
    {
        Hp = 0,
        IncomingDamage = -1,
        DeclaredHealing = -1,
        Envelope = 0
    };

    /// <summary>构造一份全部已知的风险预算。</summary>
    public static PlanRiskBudget Create(uint hp, long incomingDamage, long declaredHealing, long envelope)
    {
        if (hp == 0 && incomingDamage <= 0 && declaredHealing <= 0)
            throw new ArgumentOutOfRangeException(nameof(hp), hp, "A known risk budget needs at least one non-zero input.");
        if (incomingDamage < 0)
            throw new ArgumentOutOfRangeException(nameof(incomingDamage), incomingDamage, "Known incoming damage cannot be negative; use Unknown when unreadable.");
        if (declaredHealing < 0)
            throw new ArgumentOutOfRangeException(nameof(declaredHealing), declaredHealing, "Known declared healing cannot be negative; use Unknown when unreadable.");
        if (envelope < 0)
            throw new ArgumentOutOfRangeException(nameof(envelope), envelope, "The uncertainty envelope is a non-negative width; it always widens toward the bad side.");

        return new() { Hp = hp, IncomingDamage = incomingDamage, DeclaredHealing = declaredHealing, Envelope = envelope };
    }

    /// <summary>这份预算是否够读（两个量都已知）。</summary>
    public readonly bool IsKnown => IncomingDamage >= 0 && DeclaredHealing >= 0;

    /// <summary>
    /// 按最坏情况算的剩余血量：<c>Hp − (伤害 + 包络) + (治疗 − 包络)</c>。
    /// 未已知时返回 <see cref="PlannerClock.UnknownMs"/>（用 long 表达"没有值"）。
    /// </summary>
    public readonly long WorstCaseRemainingHp => IsKnown
        ? Hp - (IncomingDamage + Envelope) + (DeclaredHealing - Envelope)
        : PlannerClock.UnknownMs;

    /// <summary>按最好情况算的剩余血量。只用于报告，不许拿它做可行性判定。</summary>
    public readonly long BestCaseRemainingHp => IsKnown
        ? Hp - IncomingDamage + DeclaredHealing
        : PlannerClock.UnknownMs;

    /// <summary>
    /// 判这份方案在生存上是否站得住。判据是最坏情况，不是最好情况，三档对应三种处置：
    /// <see cref="PlanRiskVerdict.Survives"/>（最坏情况仍活，可以继续）、
    /// <see cref="PlanRiskVerdict.AtRisk"/>（最好情况活、最坏情况死——这不是"活"，要报风险）、
    /// <see cref="PlanRiskVerdict.Dies"/>（最好情况也死，方案不可行）、
    /// <see cref="PlanRiskVerdict.Unknown"/>（读不到，不许当成"应该没事"）。
    /// </summary>
    public readonly PlanRiskVerdict Evaluate()
    {
        if (!IsKnown)
            return PlanRiskVerdict.Unknown;

        var worst = WorstCaseRemainingHp;
        if (worst > 0)
            return PlanRiskVerdict.Survives;

        var best = BestCaseRemainingHp;
        return best > 0 ? PlanRiskVerdict.AtRisk : PlanRiskVerdict.Dies;
    }
}
