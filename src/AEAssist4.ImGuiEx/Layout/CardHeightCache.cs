namespace AEAssist4.ImGuiEx.Layout;

/// <summary>
/// 卡片内容区高度 LRU 缓存（上限 <see cref="Capacity"/> 条），按派生标识索引上一帧测量高度（像素）。
/// 存放在静态表而非实例字段中，使每帧新建 <see cref="Card"/> 时仍能保持正确高度而不裁切内容。
/// </summary>
internal static class CardHeightCache
{
    /// <summary>最多记多少张卡片的高度。</summary>
    internal const int Capacity = 64;

    private static readonly Dictionary<string, (float Height, LinkedListNode<string> Node)> Heights = new(StringComparer.Ordinal);

    // LRU 访问序（头部最新）；节点随条目保存在字典中，更新时 O(1) 移动且零分配。
    private static readonly LinkedList<string> Recency = new();

    /// <summary>取回上一次量到的高度；没记过返回 false。</summary>
    internal static bool TryGet(string id, out float height)
    {
        if (Heights.TryGetValue(id, out var entry))
        {
            height = entry.Height;
            return true;
        }
        height = 0f;
        return false;
    }

    /// <summary>记下这一次量到的高度，并把它标成最近使用。</summary>
    internal static void Remember(string id, float height)
    {
        if (Heights.TryGetValue(id, out var entry))
        {
            Heights[id] = (height, entry.Node);
            if (!ReferenceEquals(Recency.First, entry.Node))
            {
                Recency.Remove(entry.Node);
                Recency.AddFirst(entry.Node);
            }
            return;
        }

        LinkedListNode<string> node;
        if (Heights.Count >= Capacity && Recency.Last is { } oldest)
        {
            Recency.RemoveLast();
            Heights.Remove(oldest.Value);
            oldest.Value = id;
            node = oldest;
        }
        else
        {
            node = new LinkedListNode<string>(id);
        }

        Recency.AddFirst(node);
        Heights[id] = (height, node);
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
