namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>命名命令单个参数的声明规格（用于脚本调用校验与 API 文档生成）。</summary>
public sealed record CommandParameterSpec(
    // 参数名（命令内唯一，非空白）。
    string Name,
    // 参数值种类。
    TimelineValueKind Kind,
    // 是否必填（默认 true）。
    bool Required = true,
    // 可选默认值（仅当 Required 为 false 时有意义）。
    TimelineValue? DefaultValue = null,
    // 可选允许枚举值列表（主要用于 Utf8String 白名单校验）。
    IReadOnlyList<string>? AllowedValues = null,
    // 可选参数用途说明。
    string? Description = null);

/// <summary>命名命令的元数据规格（摘要、分类、参数声明与调用示例）。</summary>
public sealed record CommandSpec(
    // 命令用途摘要。
    string Summary,
    // 可选分类标签（如 "mitigation" / "utility" / "burst"）。
    string? Category = null,
    // 可选参数列表。
    IReadOnlyList<CommandParameterSpec>? Parameters = null,
    // 可选调用示例文本。
    string? UsageExample = null);
