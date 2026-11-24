using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 一条动作在决策面上的静态条目：机制侧 id、事实规格、车道、群体标记、目标形状。
///
/// <para>
/// 全是**事实**，没有一个是策略判断：id 与规格来自事实表，车道与群体标记来自目录标签，
/// 目标形状来自事实表的声明（<c>BardActionTable.RequiresHostileTarget</c>）。
/// </para>
/// </summary>
public readonly struct BardCatalogEntry
{
    /// <summary>构造条目。</summary>
    /// <param name="actionId">机制侧动作 id。</param>
    /// <param name="spec">事实规格。</param>
    /// <param name="lane">车道。</param>
    /// <param name="isAoe">是否AoE 技能。</param>
    /// <param name="requiresHostileTarget">是否必须选敌对目标。</param>
    public BardCatalogEntry(
        int actionId,
        BardActionSpec spec,
        PlanActionKind lane,
        bool isAoe,
        bool requiresHostileTarget)
    {
        ActionId = actionId;
        Spec = spec;
        Lane = lane;
        IsAoe = isAoe;
        RequiresHostileTarget = requiresHostileTarget;
    }

    /// <summary>机制侧动作 id（= 事实表的键，也是约束 Subject 的口径）。</summary>
    public int ActionId { get; }

    /// <summary>事实规格。</summary>
    public BardActionSpec Spec { get; }

    /// <summary>车道。</summary>
    public PlanActionKind Lane { get; }

    /// <summary>是否AoE 技能（覆盖数放大只对它生效）。</summary>
    public bool IsAoe { get; }

    /// <summary>是否必须选敌对目标（否则走自身目标）。</summary>
    public bool RequiresHostileTarget { get; }
}
