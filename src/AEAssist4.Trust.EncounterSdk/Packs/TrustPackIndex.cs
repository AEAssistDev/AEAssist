using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.Trust.EncounterSdk.Packs;

/// <summary>
/// Trust 剧本包索引根清单（用于发现外置或内置的 Boss 机制模块与 NPC 副本流程模块）。
/// </summary>
public sealed class TrustPackIndex
{
    /// <summary>索引格式版本号。</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>生成时间（UTC ISO-8601 字符串，由工具链填充）。</summary>
    public string GeneratedAtUtc { get; init; } = string.Empty;

    /// <summary>剧本包条目列表。</summary>
    public TrustPackEntry[] Packs { get; init; } = [];

    /// <summary>以确定性格式序列化为 JSON 字符串。</summary>
    public string ToDeterministicJson(bool indented = true) =>
        JsonSerializer.Serialize(this, indented
            ? TrustPackIndexJsonContext.Indented.TrustPackIndex
            : TrustPackIndexJsonContext.Compact.TrustPackIndex);

    /// <summary>从 JSON 字符串反序列化剧本包索引。</summary>
    public static TrustPackIndex? FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        return JsonSerializer.Deserialize(json, TrustPackIndexJsonContext.Compact.TrustPackIndex);
    }
}

/// <summary>
/// 单个剧本包程序集的索引描述。
/// </summary>
public sealed class TrustPackEntry
{
    /// <summary>剧本包唯一标识（如 "trust-arr-dungeons" / "trust-ultimates"）。</summary>
    public string PackId { get; init; } = string.Empty;

    /// <summary>程序集文件名（如 "AEAssist4.TrustPack.Arr.dll"）。</summary>
    public string AssemblyName { get; init; } = string.Empty;

    /// <summary>语义版本号。</summary>
    public string Version { get; init; } = "1.0.0";

    /// <summary>内容分类标签。</summary>
    public string ContentCategory { get; init; } = string.Empty;

    /// <summary>程序集 SHA-256 校验值。</summary>
    public string Sha256 { get; init; } = string.Empty;

    /// <summary>包内包含的 Boss 机制模块条目。</summary>
    public TrustEncounterIndexEntry[] Encounters { get; init; } = [];

    /// <summary>包内包含的 NPC 副本流程模块条目。</summary>
    public TrustFlowIndexEntry[] Flows { get; init; } = [];
}

/// <summary>
/// 单个 Boss 机制模块的索引条目。
/// </summary>
public sealed class TrustEncounterIndexEntry
{
    /// <summary>模块唯一键名。</summary>
    public string ModuleKey { get; init; } = string.Empty;

    /// <summary>模块 CLR 完全限定类型名。</summary>
    public string TypeFullName { get; init; } = string.Empty;

    /// <summary>区域 TerritoryId。</summary>
    public uint TerritoryId { get; init; }

    /// <summary>主 Boss DataId。</summary>
    public uint PrimaryDataId { get; init; }

    /// <summary>可选 EncounterId。</summary>
    public uint EncounterId { get; init; }

    /// <summary>副本难度分类。</summary>
    public TrustEncounterCategory Category { get; init; }
}

/// <summary>
/// 单个流式 C# NPC 副本流程模块的索引条目。
/// </summary>
public sealed class TrustFlowIndexEntry
{
    /// <summary>副本流程稳定键名。</summary>
    public string DutyKey { get; init; } = string.Empty;

    /// <summary>流程模块 CLR 完全限定类型名。</summary>
    public string TypeFullName { get; init; } = string.Empty;

    /// <summary>区域 TerritoryId。</summary>
    public uint TerritoryId { get; init; }

    /// <summary>任务搜索器 ContentFinderCondition RowId。</summary>
    public uint ContentFinderConditionId { get; init; }

    /// <summary>最低等级。</summary>
    public byte MinLevel { get; init; }

    /// <summary>最高等级。</summary>
    public byte MaxLevel { get; init; } = 100;

    /// <summary>是否支持亲信战友模式。</summary>
    public bool SupportsTrust { get; init; } = true;

    /// <summary>是否支持剧情辅助器模式。</summary>
    public bool SupportsDutySupport { get; init; } = true;

    /// <summary>是否支持常规随机匹配模式。</summary>
    public bool SupportsDutyFinder { get; init; }
}

/// <summary>
/// <see cref="TrustPackIndex"/> 的 System.Text.Json 源生成序列化上下文（确定性 camelCase 输出，零反射）。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(TrustPackIndex))]
public sealed partial class TrustPackIndexJsonContext : JsonSerializerContext
{
    /// <summary>带缩进的确定性序列化上下文。</summary>
    public static TrustPackIndexJsonContext Indented { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    });

    /// <summary>紧凑型确定性序列化上下文。</summary>
    public static TrustPackIndexJsonContext Compact { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    });
}

/// <summary>
/// Trust v4 源码优先索引根清单（<c>trust-index.json</c>）：
/// 按副本（<c>TerritoryId</c> / <c>ContentFinderConditionId</c>）聚合单副本所需的 <c>.cs</c> 源码相对路径、
/// 流式流程类、Boss 机制模块类与已声明的攻略预设标识，支持进本按需单副本 Roslyn 编译与哈希磁盘缓存。
/// </summary>
public sealed class TrustSourceIndex
{
    /// <summary>源码索引格式版本号。</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>生成时间（UTC ISO-8601 字符串，由工具链填充）。</summary>
    public string GeneratedAtUtc { get; init; } = string.Empty;

    /// <summary>按副本聚合的源码条目列表。</summary>
    public TrustSourceDutyEntry[] Duties { get; init; } = [];

    /// <summary>以确定性格式序列化为 JSON 字符串。</summary>
    public string ToDeterministicJson(bool indented = true) =>
        JsonSerializer.Serialize(this, indented
            ? TrustSourceIndexJsonContext.Indented.TrustSourceIndex
            : TrustSourceIndexJsonContext.Compact.TrustSourceIndex);

    /// <summary>从 JSON 字符串反序列化源码优先索引。</summary>
    public static TrustSourceIndex? FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        return JsonSerializer.Deserialize(json, TrustSourceIndexJsonContext.Compact.TrustSourceIndex);
    }
}

/// <summary>
/// 单个副本的源码优先索引条目（聚合该副本所需的流式 NPC 流程源码与全部 Boss 机制模块源码）。
/// </summary>
public sealed class TrustSourceDutyEntry
{
    /// <summary>区域 TerritoryId（无固定区域模块可为 0）。</summary>
    public uint TerritoryId { get; init; }

    /// <summary>任务搜索器 ContentFinderCondition RowId（未知时为 0）。</summary>
    public uint ContentFinderConditionId { get; init; }

    /// <summary>副本稳定键名（如 <c>d01sastasha</c> / <c>ucob</c>）。</summary>
    public string DutyKey { get; init; } = string.Empty;

    /// <summary>流式 NPC 副本流程 CLR 完全限定类型名（无流程时为空串）。</summary>
    public string FlowTypeName { get; init; } = string.Empty;

    /// <summary>流式 NPC 副本流程 <c>.cs</c> 相对路径（无流程时为空串）。</summary>
    public string FlowSourcePath { get; init; } = string.Empty;

    /// <summary>副本内全部 Boss 机制模块源码条目。</summary>
    public TrustSourceEncounterEntry[] EncounterEntries { get; init; } = [];
}

/// <summary>
/// 单个 Boss 机制模块的源码索引条目。
/// </summary>
public sealed class TrustSourceEncounterEntry
{
    /// <summary>模块唯一键名。</summary>
    public string ModuleKey { get; init; } = string.Empty;

    /// <summary>模块 CLR 完全限定类型名。</summary>
    public string TypeName { get; init; } = string.Empty;

    /// <summary>主 Boss DataId。</summary>
    public uint PrimaryDataId { get; init; }

    /// <summary>可选 EncounterId。</summary>
    public uint EncounterId { get; init; }

    /// <summary>副本难度分类。</summary>
    public TrustEncounterCategory Category { get; init; }

    /// <summary>编译该模块所需的全部 <c>.cs</c> 源码相对路径（含同目录配套组件文件）。</summary>
    public string[] SourcePaths { get; init; } = [];

    /// <summary>该模块声明的攻略预设 ID 列表（未声明时为空数组）。</summary>
    public string[] StrategyPresetIds { get; init; } = [];
}

/// <summary>
/// <see cref="TrustSourceIndex"/> 的 System.Text.Json 源生成序列化上下文（确定性 camelCase 输出，零反射）。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(TrustSourceIndex))]
public sealed partial class TrustSourceIndexJsonContext : JsonSerializerContext
{
    /// <summary>带缩进的确定性序列化上下文。</summary>
    public static TrustSourceIndexJsonContext Indented { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    });

    /// <summary>紧凑型确定性序列化上下文。</summary>
    public static TrustSourceIndexJsonContext Compact { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    });
}
