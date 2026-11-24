using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **决策面审计**：逐目录动作数三件事——本来能进候选几次、真的进了几次、被选中几次（策略选/强制选分开），
/// 以及没进的原因分布。
///
/// <para>
/// 为什么这是改造的核心产物：<b>"存在长期为零的动作"是决策面的失败，而不是策略的偏好问题。</b>
/// 只数施放次数看不见"从来没被考虑过"与"考虑了但每次都被裁掉"的区别——前者是展开不全（域太小），
/// 后者是裁剪误伤（域被剪小）。这张表把两者分开，并且能指名是哪一族约束挡的。
/// </para>
/// <para>
/// 定长数组、构造时一次分配、每帧只做自增，所以热路径零分配。跨副本汇总走 <see cref="Add(BardDecisionAudit)"/>。
/// </para>
/// </summary>
public sealed class BardDecisionAudit
{
    /// <summary>动作槽位数（= 目录容量）。</summary>
    public const int Slots = BardActions.SlotCapacity;

    /// <summary>拒绝原因个数。</summary>
    public const int ReasonCount = (int)BardCandidateRejection.Count;

    /// <summary>来源族个数。</summary>
    public const int TagCount = (int)BardConstraintTag.Count;

    private readonly int[] _offered = new int[Slots];
    private readonly int[] _admitted = new int[Slots];
    private readonly int[] _selected = new int[Slots];
    private readonly int[] _forced = new int[Slots];
    private readonly int[] _unknownGain = new int[Slots];
    private readonly int[] _rejected = new int[Slots * ReasonCount];
    private readonly int[] _rejectedByTag = new int[Slots * TagCount];

    // 进域时见过的最大覆盖数：AoE动作"进了域但一次没选"时，这一列直接给出原因
    // （覆盖数不到 2 就是按单体威力在跟填充比，永远输，而不是被谁拦住）。
    private readonly int[] _maxCoverage = new int[Slots];

    /// <summary>清空全部计数（换场/重开）。</summary>
    public void Clear()
    {
        Array.Clear(_offered);
        Array.Clear(_admitted);
        Array.Clear(_selected);
        Array.Clear(_forced);
        Array.Clear(_unknownGain);
        Array.Clear(_rejected);
        Array.Clear(_rejectedByTag);
        Array.Clear(_maxCoverage);
    }

    /// <summary>这一发通过了目录事实与机制合法性，本该进候选域。</summary>
    /// <param name="catalog">目录动作。</param>
    public void NoteOffered(BardAction catalog) => _offered[(int)catalog]++;

    /// <summary>这一发真的进了候选域（策略看得见它）。</summary>
    /// <param name="catalog">目录动作。</param>
    /// <param name="coverage">这一发按几个目标计价（1 = 单体口径）。</param>
    public void NoteAdmitted(BardAction catalog, int coverage = 1)
    {
        var index = (int)catalog;
        _admitted[index]++;
        if (coverage > _maxCoverage[index])
            _maxCoverage[index] = coverage;
    }

    /// <summary>这一发被选中并交出去了。</summary>
    /// <param name="catalog">目录动作。</param>
    /// <param name="forced">true = 由安全层/排班/防御规则改判，而不是策略选的。</param>
    public void NoteSelected(BardAction catalog, bool forced)
    {
        if (forced)
            _forced[(int)catalog]++;
        else
            _selected[(int)catalog]++;
    }

    /// <summary>这一发没进候选域，记下原因。</summary>
    /// <param name="catalog">目录动作。</param>
    /// <param name="reason">拒绝原因。</param>
    public void NoteRejected(BardAction catalog, BardCandidateRejection reason) =>
        NoteRejected(catalog, reason, BardConstraintTag.None);

    /// <summary>这一发没进候选域，记下原因与是哪一族挡住/裁掉的。</summary>
    /// <param name="catalog">目录动作。</param>
    /// <param name="reason">拒绝原因。</param>
    /// <param name="tag">来源族；原因与约束无关时传 <see cref="BardConstraintTag.None"/>。</param>
    public void NoteRejected(BardAction catalog, BardCandidateRejection reason, BardConstraintTag tag)
    {
        if (reason is BardCandidateRejection.None or BardCandidateRejection.Count)
            return;
        _rejected[((int)catalog * ReasonCount) + (int)reason]++;
        if (tag is BardConstraintTag.None or BardConstraintTag.Count)
            return;
        _rejectedByTag[((int)catalog * TagCount) + (int)tag]++;
    }

    /// <summary>
    /// 这一发收益算不出来（`NaN`），但因为**安全层点名了它**仍然收进了域，Gain 记 0。
    ///
    /// <para>
    /// 单独一列而不是并进 <see cref="NoteAdmitted"/>：这一发在域里"看得见、但没有任何收益依据"，
    /// 只有安全层的 `IndexOf` 会认领它。计数为 0 与"从来不会发生"是两件事——
    /// 前者是"这次没有"，后者要靠这一列一直是 0 才敢说。
    /// </para>
    /// </summary>
    /// <param name="catalog">目录动作。</param>
    public void NoteUnknownGain(BardAction catalog) => _unknownGain[(int)catalog]++;

    /// <summary>本该进候选域的条数。</summary>
    /// <param name="catalog">目录动作。</param>
    public int Offered(BardAction catalog) => _offered[(int)catalog];

    /// <summary>真的进了候选域的条数。</summary>
    /// <param name="catalog">目录动作。</param>
    public int Admitted(BardAction catalog) => _admitted[(int)catalog];

    /// <summary>进域时见过的最大覆盖数（1 = 一直按单体计价）。</summary>
    /// <param name="catalog">目录动作。</param>
    public int MaxCoverage(BardAction catalog) => _maxCoverage[(int)catalog];

    /// <summary>被策略选中的次数。</summary>
    /// <param name="catalog">目录动作。</param>
    public int Selected(BardAction catalog) => _selected[(int)catalog];

    /// <summary>被强制改判选中的次数。</summary>
    /// <param name="catalog">目录动作。</param>
    public int Forced(BardAction catalog) => _forced[(int)catalog];

    /// <summary>收益未知（`NaN`）但仍被安全层收进域的次数（Gain 记 0）。</summary>
    /// <param name="catalog">目录动作。</param>
    public int UnknownGain(BardAction catalog) => _unknownGain[(int)catalog];

    /// <summary>被某一原因拒绝的次数。</summary>
    /// <param name="catalog">目录动作。</param>
    /// <param name="reason">拒绝原因。</param>
    public int Rejected(BardAction catalog, BardCandidateRejection reason) => reason is BardCandidateRejection.None or BardCandidateRejection.Count
        ? 0
        : _rejected[((int)catalog * ReasonCount) + (int)reason];

    /// <summary>被某一族约束拒绝/裁剪的次数。</summary>
    /// <param name="catalog">目录动作。</param>
    /// <param name="tag">来源族。</param>
    public int RejectedByTag(BardAction catalog, BardConstraintTag tag) => tag is BardConstraintTag.None or BardConstraintTag.Count
        ? 0
        : _rejectedByTag[((int)catalog * TagCount) + (int)tag];

    /// <summary>把另一份审计累计进来（跨副本汇总）。</summary>
    /// <param name="other">另一份审计。</param>
    public void Add(BardDecisionAudit other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (var index = 0; index < Slots; index++)
        {
            _offered[index] += other._offered[index];
            _admitted[index] += other._admitted[index];
            _selected[index] += other._selected[index];
            _forced[index] += other._forced[index];
            _unknownGain[index] += other._unknownGain[index];
            if (other._maxCoverage[index] > _maxCoverage[index])
                _maxCoverage[index] = other._maxCoverage[index];
        }

        for (var index = 0; index < _rejected.Length; index++)
            _rejected[index] += other._rejected[index];

        for (var index = 0; index < _rejectedByTag.Length; index++)
            _rejectedByTag[index] += other._rejectedByTag[index];
    }
}
