namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **裁剪 ledger**：本帧被启发式裁剪出去的动作，连它属于哪一族。
///
/// <para>
/// 为什么要有ledger，而不是让门自己去约束集里翻：`PlanConstraintSet` 的硬禁令与裁剪是两个语义
/// （前者参与合法性、后者不参与），而软约束一旦写进集合就没有单独的索引。ledger把"哪些动作这一帧
/// 被裁掉、因为哪一族"变成一次查表，候选门因此不必每帧扫集合，裁剪的归因也不必猜。
/// </para>
/// <para>
/// ledger**不是第二份约束**：它由同一个生产者（<see cref="BardPruneRules"/>）在写软约束的同一次调用里
/// 填好，键是机制侧动作 id（与 <c>PlanConstraint.Subject</c> 同一个口径）。容量固定、每帧清空重填，
/// 所以没有每帧分配。
/// </para>
/// </summary>
public sealed class BardConstraintLedger
{
    /// <summary>ledger容量：一次裁剪最多涉及的目录动作数（爆发开关 3 + 换歌 3，留足余量）。</summary>
    public const int Capacity = 32;

    private readonly Entry[] _entries = new Entry[Capacity];

    /// <summary>本帧登记的条数。</summary>
    public int Count { get; private set; }

    /// <summary>清空（每帧重建前调用一次）。</summary>
    public void Clear() => Count = 0;

    /// <summary>登记一条裁剪。容量满了丢弃并返回 false（调用方应报诊断，不许静默）。</summary>
    /// <param name="actionId">机制侧动作 id（与约束的 Subject 同口径）。</param>
    /// <param name="tag">来源族。</param>
    public bool Add(int actionId, BardConstraintTag tag)
    {
        if (Count >= _entries.Length)
            return false;

        _entries[Count++] = new Entry(actionId, tag);
        return true;
    }

    /// <summary>这一发是不是本帧被裁掉的；是则给出它的来源族。</summary>
    /// <param name="actionId">机制侧动作 id。</param>
    /// <param name="tag">来源族。</param>
    public bool TryMatch(int actionId, out BardConstraintTag tag)
    {
        for (var index = 0; index < Count; index++)
        {
            ref readonly var entry = ref _entries[index];
            if (entry.ActionId != actionId)
                continue;
            tag = entry.Tag;
            return true;
        }

        tag = BardConstraintTag.None;
        return false;
    }

    /// <summary>按来源族数登记条数（诊断：这一帧被恢复期按住了几件、被排班剔了几件）。</summary>
    /// <param name="tag">来源族。</param>
    public int CountOf(BardConstraintTag tag)
    {
        var count = 0;
        for (var index = 0; index < Count; index++)
        {
            if (_entries[index].Tag == tag)
                count++;
        }

        return count;
    }

    /// <summary>按序号读一条登记（约束重建时把ledger镜像成软约束，顺序即登记顺序）。</summary>
    /// <param name="index">0 到 <see cref="Count"/> 之间。</param>
    /// <param name="actionId">机制侧动作 id。</param>
    /// <param name="tag">来源族。</param>
    public bool TryGet(int index, out int actionId, out BardConstraintTag tag)
    {
        if ((uint)index >= (uint)Count)
        {
            actionId = 0;
            tag = BardConstraintTag.None;
            return false;
        }

        ref readonly var entry = ref _entries[index];
        actionId = entry.ActionId;
        tag = entry.Tag;
        return true;
    }

    // ledger的一行：动作 id + 来源族。角色在裁剪这一档上恒为 HeuristicPrune，所以不必存。
    private readonly record struct Entry(int ActionId, BardConstraintTag Tag);
}
