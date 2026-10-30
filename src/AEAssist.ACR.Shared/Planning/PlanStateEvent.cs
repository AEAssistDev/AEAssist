namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一次结算产生的**状态事件**：世界或纯机制真正落账的那一条变化
/// （<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.2）。
///
/// <para>
/// <b>为什么需要它。</b>今天的一次转移只返回 <c>nextState</c> 与一个区间标量
/// <c>RewardOfTransition</c>；"这 3 秒里到底发生了什么"完全不可读。于是
/// 同一个 <c>+15</c> 可能来自"挂上的 DoT 跳了两跳"，也可能来自"歌换了、诗心加了一层"，
/// 而判据无从区分。§4.2 要求"事件含 epoch/序号/来源/目标分身/因果/时刻/效果类别/数值/证据来源，
/// 同一事件只入账一次"——本类型就是那条事件的载体。
/// </para>
/// <para>
/// <b>身份是 (Epoch, Sequence)，不是内容。</b>两跳 DoT 在同一毫秒、打同一个目标、数值相同，
/// 语义上仍是两条事件；按内容去重会把合法的同刻 AoE 多目标打成一条。
/// 反之重放同一次结算两次，(Epoch, Sequence) 相同——于是"只入账一次"有了机械判据，
/// 不需要靠时间戳去猜（§3.2 对采集侧也冻结了同一条纪律）。
/// </para>
/// <para>
/// <b>同刻全序由 <see cref="PlanEventKey"/> 决定</b>，不由插入顺序决定。§4.2 原话是
/// "同时刻全序由外部证据决定，并测边界前 1ms/恰好/后 1ms"。
/// </para>
/// <para>
/// <b>为什么不用 <c>record struct</c>。</b>事件要能进 <see cref="Span{T}"/> 且数量以千计，
/// 逐条合成 <c>Equals</c>/<c>GetHashCode</c>/<c>ToString</c> 既没人用也会拖慢热路径；
/// 相等性只按身份判，由 <see cref="SameIdentityAs"/> 显式表达。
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

    /// <summary>结算世代：同一次 <c>Advance</c>/<c>Apply</c> 发出的所有事件共享它。</summary>
    public int Epoch { get; }

    /// <summary>世代内序号：从 1 起单调递增，跨世代重置。</summary>
    public int Sequence { get; }

    /// <summary>同刻全序键（时刻 + 事件种类 + 来源序）。</summary>
    public PlanEventKey Key { get; }

    /// <summary>数值效果类别。</summary>
    public PlanEventEffect Effect { get; }

    /// <summary>作用的目标分身。<see cref="PlanTargetId.None"/> 表示不针对具体敌人（自身/全局）。</summary>
    public PlanTargetId Target { get; }

    /// <summary>
    /// 因果 id：<see cref="PlanEventEffect.Damage"/> 时是动作 id，
    /// <see cref="PlanEventEffect.DotTick"/> 时是状态 id（DoT 不是"某次动作"发出的，
    /// 是挂在目标上的状态按时跳），<see cref="PlanEventEffect.None"/> 时为 0。
    /// </summary>
    public int CauseId { get; }

    /// <summary>因果尝试号：这次事件归属哪一次投递/尝试。<c>PlannerClock.UnknownMs</c> 表示不属于任何尝试（环境事件）。</summary>
    public long AttemptId { get; }

    /// <summary>数值：伤害量或层数变化量，按 <see cref="Effect"/> 解释。</summary>
    public float Amount { get; }

    /// <summary>时长：施加/到期的剩余时长，或恢复的那一层间隔，按 <see cref="Effect"/> 解释。</summary>
    public long AmountMs { get; }

    /// <summary>证据来源与可信度。未知来源绝不能写成"测得的 0"。</summary>
    public PlanFactStamp Stamp { get; }

    /// <summary>
    /// 事件身份相同：同世代同序号。
    /// **这是"只入账一次"的唯一判据**，不要用内容比较代替。
    /// </summary>
    public bool SameIdentityAs(in PlanStateEvent other) =>
        Epoch == other.Epoch && Sequence == other.Sequence;

    /// <summary>诊断用的短串（英文，符合 AEAS0001）。</summary>
    public override string ToString() =>
        $"e{Epoch}#{Sequence} {Key} {Effect} cause={CauseId} target={Target} amount={Amount} ms={AmountMs}";
}
