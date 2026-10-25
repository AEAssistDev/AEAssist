namespace AEAssist4.Framework.Diagnostics;

// 一个 section 的自述：名字与一句话说明。
internal readonly record struct DebugSectionInfo(
    // section 名。这是 /query 路径的首段，同一份投影里必须唯一。
    string Name,
    // 一句话说明，由 /where 列出来——让人不必读源码就知道这里能问什么。
    string Description);
