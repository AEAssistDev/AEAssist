using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练器专用的"窗内序号强制"计划（W1 §4.1）。**只是一条实验输入**：包侧没有注入开关，
/// 生产路径也不会构造它，它只在反事实/规划实验里被 <see cref="GcdInterventions"/> 持有。
///
/// 语义：在 <c>[WindowStartMs, WindowEndMs)</c> 里**第 k 个真的提交出去的 GCD**（k 从 0 起）
/// 若 <c>Slots[k]</c> 非 null，就必须是 <c>Slots[k]</c>；<c>null</c> = 这一槽不约束。
/// 数组长度 = 本窗要数的提交槽数，耗尽即计划完成（之后的提交不再受约束）。
///
/// 为什么按顺序而不是按绝对时刻：换了第 3 发，第 4 发的发起时刻就变了；
/// 按时刻强制等于"按顺序强制"再加一条不可满足的约束（§4.1）。
///
/// **提交数是世界回执，不是 resolve 次数**：<see cref="BardEpisodeRunner.ObserveSubmissions"/> 只在
/// 世界真的接受了这一发时喂 <see cref="NoteSubmitted"/>（GCD 槽 ready 之后可能连续多帧进
/// `ResolveGcd`，按 resolve 计数会重复；提交被拒也不该算这一槽被用掉，§12.4 第 1 条）。
/// 强制失败（动作不在策略候选集里）**不算交出去了**，序号不动——那一槽等下一发。
/// </summary>
public sealed class ForcedGcdPlan
{
    private readonly BardAction?[] _slots;

    // 同一个槽最多记一次 miss：一步里求值两次、或这一发的提交被宿主拒掉时，下一帧会再试同一槽；
    // 再记一次就把"这一发此刻打不出来"记成了两次。miss 的读数是"哪些槽没能强制成功"，
    // 不是"重试了几次"（§4.3）。
    private int _lastMissedSlot = -1;

    /// <summary>构造。区间是半开的 <c>[windowStartMs, windowEndMs)</c>，必须非空。</summary>
    /// <param name="windowStartMs">窗口起点（含），episode 从 0 起算的世界毫秒。</param>
    /// <param name="windowEndMs">窗口终点（不含）。</param>
    /// <param name="slots">逐槽的强制动作；<c>null</c> = 该槽不约束。元素可为 null，数组本身不能为 null。</param>
    public ForcedGcdPlan(long windowStartMs, long windowEndMs, BardAction?[] slots)
    {
        if (windowStartMs >= windowEndMs)
        {
            throw new ArgumentException(
                $"A forced GCD plan needs a non-empty window, got [{windowStartMs}, {windowEndMs}).",
                nameof(windowEndMs));
        }

        ArgumentNullException.ThrowIfNull(slots);
        WindowStartMs = windowStartMs;
        WindowEndMs = windowEndMs;
        _slots = slots;
    }

    /// <summary>窗口起点（含）。</summary>
    public long WindowStartMs { get; }

    /// <summary>窗口终点（不含）。</summary>
    public long WindowEndMs { get; }

    /// <summary>逐槽的强制动作（只读投影；<c>null</c> = 该槽不约束）。</summary>
    public IReadOnlyList<BardAction?> Slots => _slots;

    /// <summary>本窗里**真的提交出去**的 GCD 发数（世界回执，由 <see cref="GcdInterventions"/> 喂）。</summary>
    public int SubmittedGcds { get; private set; }

    /// <summary>
    /// 强制**真的生效**的发数：这一槽声明了强制，而世界回执里的那**一发就是它**。
    /// 由 <see cref="GcdInterventions.NoteSubmitted"/> 在提交回执里比对，不在返回 intent 时记——
    /// 返回 intent 不等于交出去了（宿主可能拒掉，同一格也可能先交了别的）。
    /// </summary>
    public int ForcedApplied { get; private set; }

    /// <summary>这一份计划想强制、但动作当时**不在策略候选集里**的槽数（每个槽最多记一次）。</summary>
    public int ForcedMisses { get; private set; }

    /// <summary>
    /// 本窗提交数少于槽数的那部分，<c>max(0, Slots.Count − SubmittedGcds)</c>。
    /// **如实计数，不当 0**：非零就说明这条强制臂没有覆盖到它声明要覆盖的槽（§4.1、§12.4 第 2 条）。
    /// </summary>
    public int Shortfall => Math.Max(0, _slots.Length - SubmittedGcds);

    /// <summary>下一发提交落在第几槽（= 本窗已提交数）。</summary>
    public int NextSlot => SubmittedGcds;

    /// <summary>
    /// 下一发提交的强制动作；槽用尽或这一槽不约束时为 null（= 无操作，不要记 miss）。
    /// </summary>
    public BardAction? NextForced => SubmittedGcds < _slots.Length ? _slots[SubmittedGcds] : null;

    /// <summary>槽已用尽（本窗之后的提交不再受这份计划约束）。</summary>
    public bool IsComplete => SubmittedGcds >= _slots.Length;

    /// <summary>时刻是否落在本窗内：<c>start ≤ atMs &lt; end</c>。</summary>
    public bool Contains(long atMs) => WindowStartMs <= atMs && atMs < WindowEndMs;

    /// <summary>本窗又有一发 GCD 被世界接受（由 <see cref="GcdInterventions.NoteSubmitted"/> 调用）。</summary>
    public void NoteSubmitted() => SubmittedGcds++;

    /// <summary>这一槽的强制动作**真的被世界接受了**（由提交回执比对后调用，不是"返回了 intent"）。</summary>
    public void NoteForcedApplied() => ForcedApplied++;

    /// <summary>这一槽的强制动作当时不在策略候选集里；退回策略原决策。同一槽只记一次。</summary>
    public void NoteForcedMiss()
    {
        if (_lastMissedSlot == NextSlot)
            return;
        _lastMissedSlot = NextSlot;
        ForcedMisses++;
    }
}
