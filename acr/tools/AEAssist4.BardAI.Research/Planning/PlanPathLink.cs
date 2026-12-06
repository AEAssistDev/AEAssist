namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 搜索里"走到这个节点用了哪些步"的表示：不可变链表，而不是每层复制一个数组。
///
/// <para>
/// 数组方案每展开一条子边都要 <c>new PlanStep[parent.Length + 1]</c> 再整段 <c>CopyTo</c>；
/// 一个节点 23 条候选、深度约 20 ⇒ 每节点约 7.8 µs 纯拷贝，占内核那一段的 29%——这是数组方案的固有成本。
/// 链表把"扩展一层"变成分配一个 <c>PlanPathLink</c>（一个步 + 一个指针，24 字节），与深度无关；
/// 父路径被所有子节点共享。节点里存的是最后一个步，沿 <see cref="Previous"/> 回溯得到逆序，
/// 由 <see cref="ToArray"/> 反转成时间顺序——所有需要完整步序列的地方都走这一个出口，顺序错一次会被全部读数发现。
/// </para>
/// </summary>
public sealed class PlanPathLink
{
    /// <summary>建一条路径节点。</summary>
    /// <param name="step">这一步。</param>
    /// <param name="previous">前一步；<c>null</c> 表示这是第一步。</param>
    /// <param name="length">整条路径的步数（含这一步）。必须由调用方给：回溯数一遍是 O(深度)，而这里每帧被问上千次。</param>
    public PlanPathLink(in PlanStep step, PlanPathLink? previous, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);

        Step = step;
        Previous = previous;
        Length = length;
    }

    /// <summary>这一步。</summary>
    public PlanStep Step { get; }

    /// <summary>前一步；<c>null</c> 表示这是第一步。</summary>
    public PlanPathLink? Previous { get; }

    /// <summary>整条路径的步数（含这一步）。</summary>
    public int Length { get; }

    /// <summary>把路径还原成时间顺序的数组（空路径返回空数组）。</summary>
    public static PlanStep[] ToArray(PlanPathLink? path)
    {
        if (path is null)
            return [];

        var result = new PlanStep[path.Length];
        var current = path;
        for (var index = path.Length - 1; index >= 0 && current is not null; index--)
        {
            result[index] = current.Step;
            current = current.Previous;
        }

        return result;
    }
}
