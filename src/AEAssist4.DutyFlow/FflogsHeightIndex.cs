using System.Text.Json.Serialization;

namespace AEAssist4.DutyFlow;

/// <summary>FFLogs 高度重建使用的客户端 LGB 路点高度样本。</summary>
public sealed class FflogsHeightPoint
{
    /// <summary>所属 TerritoryType。</summary>
    [JsonPropertyName("territoryId")]
    public uint TerritoryId { get; set; }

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

/// <summary>FFLogs 高度重建使用的客户端路点高度索引。</summary>
public sealed class FflogsHeightIndex
{
    /// <summary>索引 schema 版本。</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>按区域记录的高度路点。</summary>
    [JsonPropertyName("points")]
    public List<FflogsHeightPoint> Points { get; set; } = [];
}
