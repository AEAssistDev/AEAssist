using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 交付单元：**一次导出把"权重 + 它属于哪个候选空间 + 出处"绑在一起**。
///
/// <para>
/// 为什么需要它：裸数组进包的失败模式是静默的：长度不符时回退先验，
/// 或动作枚举追加让旧下标整体错位，打得出一套"看起来变笨"的循环但不报错。
/// 换权重时没有可拒绝的契约，就出现过"训练族变好、生产对照变差"。
/// </para>
///
/// <para>
/// 两条拒绝规则：**候选空间哈希不符**（`RequireCompatible`）、**权重长度不符**（构造时）。
/// 哈希可以被外部钉住（`RequireHash`），所以"发布的是不是我以为的那一份"不需要靠文件名。
/// </para>
///
/// <para>
/// 它不读墙钟做判决：`CreatedUtc` 只是元数据（报告要能追溯），测试用固定值构造。
/// </para>
/// </summary>
public sealed class PolicyBundle
{
    /// <summary>bundle 的语义版本。字段含义变化时加一。</summary>
    public const int CurrentVersion = 1;

    private readonly float[] _policyWeights;
    private string? _hash;

    /// <summary>构造（JSON 与训练器共用同一个入口）。长度与候选空间由调用方给出。</summary>
    [JsonConstructor]
    public PolicyBundle(
        int version,
        string createdUtc,
        string source,
        IReadOnlyList<float> policyWeights,
        string catalogHash,
        string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogHash);
        ArgumentNullException.ThrowIfNull(policyWeights);
        if (version <= 0)
            throw new ArgumentOutOfRangeException(nameof(version), version, "Bundle version must be positive.");
        if (policyWeights.Count != BardTuning.Count)
            throw new InvalidDataException(
                $"Bundle carries {policyWeights.Count} policy weights, this build expects {BardTuning.Count}.");

        _policyWeights = new float[policyWeights.Count];
        for (var index = 0; index < _policyWeights.Length; index++)
        {
            var value = policyWeights[index];
            if (!float.IsFinite(value))
                throw new InvalidDataException($"Policy weight {index} is not finite.");
            _policyWeights[index] = value;
        }

        Version = version;
        CreatedUtc = createdUtc;
        Source = source;
        CatalogHash = catalogHash;
        Notes = notes;
    }

    /// <summary>bundle 的语义版本。</summary>
    public int Version { get; }

    /// <summary>导出时刻（ISO 8601，UTC）。只做追溯。</summary>
    public string CreatedUtc { get; }

    /// <summary>产出它的命令或实验标识（例如 `train --generations=180`）。</summary>
    public string Source { get; }

    /// <summary>策略权重（长度 = <see cref="BardTuning.Count"/> 的基因组）。</summary>
    public IReadOnlyList<float> PolicyWeights => _policyWeights;

    /// <summary>导出时的候选空间哈希（<see cref="CandidateSchemaHash.Compute"/>）。</summary>
    public string CatalogHash { get; }

    /// <summary>备注（可空）。</summary>
    public string? Notes { get; }

    /// <summary>内容哈希（`ToJson` 的 SHA-256）。外部可以钉住它来判断"发布的是不是这一份"。</summary>
    [JsonIgnore]
    public string Hash => _hash ??= Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ToJson())));

    /// <summary>造一份 bundle。`createdUtc` 不传就用当前 UTC（测试请传固定值）。</summary>
    public static PolicyBundle Create(
        IReadOnlyList<float> policyWeights,
        string source,
        string? notes = null,
        string? createdUtc = null)
    {
        return new PolicyBundle(
            CurrentVersion,
            createdUtc ?? DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            source,
            policyWeights,
            CandidateSchemaHash.Compute(),
            notes);
    }

    /// <summary>候选空间变了就拒：旧下标在新 catalog 上意味着另一套动作。</summary>
    public void RequireCompatible(string catalogHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogHash);
        if (!string.Equals(CatalogHash, catalogHash, StringComparison.Ordinal))
            throw new InvalidDataException(
                $"Bundle was exported for candidate catalog {CatalogHash}, this build is {catalogHash}.");
    }

    /// <summary>哈希不符就拒（发布/回退时钉住"是不是同一份 bundle"）。</summary>
    public void RequireHash(string expectedHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedHash);
        if (!string.Equals(Hash, expectedHash, StringComparison.Ordinal))
            throw new InvalidDataException($"Bundle hash mismatch: bundle={Hash}, expected={expectedHash}.");
    }

    /// <summary>规范化 JSON（缩进两格，便于 review 与 diff）。</summary>
    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>读回；JSON 坏或字段缺失抛 <see cref="InvalidDataException"/>。</summary>
    public static PolicyBundle FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        try
        {
            return JsonSerializer.Deserialize<PolicyBundle>(json, JsonOptions)
                   ?? throw new InvalidDataException("The bundle JSON deserialized to null.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The bundle JSON is malformed.", exception);
        }
    }

    /// <summary>落盘（目录不存在会创建）。</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(full, ToJson());
    }

    /// <summary>读盘。</summary>
    public static PolicyBundle Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Policy bundle not found: {path}", path);
        return FromJson(File.ReadAllText(path));
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };
}

