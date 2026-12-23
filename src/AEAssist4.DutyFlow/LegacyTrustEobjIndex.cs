using System.Text.Json.Serialization;

namespace AEAssist4.DutyFlow;

/// <summary>旧版 AE3 迁移使用的 EventObject 名称条目（来自客户端 EObjName 表）。</summary>
public sealed class LegacyTrustEobjNameEntry
{
    /// <summary>EventObject DataId（EObjName 行号）。</summary>
    [JsonPropertyName("dataId")]
    public uint DataId { get; set; }

    /// <summary>单数名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>复数名称。</summary>
    [JsonPropertyName("plural")]
    public string? Plural { get; set; }

    /// <summary>分类（Door/Lever/Chest/Npc/Shortcut/Lift/Portal/Generic）。</summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; set; }
}

/// <summary>指定区域内的 EventObject 落点（用于按旧步骤位置消歧名称正则）。</summary>
public sealed class LegacyTrustEobjPlacement
{
    /// <summary>所在 TerritoryType。</summary>
    [JsonPropertyName("territoryId")]
    public uint TerritoryId { get; set; }

    /// <summary>EventObject DataId。</summary>
    [JsonPropertyName("dataId")]
    public uint DataId { get; set; }

    /// <summary>事件对象名称。</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>分类（Door/Lever/Chest/Npc/Shortcut/Lift/Portal/Generic）。</summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    /// <summary>世界 X 坐标。</summary>
    [JsonPropertyName("x")]
    public float X { get; set; }

    /// <summary>世界 Y（高度）坐标。</summary>
    [JsonPropertyName("y")]
    public float Y { get; set; }

    /// <summary>世界 Z 坐标。</summary>
    [JsonPropertyName("z")]
    public float Z { get; set; }
}

/// <summary>旧版 AE3 迁移可选的 EObj 名称/落点索引。</summary>
public sealed class LegacyTrustEobjIndex
{
    /// <summary>索引 schema 版本。</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>导出时使用的客户端语言。</summary>
    [JsonPropertyName("language")]
    public string? Language { get; set; }

    /// <summary>EventObject 名称条目。</summary>
    [JsonPropertyName("names")]
    public List<LegacyTrustEobjNameEntry> Names { get; set; } = [];

    /// <summary>指定区域的 EventObject 落点条目。</summary>
    [JsonPropertyName("placements")]
    public List<LegacyTrustEobjPlacement> Placements { get; set; } = [];
}
