namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 一条约束在决策面上的作用点：同一份约束在三种角色下的后果完全不同，所以角色是约束的一等属性，不是策略里的一个 if。
/// </summary>
/// <para><see cref="HardFilter"/> 管合法性：关掉会交出不合法动作，它也只能排除「机制上打不了」的东西。</para>
/// <para><see cref="SearchOrder"/> 只管先后：关掉得到同一份合法集，只是选中项可能不同。</para>
/// <para><see cref="HeuristicPrune"/> 是启发式裁剪：关掉必须还能得到纯合法集，它不许声称自己代表合法性。</para>
public enum BardConstraintRole : byte
{
    /// <summary>没有角色（未被任何约束引用）。</summary>
    None = 0,

    /// <summary>硬过滤：参与合法性判定。</summary>
    HardFilter = 1,

    /// <summary>搜索排序：只影响候选之间的先后。</summary>
    SearchOrder = 2,

    /// <summary>启发式裁剪：可以把合法动作移出域，但关掉必须还能得到纯合法集。</summary>
    HeuristicPrune = 3,
}
