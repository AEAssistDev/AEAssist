using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 样本/产物的**头部**：schema、版本、以及四个哈希（事实 / 机制 / 模型 / 策略）。
///
/// <para>
/// 契约（<c>docs/contracts/planner-v1.md</c> "样本与产物"）要求产物带 schema 与各版本哈希；
/// 验收契约（<c>docs/contracts/planner-acceptance-v1.md</c>）把它变成一条**硬规则**：
/// 哈希不匹配必须**拒绝加载**，不许"尽力而为地读下去"。
/// 因为头部的意义就是把"这份数据是按什么事实/机制/模型算出来的"钉死；
/// 允许不匹配就等于允许把用旧机制算的标签喂给新模型。
/// </para>
/// <para>
/// 哈希的计算方式是**规范字节串**：字段按固定顺序、用不变量区域性、浮点按 IEEE 位模式（<c>X16</c>）
/// 写出来再 SHA-256。与 <c>tools/AEAssist4.BardAI.Trainer/Prices/PriceDocument.cs</c> 同一手法
/// （那里也是先拼规范串再哈希），但字段与 schema 是规划器自己的。
/// </para>
/// <para>
/// 这个类型是 <c>readonly record struct</c>，但**不要用默认 <c>Equals</c> 做"是否同源"判断**：
/// 请用 <see cref="MatchesExactly"/>，它把"版本 + 四个哈希"一起比，语义明确。
/// </para>
/// </summary>
public readonly record struct PlannerArtifactHeader
{
    /// <summary>当前 schema 字符串。改字段就改它。</summary>
    public const string CurrentSchema = "planner-artifact-v1";

    /// <summary>当前 schema 版本号。</summary>
    public const int CurrentVersion = 1;

    /// <summary>业务 schema 标识（必须等于 <see cref="CurrentSchema"/>）。</summary>
    public string Schema { get; init; }

    /// <summary>schema 版本（必须等于 <see cref="CurrentVersion"/>）。</summary>
    public int Version { get; init; }

    /// <summary>事实表哈希（职业事实 / 数值表）。</summary>
    public string FactsHash { get; init; }

    /// <summary>机制哈希（模拟世界的动作/机制规格）。</summary>
    public string MechanicsHash { get; init; }

    /// <summary>价值模型哈希。</summary>
    public string ModelHash { get; init; }

    /// <summary>策略/求解器哈希（搜索配置与打分权重）。</summary>
    public string PolicyHash { get; init; }

    /// <summary>构造一个头部；四个哈希都必须非空。</summary>
    public static PlannerArtifactHeader Create(
        string factsHash,
        string mechanicsHash,
        string modelHash,
        string policyHash)
    {
        RequireHash(factsHash, nameof(factsHash));
        RequireHash(mechanicsHash, nameof(mechanicsHash));
        RequireHash(modelHash, nameof(modelHash));
        RequireHash(policyHash, nameof(policyHash));
        return new()
        {
            Schema = CurrentSchema,
            Version = CurrentVersion,
            FactsHash = factsHash,
            MechanicsHash = mechanicsHash,
            ModelHash = modelHash,
            PolicyHash = policyHash
        };
    }

    /// <summary>
    /// 校验头部：schema/版本不符或任一哈希为空/形状不对就抛。
    /// **抛而不是返回 false**：验收契约要求"哈希不匹配 → 拒绝加载"，
    /// 一个可以被忽略的 false 返回值在实践中就是"尽力而为地读下去"。
    /// </summary>
    public void Validate()
    {
        if (!string.Equals(Schema, CurrentSchema, StringComparison.Ordinal))
            throw new InvalidDataException($"Artifact schema mismatch: expected '{CurrentSchema}', got '{Schema ?? "<null>"}'.");
        if (Version != CurrentVersion)
            throw new InvalidDataException($"Artifact schema version mismatch: expected {CurrentVersion}, got {Version}.");
        RequireHashOrThrow(FactsHash, nameof(FactsHash));
        RequireHashOrThrow(MechanicsHash, nameof(MechanicsHash));
        RequireHashOrThrow(ModelHash, nameof(ModelHash));
        RequireHashOrThrow(PolicyHash, nameof(PolicyHash));
    }

    /// <summary>两个头部是否**完全同源**（版本 + 四个哈希都相同）。缓存与"能否复用标签"的唯一判据。</summary>
    public bool MatchesExactly(in PlannerArtifactHeader other) =>
        Version == other.Version
        && string.Equals(Schema, other.Schema, StringComparison.Ordinal)
        && string.Equals(FactsHash, other.FactsHash, StringComparison.Ordinal)
        && string.Equals(MechanicsHash, other.MechanicsHash, StringComparison.Ordinal)
        && string.Equals(ModelHash, other.ModelHash, StringComparison.Ordinal)
        && string.Equals(PolicyHash, other.PolicyHash, StringComparison.Ordinal);

    /// <summary>
    /// 规范字节串：这个头部代表的、用于哈希的稳定文本。字段顺序固定、不变量区域性、
    /// 空值写成 <c>&lt;null&gt;</c> 而不是省略字段（省略会让两个不同的头部撞成同一个串）。
    /// </summary>
    public string ToCanonicalString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"schema={Schema ?? "<null>"};version={Version};facts={FactsHash ?? "<null>"};mechanics={MechanicsHash ?? "<null>"};model={ModelHash ?? "<null>"};policy={PolicyHash ?? "<null>"}");

    /// <summary>这个头部自己的内容哈希（用于把头部嵌进更大的产物里）。</summary>
    public string ComputeSelfHash() =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ToCanonicalString())));

    /// <summary>
    /// 计算一个**任意输入哈希值**的规范化形式：把浮点按 IEEE 位模式写出来，
    /// 避免 <c>ToString()</c> 在不同区域性/精度下给出不同文本。
    /// </summary>
    public static string HashOfFloats(ReadOnlySpan<float> values)
    {
        var builder = new StringBuilder(values.Length * 9);
        foreach (var value in values)
        {
            builder.Append(BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture));
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    /// <summary>把若干字符串事实折成一个哈希（顺序敏感，调用方负责先排序）。</summary>
    public static string HashOfStrings(ReadOnlySpan<string> values)
    {
        var builder = new StringBuilder();
        foreach (var value in values)
        {
            builder.Append(value ?? "<null>").Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    // 构造期校验：形状必须是 64 位小写十六进制。
    private static void RequireHash(string hash, string parameterName)
    {
        if (!IsCanonicalHash(hash))
            throw new ArgumentException("A planner artifact hash must be 64 lowercase hex characters.", parameterName);
    }

    // 校验期抛异常。
    private static void RequireHashOrThrow(string hash, string fieldName)
    {
        if (!IsCanonicalHash(hash))
            throw new InvalidDataException($"Artifact field '{fieldName}' is not a canonical 64-character lowercase hex hash.");
    }

    // 64 位小写十六进制。
    private static bool IsCanonicalHash(string? hash)
    {
        if (hash is null || hash.Length != 64)
            return false;
        foreach (var character in hash)
        {
            if (!char.IsAsciiDigit(character) && character is not (>= 'a' and <= 'f'))
                return false;
        }

        return true;
    }
}
