namespace AEAssist4.ImGuiEx.Layout;

/// <summary>
/// 卡片内容区高度缓存：键是卡片派生出来的子窗口标识（<see cref="Card.MakeId"/>），值是上一帧量到的内容高度。
/// 高度不能存在 <see cref="Card"/> 的实例字段里——调用方每帧 `new Card` 时那个字段恒为 0，
/// 卡片就永远只有一行高，内容被裁掉。
/// </summary>
/// <remarks>
/// <para>
/// 有界：最多 <see cref="Capacity"/> 条，超出按 LRU 淘汰。窗口里同时可见的卡片远少于 64，
/// 所以正常使用不会淘汰到还在显示的那几张；上限存在的理由是长会话里 id 会随界面内容变化而累积，
/// 没有上限的字典就是一条按界面文案增长的内存泄漏。
/// </para>
/// <para>
/// 值是像素（已含 <c>GlobalScale</c>）。DPI 变化后旧值偏大或偏小，下一帧就会被重新量到的高度覆盖，
/// 所以不需要按缩放比例分桶。
/// </para>
/// </remarks>
internal static class CardHeightCache
{
    /// <summary>最多记多少张卡片的高度。</summary>
    internal const int Capacity = 64;

    private static readonly Dictionary<string, float> Heights = new(StringComparer.Ordinal);

    // 最近使用的顺序，头部最新。容量只有 64，`LinkedList.Remove(value)` 的线性扫描比再维护一张
    // "键 → 节点"表更省事，也少一个要保持同步的东西。
    private static readonly LinkedList<string> Recency = new();

    /// <summary>取回上一次量到的高度；没记过返回 false。</summary>
    internal static bool TryGet(string id, out float height) => Heights.TryGetValue(id, out height);

    /// <summary>记下这一次量到的高度，并把它标成最近使用。</summary>
    internal static void Remember(string id, float height)
    {
        Heights[id] = height;
        Recency.Remove(id);
        Recency.AddFirst(id);

        while (Heights.Count > Capacity && Recency.Last is { } oldest)
        {
            Recency.RemoveLast();
            Heights.Remove(oldest.Value);
        }
    }

    /// <summary>当前记了多少张卡片。</summary>
    internal static int Count => Heights.Count;

    /// <summary>清空。测试用（静态状态得在用例之间复位）。</summary>
    internal static void Clear()
    {
        Heights.Clear();
        Recency.Clear();
    }
}
