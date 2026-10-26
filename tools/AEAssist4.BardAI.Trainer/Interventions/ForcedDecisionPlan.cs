using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D0 的**强制决策**：在某一帧把 GCD lane 的选择替换成 <see cref="ActionId"/>。
///
/// `FrameIndex` 就是那一帧的 `CombatFrameHeader.SampledAtMs`（训练器的帧键：每 100 ms 一步、
/// 同一步的两次求值共用同一个时刻）。不写"第几个 episode 步骤"是因为决策点的位置会随强制候选
/// 前后移动，而时刻在**基线前缀**里是稳定的。
/// </summary>
/// <param name="FrameIndex">决策帧时刻（`SampledAtMs`，毫秒）。</param>
/// <param name="ActionId">要强制提交的动作 canonical id。</param>
/// <param name="BeamWidthAfter">
/// 这一帧处理完之后把续跑束宽换成多少（null = 不换）。顺序贪心臂用它表达"每一段续跑用哪一档束宽"：
/// 前缀里每个决策点各带自己那一段的宽度，重放时才能逐段复现轨迹（只按最后一帧换宽会在中间段分叉）。
/// </param>
public readonly record struct ForcedDecision(long FrameIndex, uint ActionId, int? BeamWidthAfter = null);

/// <summary>
/// 一组强制决策 + "最后一个强制决策之后把续跑换成更宽的束"的接缝参数（D0b 的 16 槽续跑）。
///
/// **默认不构造**：`PolicyRotationHost` 收到 null 时与没有这个类时逐位相同；空列表也按 null 处理
///（构造调用方负责，见 `CeilingCommand`）。语义：
/// <list type="number">
/// <item>帧时刻等于某条强制决策、且策略这一帧本来就要交 GCD（`HasGcd`）时，用强制动作替换策略的选择；</item>
/// <item>强制动作必须仍在策略自己的候选集里（`PolicyRotationHost.TryForceGcd`）；不在就记一次 miss、
///       退回策略原决策（那一帧的读数按基线算，不伪造）；</item>
/// <item>过了最后一条强制决策的时刻，一次性把 `policy.BeamWidth` 换成 <see cref="ContinuationBeamWidth"/>
///       （null = 不换）。换的是**续跑**，不是决策点本身：决策点那一帧的搜索仍按原束宽跑。</item>
/// </list>
/// </summary>
public sealed class ForcedDecisionPlan
{
    private readonly Dictionary<long, uint> _byFrame;
    private readonly Dictionary<long, int?> _beamByFrame;

    /// <summary>构造。帧时刻重复、动作 id 不在 catalog 里、束宽非法都当场抛。</summary>
    /// <param name="decisions">逐帧的强制动作（顺序 = 提交顺序，帧时刻必须严格递增且唯一）。</param>
    /// <param name="continuationBeamWidth">最后一个强制帧之后要换的束宽；null = 保持策略原值。</param>
    public ForcedDecisionPlan(IReadOnlyList<ForcedDecision> decisions, int? continuationBeamWidth = null)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        if (continuationBeamWidth is < 1 or > BardSequenceSearch.DefaultBeamWidth * 4)
        {
            throw new ArgumentOutOfRangeException(
                nameof(continuationBeamWidth), continuationBeamWidth,
                $"Continuation beam width must be in [1, {BardSequenceSearch.DefaultBeamWidth * 4}].");
        }

        _byFrame = new Dictionary<long, uint>(decisions.Count);
        _beamByFrame = new Dictionary<long, int?>(decisions.Count);
        List<BardAction> actions = new(decisions.Count);
        foreach (var decision in decisions)
        {
            if (!BardActions.TryFindByCanonicalId(decision.ActionId, out var action) || !IsGcd(action))
            {
                throw new ArgumentException(
                    $"Forced action id {decision.ActionId} is not a catalog GCD; the seam only forces the GCD lane.",
                    nameof(decisions));
            }

            if (decision.BeamWidthAfter is < 1 or > BardSequenceSearch.DefaultBeamWidth * 4)
            {
                throw new ArgumentException(
                    $"Forced beam width {decision.BeamWidthAfter} at frame {decision.FrameIndex}ms "
                    + $"must be in [1, {BardSequenceSearch.DefaultBeamWidth * 4}].",
                    nameof(decisions));
            }

            if (!_byFrame.TryAdd(decision.FrameIndex, decision.ActionId))
            {
                throw new ArgumentException(
                    $"Two forced decisions share frame {decision.FrameIndex}ms; one action per frame is the seam's contract.",
                    nameof(decisions));
            }

            _beamByFrame[decision.FrameIndex] = decision.BeamWidthAfter;
            actions.Add(action);
        }

        Decisions = decisions;
        Actions = actions;
        ContinuationBeamWidth = continuationBeamWidth;
        HasPerFrameBeamSchedule = decisions.Any(static decision => decision.BeamWidthAfter is not null);
        FirstFrameIndex = decisions.Count == 0 ? 0 : decisions[0].FrameIndex;
        LastFrameIndex = decisions.Count == 0 ? 0 : decisions[^1].FrameIndex;
    }

    /// <summary>逐帧的强制动作（只读投影）。</summary>
    public IReadOnlyList<ForcedDecision> Decisions { get; }

    /// <summary>与 <see cref="Decisions"/> 同序的强制动作用枚举。</summary>
    public IReadOnlyList<BardAction> Actions { get; }

    /// <summary>续跑束宽；null = 不换（标准/上界臂的默认）。</summary>
    public int? ContinuationBeamWidth { get; }

    /// <summary>
    /// 这份计划是否带**逐帧**的束宽表（顺序贪心臂）。false = 只用 `ContinuationBeamWidth` 的
    /// "最后一帧之后换一次"语义（标准/上界臂）；两种情况不能混。
    /// </summary>
    public bool HasPerFrameBeamSchedule { get; }

    /// <summary>第一条强制决策的帧时刻。</summary>
    public long FirstFrameIndex { get; }

    /// <summary>最后一条强制决策的帧时刻（续跑换束宽从这个时刻之后生效）。</summary>
    public long LastFrameIndex { get; }

    /// <summary>强制动作真的进了策略候选集、被当作这一帧决策返回的次数（由 host 记账）。</summary>
    public int ForcedApplied { get; private set; }

    /// <summary>强制动作当时不在策略候选集里、退回策略原决策的次数（由 host 记账）。</summary>
    public int ForcedMisses { get; private set; }

    /// <summary>这一帧有没有强制决策；有就给出动作 id。</summary>
    public bool TryGet(long frameIndex, out uint actionId) => _byFrame.TryGetValue(frameIndex, out actionId);

    /// <summary>
    /// 这一帧是不是一个强制帧；是就给出"处理完之后用哪档续跑束宽"（null = 这一段不换）。
    /// 顺序贪心臂用它逐段复现轨迹；标准/上界臂只在最后一帧给 plan 级的 `ContinuationBeamWidth`。
    /// </summary>
    public bool TryGetBeamWidthAfter(long frameIndex, out int? beamWidth) =>
        _beamByFrame.TryGetValue(frameIndex, out beamWidth);

    /// <summary>这一帧有没有强制决策；有就给出动作枚举。</summary>
    public bool TryGetAction(long frameIndex, out BardAction action)
    {
        if (_byFrame.TryGetValue(frameIndex, out var id) && BardActions.TryFindByCanonicalId(id, out action))
            return true;
        action = default;
        return false;
    }

    // host 侧记账：返回值 = 这一帧打算强制（无论命中与否）。
    internal void NoteApplied() => ForcedApplied++;

    internal void NoteMiss() => ForcedMisses++;

    private static bool IsGcd(BardAction action) =>
        (BardActions.Of(action).Tags & BardActionTag.Gcd) != 0;
}
