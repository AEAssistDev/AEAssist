namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **最佳优先搜索用的二叉堆**，按 f 降序出队，同分时更深者优先。
///
/// <para>
/// 它替换掉了原来的"每轮线性扫描前沿"。那个实现是 **O(n²)**：实测每个节点新增约 34 个子节点，
/// 前沿指数增长，于是 200 个节点要 22ms，而其中纯内核工作只有约 12ms——
/// **约 10ms 花在扫描上**。P5 要对真实单帧做性能基准，先得让耗时由预算决定而不是由数据结构决定。
/// </para>
/// <para>
/// <b>同分时更深者优先是刻意保留的。</b> 那不是性能细节，而是正确性：
/// 估值算不出来的节点 f 是 `NaN`（排到最后），一旦前沿里全是这类节点，
/// 只按 f 排序的搜索会把预算全花在它们身上却一条完整方案都走不到视界
/// （旧实现实测三个预算全 `steps=0`）。深处更接近视界，所以同分时优先更深，
/// 保证有限预算内总能产出一条完整方案。
/// </para>
/// </summary>
internal sealed class PlanFrontierHeap
{
    private readonly List<Slot> _items = [];

    /// <summary>堆里还有多少节点。</summary>
    public int Count => _items.Count;

    /// <summary>一个待展开节点。</summary>
    /// <param name="State">状态。</param>
    /// <param name="Path">走到它的步（不可变链表，见 <see cref="PlanPathLink"/>）。</param>
    /// <param name="Accumulated">已累计收益。</param>
    /// <param name="Score">排序用的 f 值（可能为 `NaN`）。</param>
    public readonly record struct Entry(
        PlannerState State,
        PlanPathLink? Path,
        float Accumulated,
        float Score);

    private long _sequence;

    // **节点对象回收池。**
    //
    // `Slot` 里按值内联了一个 `PlannerState`（7 536 字节），所以每次 `Push` 都会分配约 7.5 KB。
    // 实测一个节点平均入队 3.3 次 ⇒ 每节点 24.7 KB 垃圾，2000 节点的一帧就是 49 MB——
    // 那不是"分配慢"，而是把 gen0 拖成每一帧多次回收（基准读数 p99 11.5 ms 的绝大部分）。
    //
    // 出队时把槽位还回池里，同一个对象被反复重填：拷贝那 7.5 KB 的代价还在（实测 0.375 µs），
    // 但**不再产生垃圾**。这一条不改变任何搜索语义——`Pop` 已经把 `Entry` 取走，
    // 槽位此后就是死的。
    private readonly Stack<Slot> _pool = [];

    /// <summary>入队。**插入序号保留"完全同键时先入先出"**，与旧的线性扫描逐位一致。</summary>
    public void Push(in Entry entry)
    {
        var slot = _pool.Count > 0 ? _pool.Pop() : new Slot();

        // **必须逐字段写入，不能先 `pop` 再 `new`。** `Pop` 返回的是槽位里的 `Entry` 副本，
        // 而槽位在 `Pop` 返回后立刻可以被下一次 `Push` 重填；顺序错了会把正在使用的
        // 节点覆盖掉——那类缺陷在读数上只表现为"偶尔少一条方案"，极难归因。
        slot.Refill(entry, _sequence++);
        _items.Add(slot);
        SiftUp(_items.Count - 1);
    }

    /// <summary>带插入序号的条目：同键时序号小者（先入）优先，复现旧实现的稳定顺序。</summary>
    /// <summary>
    /// 带插入序号的条目：同键时序号小者（先入）优先，复现旧实现的稳定顺序。
    ///
    /// <para>
    /// **必须是引用类型，不能是 struct。** 实测依据：`Entry` 内含 `PlannerState`（7776 字节），
    /// 若 `Slot` 是值类型，`List<Slot>` 每个元素就是 7.8KB，而 `List` 倍增扩容要**整体拷贝**。
    /// 展开一个节点会入队约 34 个条目，`List` 要长到 64 槽 ⇒ 累计拷贝约 900KB。
    /// 实测吻合：`budget=0` 分配 64 B，`budget=1` 分配 **917 872 B**——
    /// 那 917KB 全在**第一个节点展开时**，不是逐节点成本。
    /// </para>
    /// <para>
    /// 改成引用类型后 `List<Slot>` 元素只有 8 字节指针，扩容只拷指针。
    /// 我另试过"状态移到 List<PlannerState> 池"与"预分配容量 256"，**两者都更差**
    /// （1852→3690 / 1852→1881 KiB）：前者把同一个倍增问题搬到另一个大元素 List，
    /// 后者把成本一次性前置，而 `GetAllocatedBytes` 记的是**累计分配**。
    /// </para>
    /// </summary>
    private sealed class Slot
    {
        public Slot(Entry entry, long sequence)
        {
            Entry = entry;
            Sequence = sequence;
        }

        /// <summary>供池化重建用：只建空壳，由 <see cref="Refill"/> 填内容。</summary>
        public Slot()
        {
        }

        public Entry Entry { get; private set; }

        public long Sequence { get; private set; }

        /// <summary>池化复用：重填这个槽位。</summary>
        public void Refill(in Entry entry, long sequence)
        {
            Entry = entry;
            Sequence = sequence;
        }
    }

    /// <summary>出队：返回 f 最大的节点；同分时返回更深的。</summary>
    public Entry Pop()
    {
        var topSlot = _items[0];
        var top = topSlot.Entry;
        var last = _items.Count - 1;
        _items[0] = _items[last];
        _items.RemoveAt(last);
        if (_items.Count > 0)
            SiftDown(0);

        // 槽位还回池里（见 `_pool`）。**必须在 `top` 取出之后再还**：
        // 否则下一次 `Push` 会重填这个槽位，把正要返回的那一份覆盖掉。
        _pool.Push(topSlot);
        return top;
    }

    /// <summary>
    /// **a 是否应当排在 b 之前**：f 大者优先；`NaN` 视为最小；同分时步数多者优先。
    ///
    /// <para>
    /// 这条规则必须与旧实现（每轮线性扫描取最大 f、同分取更深）**逐位一致**，
    /// 否则换堆会静默改变搜索行为。抽成一个函数，使规则只有一处定义。
    /// </para>
    /// <para>
    /// <b>为什么"同分取最深"是正确性而不是性能细节。</b>
    /// 估值算不出来时 f 是 `NaN`；若一份拟合退化成常数 V（实测：24 个目标全相同 ⇒
    /// 所有 f 相等），那**全部**节点同分，排序完全由这条深度规则决定。
    /// 旧实现取"全局最深"，因此总能走到视界产出一条完整方案；
    /// 若改成"堆只能保证父先于子"，就在 60 个节点上退化成 `steps=0`（实测复现）。
    /// </para>
    /// </summary>
    private static bool RanksBefore(in Entry a, in Entry b)
    {
        var rankA = float.IsNaN(a.Score) ? float.NegativeInfinity : a.Score;
        var rankB = float.IsNaN(b.Score) ? float.NegativeInfinity : b.Score;
        if (rankA != rankB)
            return rankA > rankB;

        // 同分（含两个都是 NaN）⇒ 更深的优先。
        return (a.Path?.Length ?? 0) > (b.Path?.Length ?? 0);
    }

    /// <summary>
    /// **比较键**：把 (f, 深度) 压成一个可全序比较的值，使"同分取最深"成为
    /// **全局可维持**的堆不变量。
    ///
    /// <para>
    /// 单纯用 `RanksBefore` 做父子比较时，堆只保证"父不劣于子"，而"全局最深"是一个
    /// 全局性质：当很多节点同分时，一个深节点可能埋在另一棵子树里永远不会浮上来。
    /// 把深度编进键里之后，最深者一定在堆顶——这才是旧线性扫描的等价语义。
    /// </para>
    /// </summary>
    private readonly record struct SortKey(double Primary, int Depth, long NegSequence) : IComparable<SortKey>
    {
        public int CompareTo(SortKey other)
        {
            // Primary 大者优先；Primary 相等时 Depth 大者优先。
            var primary = Primary.CompareTo(other.Primary);
            if (primary != 0)
                return primary;

            var depth = Depth.CompareTo(other.Depth);
            return depth != 0 ? depth : NegSequence.CompareTo(other.NegSequence);
        }
    }

    private static SortKey KeyOf(in Slot slot) => new(
        float.IsNaN(slot.Entry.Score) ? double.NegativeInfinity : slot.Entry.Score,
        slot.Entry.Path?.Length ?? 0,
        // **完全同键时先入者优先**：旧实现用线性扫描 + 严格 `>`，同键等于"列表里靠前的赢"。
        // 不保留这一点，堆就只是一个"更快的、行为不同的"搜索。
        -slot.Sequence);

    private void SiftUp(int index)
    {
        while (index > 0)
        {
            var parent = (index - 1) / 2;
            if (KeyOf(_items[index]).CompareTo(KeyOf(_items[parent])) <= 0)
                return;

            (_items[index], _items[parent]) = (_items[parent], _items[index]);
            index = parent;
        }
    }

    private void SiftDown(int index)
    {
        while (true)
        {
            var left = (index * 2) + 1;
            if (left >= _items.Count)
                return;

            var best = left;
            var right = left + 1;
            if (right < _items.Count && KeyOf(_items[right]).CompareTo(KeyOf(_items[left])) > 0)
                best = right;

            if (KeyOf(_items[best]).CompareTo(KeyOf(_items[index])) <= 0)
                return;

            (_items[index], _items[best]) = (_items[best], _items[index]);
            index = best;
        }
    }
}
