namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 一条约束在**决策面**上的作用点。同一份约束在三种角色下的后果完全不同，所以角色是约束的一等属性，
/// 不是策略内部的一个 if。
///
/// <para>
/// <see cref="HardFilter"/>：合法性。关掉它会交出不合法动作（玩家禁的动作、时间轴锁、复活 DoT 门），
/// 这是唯一允许把"机制上打不了"之外的东西排除出域的角色。
/// </para>
/// <para>
/// <see cref="SearchOrder"/>：排序。动作仍然在域里、仍然合法，只是排在后面——关掉它得到的是同一份合法集，
/// 只是选中项可能不同。
/// </para>
/// <para>
/// <see cref="HeuristicPrune"/>：启发式裁剪。关掉它得到的是**纯合法集**（该车道全部机制上合法的动作），
/// 用来验证"这条裁剪到底剪掉了什么"。它不许声称自己代表合法性。
/// </para>
/// </summary>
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
