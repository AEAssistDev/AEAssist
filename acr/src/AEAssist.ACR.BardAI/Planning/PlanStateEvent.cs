namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一次结算产生的状态事件：世界或纯机制真正落账的那一条变化。
///
/// <para>
/// 需要它是因为一次转移只返回 <c>nextState</c> 与一个区间标量时，"这 3 秒里到底发生了什么"完全不可读：
/// 同一个 <c>+15</c> 可能来自 DoT 跳了两跳，也可能来自换歌加了一层诗心。身份是 <c>(Epoch, Sequence)</c> 而不是内容——
/// 两跳 DoT 在同一毫秒、打同一个目标、数值相同仍是两条事件，按内容去重会把合法的同刻 AoE 多目标打成一条；
/// 而重放同一次结算两次会得到相同身份，于是"只入账一次"有了机械判据。同刻全序由 <see cref="PlanEventKey"/> 决定，
/// 不由插入顺序决定。不用 <c>record struct</c>：事件要能进 <see cref="Span{T}"/> 且数量以千计，合成出来的
/// <c>Equals</c>/<c>GetHashCode</c> 既没人用又拖慢热路径，相等性只按身份判（<see cref="SameIdentityAs"/>）。
/// </para>
/// </summary>
public readonly struct PlanStateEvent
{
    /// <summary>构造一条状态事件。</summary>
    public PlanStateEvent(
        int epoch,
        int sequence,
        in PlanEventKey key,
        PlanEventEffect effect,
        PlanTargetId target,
        int causeId,
        long attemptId,
        float amount,
        long amountMs,
        PlanFactStamp stamp)
    {
        Epoch = epoch;
        Sequence = sequence;
        Key = key;
        Effect = effect;
        Target = target;
        CauseId = causeId;
        AttemptId = attemptId;
        Amount = amount;
        AmountMs = amountMs;
        Stamp = stamp;
    }

    /// <summary>结算 epoch：同一次 <c>Advance</c>/<c>Apply</c> 发出的所有事件共享它。</summary>
    public int Epoch { get; }

    /// <summary>epoch 内序号：从 1 起单调递增，跨 epoch 重置。</summary>
    public int Sequence { get; }

    /// <summary>同刻全序键（时刻 + 事件种类 + 来源序）。</summary>
    public PlanEventKey Key { get; }

    /// <summary>数值效果类别。</summary>
    public PlanEventEffect Effect { get; }

    /// <summary>作用的目标分身。<see cref="PlanTargetId.None"/> 表示不针对具体敌人（自身/全局）。</summary>
    public PlanTargetId Target { get; }

    /// <summary>
    /// 因果 id：<see cref="PlanEventEffect.Damage"/> 时是动作 id，<see cref="PlanEventEffect.DotTick"/> 时是状态 id
    /// （DoT 是挂在目标上的状态按时跳，不是某次动作发出的），<see cref="PlanEventEffect.None"/> 时为 0。
    /// </summary>
    public int CauseId { get; }

    /// <summary>因果尝试号：这次事件归属哪一次投递/尝试；<see cref="PlannerClock.UnknownMs"/> 表示环境事件。</summary>
    public long AttemptId { get; }

    /// <summary>数值：伤害量或层数变化量，按 <see cref="Effect"/> 解释。</summary>
    public float Amount { get; }

    /// <summary>时长：施加/到期的剩余时长，或恢复的那一层间隔，按 <see cref="Effect"/> 解释。</summary>
    public long AmountMs { get; }

    /// <summary>证据来源与可信度。未知来源绝不能写成"测得的 0"。</summary>
    public PlanFactStamp Stamp { get; }

    /// <summary>事件身份相同：同 epoch 同序号。这是"只入账一次"的唯一判据，不要用内容比较代替。</summary>
    public bool SameIdentityAs(in PlanStateEvent other) =>
        Epoch == other.Epoch && Sequence == other.Sequence;

    /// <summary>诊断用的短串（英文，符合 AEAS0001）。</summary>
    public override string ToString() =>
        $"e{Epoch}#{Sequence} {Key} {Effect} cause={CauseId} target={Target} amount={Amount} ms={AmountMs}";
}
