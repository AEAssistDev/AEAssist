using System.Text.Json.Nodes;

namespace AEAssist4.Framework.Diagnostics;

// 一次完整投影的结果。
internal sealed record DebugProjection(
    // section 名 → 投影体。**不可用的 section 不在这里**（它们在 Failures 里）。
    JsonObject Sections,
    // 不可用的 section 与原因。
    IReadOnlyList<DebugSectionFailure> Failures,
    // 因为整份字节预算用尽而被丢掉的 section 名（按注册顺序）。
    // 与 Failures 分开是因为原因不同：这些不是失败，是预算用完了。
    IReadOnlyList<string> TruncatedSections);

// 一个 section 为什么没出现在投影里。
internal readonly record struct DebugSectionFailure(
    // section 名。
    string Section,
    // 不可用原因。
    DebugSectionUnavailableReason Reason);

// 一次 /query 的结果。
internal sealed record DebugQueryResult(
    // 路径是否走到了。
    bool Found,
    // 走到的节点；没走到时为 null。
    JsonNode? Node,
    // **最后成功那一层**可用的键（对象给键、数组给空）。
    //
    // 没走到时也给这一层而不是空列表——调用方因此不必先知道 schema 就能逐层往下问，
    // 这是"无人值守"的关键。
    IReadOnlyList<string> AvailableKeys);
