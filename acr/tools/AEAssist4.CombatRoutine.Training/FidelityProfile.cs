namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 保真测量需要知道的职业事实：哪些状态算 DoT、哪些动作 id 是自动攻击、哪些 buff 进入认证门。
/// 集合由各职业适配层注入，测量代码不写死任何职业 id。
/// </summary>
public sealed class FidelityProfile
{
    /// <summary>空 profile：不认任何 DoT、自动攻击或 buff，测量会得到全零分母。</summary>
    public static FidelityProfile Empty { get; } = new([], [], [], []);

    /// <summary>构造；集合会被复制并转成冻结集合。</summary>
    public FidelityProfile(
        IReadOnlyList<uint> dotStatuses,
        IReadOnlyList<uint> autoAttackActionIds,
        IReadOnlyList<uint> certifiedBuffStatuses,
        IReadOnlyList<uint> deliberatelyExcludedActionIds,
        IReadOnlyList<uint>? diagnosticOnlyBuffStatuses = null,
        string? excludedActionsReference = null,
        string? castLedgerSchema = null)
    {
        ArgumentNullException.ThrowIfNull(dotStatuses);
        ArgumentNullException.ThrowIfNull(autoAttackActionIds);
        ArgumentNullException.ThrowIfNull(certifiedBuffStatuses);
        ArgumentNullException.ThrowIfNull(deliberatelyExcludedActionIds);

        DotStatuses = dotStatuses.ToArray();
        AutoAttackActionIds = autoAttackActionIds.ToArray();
        CertifiedBuffStatuses = certifiedBuffStatuses.ToArray();
        DeliberatelyExcludedActionIds = deliberatelyExcludedActionIds.ToArray();
        DiagnosticOnlyBuffStatuses = diagnosticOnlyBuffStatuses?.ToArray() ?? [];
        ExcludedActionsReference = string.IsNullOrWhiteSpace(excludedActionsReference)
            ? "FidelityProfile.DeliberatelyExcludedActionIds"
            : excludedActionsReference;
        CastLedgerSchema = string.IsNullOrWhiteSpace(castLedgerSchema)
            ? FidelityCastLedger.Schema
            : castLedgerSchema;
        _dotSet = System.Collections.Frozen.FrozenSet.ToFrozenSet(DotStatuses);
        _autoAttackSet = System.Collections.Frozen.FrozenSet.ToFrozenSet(AutoAttackActionIds);
        _excludedSet = System.Collections.Frozen.FrozenSet.ToFrozenSet(DeliberatelyExcludedActionIds);
        _diagnosticOnlyBuffSet = System.Collections.Frozen.FrozenSet.ToFrozenSet(DiagnosticOnlyBuffStatuses);
    }

    private readonly System.Collections.Frozen.FrozenSet<uint> _dotSet;
    private readonly System.Collections.Frozen.FrozenSet<uint> _autoAttackSet;
    private readonly System.Collections.Frozen.FrozenSet<uint> _excludedSet;
    private readonly System.Collections.Frozen.FrozenSet<uint> _diagnosticOnlyBuffSet;

    /// <summary>DoT 状态 id；顺序保留给报告。</summary>
    public IReadOnlyList<uint> DotStatuses { get; }

    /// <summary>自动攻击动作 id 列表。</summary>
    public IReadOnlyList<uint> AutoAttackActionIds { get; }

    /// <summary>认证门统计的自身 buff 状态 id。</summary>
    public IReadOnlyList<uint> CertifiedBuffStatuses { get; }

    /// <summary>职业包刻意排除出决策空间的动作 id 列表。</summary>
    public IReadOnlyList<uint> DeliberatelyExcludedActionIds { get; }

    /// <summary>只用于诊断语义归类的自身 buff 状态 id（例如诗人的三首歌 2216/2217/2218）。</summary>
    public IReadOnlyList<uint> DiagnosticOnlyBuffStatuses { get; }

    /// <summary>刻意排除动作清单的可读引用说明（用于对账表原因文案）。</summary>
    public string ExcludedActionsReference { get; }

    /// <summary>行级 cast 对账表的 schema 标识。</summary>
    public string CastLedgerSchema { get; }

    /// <summary>这个状态是不是 DoT。</summary>
    public bool IsDot(uint statusId) => _dotSet.Contains(statusId);

    /// <summary>这个动作是不是自动攻击。</summary>
    public bool IsAutoAttack(uint actionId) => _autoAttackSet.Contains(actionId);

    /// <summary>这个动作是不是被职业刻意排除；负值或超出 <see cref="uint"/> 的 id 一律 <c>false</c>。</summary>
    public bool IsDeliberatelyExcluded(long actionId) =>
        actionId is >= 0 and <= uint.MaxValue && _excludedSet.Contains((uint)actionId);

    /// <summary>这个 buff 状态是否属于仅作语义诊断归类的状态（多余区间计入 <c>Semantic</c>）。</summary>
    public bool IsDiagnosticOnlyBuff(uint statusId) => _diagnosticOnlyBuffSet.Contains(statusId);
}
