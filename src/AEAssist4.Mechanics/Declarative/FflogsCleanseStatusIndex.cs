using System.Text.Json.Serialization;

namespace AEAssist4.Mechanics;

/// <summary>FFLogs 机制草稿使用的可驱散状态索引。</summary>
public sealed class FflogsCleanseStatusIndex
{
    /// <summary>索引 schema 版本。</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>客户端 Status 表中 CanDispel == true 的状态 ID。</summary>
    [JsonPropertyName("dispellableStatusIds")]
    public List<uint> DispellableStatusIds { get; set; } = [];
}
