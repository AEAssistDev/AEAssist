namespace AEAssist4.Jobs;

/// <summary>通用状态 proc 通道：供任意职业按 <see cref="SimulatedProcKind"/> 声明脚本化状态触发。</summary>
public sealed class SimulatedStatusProcChannel
{
    /// <summary>按全局武器技能提交序号（1-based）触发的集合。</summary>
    public IReadOnlySet<int> AfterWeaponUse { get; }

    /// <summary>按 (动作 id, 该动作自身提交序号 1-based) 触发的映射。</summary>
    public IReadOnlyDictionary<uint, IReadOnlySet<int>> AfterActionUse { get; }

    /// <summary>本通道的证据等级。</summary>
    public SimulatedProcEvidence Evidence { get; }

    /// <summary>构造只读的状态 proc 通道。</summary>
    public SimulatedStatusProcChannel(
        IReadOnlySet<int> afterWeaponUse,
        IReadOnlyDictionary<uint, IReadOnlySet<int>> afterActionUse,
        SimulatedProcEvidence evidence)
    {
        AfterWeaponUse = afterWeaponUse;
        AfterActionUse = afterActionUse;
        Evidence = evidence;
    }
}
