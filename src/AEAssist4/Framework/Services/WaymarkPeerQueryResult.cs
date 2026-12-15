namespace AEAssist4.Framework.Services;

/// <summary>
/// 一次标点侧信道查询识别出的单个同款插件队友记录。
/// </summary>
public sealed record WaymarkPeerEntry(
    uint EntityId,
    string DisplayName,
    uint JobRowId = 0,
    string Name = "");

/// <summary>
/// 一次标点侧信道查询的汇总结果快照（仅包含除自己外检测到的同款队友）。
/// </summary>
public sealed record WaymarkPeerQueryResult(
    long CompletedAtMs,
    IReadOnlyList<WaymarkPeerEntry> Peers);
