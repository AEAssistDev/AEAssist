using AEAssist4.CombatRoutine.Contracts;

namespace StarterAcr;

/// <summary>单帧只读示例决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct StarterContext(
    ICombatFrame frame,
    IResolverContext context,
    EntitySnapshot target,
    ActionTarget actionTarget,
    ulong? nativeTargetObjectId,
    bool burstEnabled)
{
    /// <summary>当前帧快照。</summary>
    public readonly ICombatFrame Frame = frame;

    /// <summary>只读规则解析上下文。</summary>
    public readonly IResolverContext Context = context;

    /// <summary>当前已选中的合法攻击目标。</summary>
    public readonly EntitySnapshot Target = target;

    /// <summary>用于动作提交的目标封装。</summary>
    public readonly ActionTarget ActionTarget = actionTarget;

    /// <summary>游戏原生目标接纳校验通过的对象 ID。</summary>
    public readonly ulong? NativeTargetObjectId = nativeTargetObjectId;

    /// <summary>是否允许启用爆发窗口。</summary>
    public readonly bool BurstEnabled = burstEnabled;
}
