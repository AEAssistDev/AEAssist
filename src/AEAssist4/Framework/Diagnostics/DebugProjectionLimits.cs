namespace AEAssist4.Framework.Diagnostics;

// 一次投影的封顶。
//
// 封顶是必需而不是洁癖：这份投影在**框架线程**上建，花的是帧预算；而调试端点最可能被
// "已经出问题"的系统调用——那时集合本来就异常大（几十个 aura、几百条执行历史），没有上限
// 的话一次查询就能把一帧拖长。
internal sealed record DebugProjectionLimits(
    // 允许的最大嵌套层数。section 根对象是第 0 层。
    int MaxDepth,
    // 单个集合最多保留的元素数。
    int MaxCollectionItems,
    // 单个 section 序列化后的最大字节数。超过就**整段**换成不可用占位，不截半个 JSON 出去。
    int MaxSectionBytes,
    // 整份投影的最大字节数。用尽之后余下的 section 不再投影，并如实列进 TruncatedSections。
    int MaxTotalBytes)
{
    // 生产默认档。数值只在这里定义一处，/snapshot 与 /query 共用。
    public static DebugProjectionLimits Default { get; } = new(
        MaxDepth: 6,
        MaxCollectionItems: 32,
        MaxSectionBytes: 64 * 1024,
        MaxTotalBytes: 256 * 1024);
}
