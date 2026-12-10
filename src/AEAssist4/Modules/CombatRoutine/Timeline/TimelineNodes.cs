using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 时间轴的节点树与发布值。树是外部分层 JSON 的直接映射：作者怎么写，宿主就怎么读。
// 只有六种节点，每一种的语义都能用一句话说清——这是这块功能刻意守住的理解成本上限。
//
// 树自带生命周期：一次 run 从根走到根完成（或脱战复位）。所以这一层没有 mode / repeat / scope
// 这类"给无状态的表补生命周期"的概念，也没有随它们一起消失的 Encounter/Phase 身份簿记。

/// <summary>时间轴节点的封闭基类。</summary>
public abstract record TimelineNode
{
    private protected TimelineNode() { }
}

/// <summary>顺序节点：依次执行子节点，全部走完即完成。中途遇到等待就整体停在那一拍。</summary>
public sealed record TimelineSequenceNode(
    // 子节点数组（不能为空）。
    TimelineNode[] Children) : TimelineNode;

/// <summary>并行节点的完成策略。</summary>
public enum TimelineParallelMode : byte
{
    /// <summary>等所有子分支都完成（默认）。</summary>
    WaitAll,
    /// <summary>任一子分支完成即整体完成，其余分支作废不再推进。</summary>
    FirstWins
}

/// <summary>并行节点：所有子分支同时推进。</summary>
public sealed record TimelineParallelNode(
    TimelineParallelMode Mode,
    // 子节点数组（不能为空）。
    TimelineNode[] Children) : TimelineNode;

/// <summary>循环节点：把子节点整段重复指定次数。</summary>
public sealed record TimelineLoopNode(
    // 重复次数（必须 ≥ 1）。
    int Times,
    // 子节点数组（不能为空）。
    TimelineNode[] Children) : TimelineNode;

/// <summary>等待节点：阻塞直到条件为真。这是"边沿语义"的唯一来源——等到第一次为真。</summary>
public sealed record TimelineWaitNode(
    TimelineCondition Condition) : TimelineNode;

/// <summary>延迟节点：阻塞到进入该节点之后经过指定毫秒。时间取自帧时钟，不用真实时钟。</summary>
public sealed record TimelineDelayNode(
    // 延迟毫秒（必须 ≥ 0）。
    long DurationMs) : TimelineNode;

/// <summary>动作节点：批量动作，同一次 Tick 里按声明顺序全部入队。</summary>
public sealed record TimelineActionNode(
    // 动作数组（不能为空）。
    TimelineTriggerAction[] Actions) : TimelineNode;

/// <summary>时间轴变量定义：名字 + 值种类 + 默认值。变量属于这一次 run，随 run 复位回默认值。</summary>
public sealed record TimelineVariableDefinition(
    // 变量名（同一份发布内唯一）。
    string Name,
    TimelineValueKind Kind,
    // 默认值；种类必须与 Kind 一致。
    TimelineValue DefaultValue);

/// <summary>一份已解析的时间轴发布：根节点 + 变量声明 + 可选的环境 schedule + 可选的 C# 脚本相对路径列表，绑定到产出它的那次包加载。</summary>
public sealed record TimelinePublication(
    // 产出这份发布的包会话；宿主发布时校验它仍是当前会话。
    PackageSessionKey OwnerSessionKey,
    // 树的根节点；只有 schedule 的文档用空 sequence。
    TimelineNode Root,
    TimelineVariableDefinition[] Variables,
    // 统一文档的 schedule 段；纯触发器文档为 null。
    TimelineSchedule? Schedule = null,
    // 关联的 C# 脚本相对路径数组；无脚本时为 null 或空数组。
    string[]? ScriptPaths = null);
