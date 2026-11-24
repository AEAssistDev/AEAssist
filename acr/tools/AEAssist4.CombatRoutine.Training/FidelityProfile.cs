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
        IReadOnlyList<uint> deliberatelyExcludedActionIds)
    {
        ArgumentNullException.ThrowIfNull(dotStatuses);
        ArgumentNullException.ThrowIfNull(autoAttackActionIds);
        ArgumentNullException.ThrowIfNull(certifiedBuffStatuses);
        ArgumentNullException.ThrowIfNull(deliberatelyExcludedActionIds);

        DotStatuses = dotStatuses.ToArray();
        AutoAttackActionIds = autoAttackActionIds.ToArray();
        CertifiedBuffStatuses = certifiedBuffStatuses.ToArray();
        DeliberatelyExcludedActionIds = deliberatelyExcludedActionIds.ToArray();
        _dotSet = System.Collections.Frozen.FrozenSet.ToFrozenSet(DotStatuses);
        _autoAttackSet = System.Collections.Frozen.FrozenSet.ToFrozenSet(AutoAttackActionIds);
        _excludedSet = System.Collections.Frozen.FrozenSet.ToFrozenSet(DeliberatelyExcludedActionIds);
    }

    private readonly System.Collections.Frozen.FrozenSet<uint> _dotSet;
    private readonly System.Collections.Frozen.FrozenSet<uint> _autoAttackSet;
    private readonly System.Collections.Frozen.FrozenSet<uint> _excludedSet;

    /// <summary>DoT 状态 id；顺序保留给报告。</summary>
    public IReadOnlyList<uint> DotStatuses { get; }

    public IReadOnlyList<uint> AutoAttackActionIds { get; }

    /// <summary>认证门统计的自身 buff 状态 id。</summary>
    public IReadOnlyList<uint> CertifiedBuffStatuses { get; }

    public IReadOnlyList<uint> DeliberatelyExcludedActionIds { get; }

    /// <summary>这个状态是不是 DoT。</summary>
    public bool IsDot(uint statusId) => _dotSet.Contains(statusId);

    public bool IsAutoAttack(uint actionId) => _autoAttackSet.Contains(actionId);

    /// <summary>这个动作是不是被职业刻意排除；负值或超出 <see cref="uint"/> 的 id 一律 <c>false</c>。</summary>
    public bool IsDeliberatelyExcluded(long actionId) =>
        actionId is >= 0 and <= uint.MaxValue && _excludedSet.Contains((uint)actionId);
}
