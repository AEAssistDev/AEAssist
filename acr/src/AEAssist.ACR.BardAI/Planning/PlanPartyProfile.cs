using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 固定团队模板：把"队友能给我什么"冻结成输入数据，而不是每次现场估。
///
/// <para>
/// 契约冻结的基线值：120 秒循环；玩家伤害 ×1.15 落在 <c>[5 s, 25 s)</c>；
/// 团队 DPS = <see cref="DpsRatio"/> × <see cref="ReferencePlayerDps"/>。这三条是基线而不是"当前战斗的事实"：
/// 实际战斗可以不同，但差异必须来自带版本与哈希的输入，不能来自一个偷偷改了的常量。
/// <see cref="Hash"/> 是内容哈希：<see cref="Create"/> 按内容算出来，<see cref="ValidateHash"/> 复核，
/// 内容变了哈希自然变，于是"用旧模板算出来的样本"不会伪装成用新模板算的。
/// </para>
/// </summary>
public sealed class PlanPartyProfile
{
    /// <summary>冻结的循环长度（毫秒）= 120 秒。</summary>
    public const long BaselineCycleMs = 120_000;

    /// <summary>冻结的团队增益窗口起点（毫秒）= 5 秒。</summary>
    public const long BaselineSupportStartMs = 5_000;

    /// <summary>冻结的团队增益窗口终点（毫秒）= 25 秒（半开）。</summary>
    public const long BaselineSupportEndMs = 25_000;

    /// <summary>冻结的玩家伤害系数 = 1.15，只在支援窗口内生效。</summary>
    public const float BaselinePlayerDamageFactor = 1.15f;

    // 私有构造：只允许 Create 进来，保证哈希一定与内容一致。
    private PlanPartyProfile(
        int version,
        string hash,
        float dpsRatio,
        float referencePlayerDps,
        long cycleMs,
        long supportStartMs,
        long supportEndMs,
        float playerDamageFactor)
    {
        Version = version;
        Hash = hash;
        DpsRatio = dpsRatio;
        ReferencePlayerDps = referencePlayerDps;
        CycleMs = cycleMs;
        SupportStartMs = supportStartMs;
        SupportEndMs = supportEndMs;
        PlayerDamageFactor = playerDamageFactor;
    }

    /// <summary>这份模板的版本。</summary>
    public int Version { get; }

    /// <summary>这份模板的内容哈希（64 位小写十六进制）。</summary>
    public string Hash { get; }

    /// <summary>团队 DPS 相对玩家的倍数。</summary>
    public float DpsRatio { get; }

    /// <summary>参考玩家 DPS（契约冻结的基线）。</summary>
    public float ReferencePlayerDps { get; }

    /// <summary>循环长度（毫秒）。</summary>
    public long CycleMs { get; }

    /// <summary>支援窗口起点（毫秒，含）。</summary>
    public long SupportStartMs { get; }

    /// <summary>支援窗口终点（毫秒，不含）。</summary>
    public long SupportEndMs { get; }

    /// <summary>支援窗口内的玩家伤害系数。</summary>
    public float PlayerDamageFactor { get; }

    /// <summary>团队 DPS = <see cref="DpsRatio"/> × <see cref="ReferencePlayerDps"/>。</summary>
    public float PartyDps => DpsRatio * ReferencePlayerDps;

    /// <summary>契约冻结的基线模板（120 s 循环、<c>[5 s, 25 s)</c> ×1.15、<c>3 × 210</c> DPS）。</summary>
    public static PlanPartyProfile Baseline { get; } = Create(1, 3f, 210f);

    /// <summary>
    /// 按内容造一份模板并算好哈希。默认参数就是契约的基线值，于是"基线"与"自定义"走同一条路，
    /// 不会出现"基线那份绕过了哈希校验"。
    /// </summary>
    public static PlanPartyProfile Create(
        int version,
        float dpsRatio,
        float referencePlayerDps,
        long cycleMs = BaselineCycleMs,
        long supportStartMs = BaselineSupportStartMs,
        long supportEndMs = BaselineSupportEndMs,
        float playerDamageFactor = BaselinePlayerDamageFactor)
    {
        if (version < 0)
            throw new ArgumentOutOfRangeException(nameof(version), version, "A party profile version is non-negative.");
        if (dpsRatio <= 0f || !float.IsFinite(dpsRatio))
            throw new ArgumentOutOfRangeException(nameof(dpsRatio), dpsRatio, "DpsRatio must be positive and finite.");
        if (referencePlayerDps <= 0f || !float.IsFinite(referencePlayerDps))
            throw new ArgumentOutOfRangeException(nameof(referencePlayerDps), referencePlayerDps, "ReferencePlayerDps must be positive and finite.");
        if (cycleMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleMs), cycleMs, "A cycle must be positive.");
        if (supportStartMs < 0 || supportEndMs > cycleMs || supportEndMs <= supportStartMs)
            throw new ArgumentOutOfRangeException(nameof(supportEndMs), supportEndMs, "The support window must be non-empty and inside the cycle.");
        if (playerDamageFactor <= 0f || !float.IsFinite(playerDamageFactor))
            throw new ArgumentOutOfRangeException(nameof(playerDamageFactor), playerDamageFactor, "PlayerDamageFactor must be positive and finite.");

        var canonical = Canonicalize(version, dpsRatio, referencePlayerDps, cycleMs, supportStartMs, supportEndMs, playerDamageFactor);
        var hash = HashCanonical(canonical);
        return new(version, hash, dpsRatio, referencePlayerDps, cycleMs, supportStartMs, supportEndMs, playerDamageFactor);
    }

    /// <summary>给定时刻是否在支援窗口内。按循环展开：每个循环都有自己的那一份窗口。</summary>
    public bool IsInSupportWindow(long atMs)
    {
        if (atMs < 0)
            return false;
        var offset = atMs % CycleMs;
        return offset >= SupportStartMs && offset < SupportEndMs;
    }

    /// <summary>给定时刻的玩家伤害系数（窗口内 <see cref="PlayerDamageFactor"/>，窗口外 1）。</summary>
    public float PlayerDamageFactorAt(long atMs) => IsInSupportWindow(atMs) ? PlayerDamageFactor : 1f;

    /// <summary>把这份模板的内容折成规范串（顺序固定、不变量区域性、浮点按 IEEE 位）。</summary>
    public string ToCanonicalString() => Canonicalize(
        Version,
        DpsRatio,
        ReferencePlayerDps,
        CycleMs,
        SupportStartMs,
        SupportEndMs,
        PlayerDamageFactor);

    /// <summary>校验：<see cref="Hash"/> 必须等于按内容算出来的哈希。不等就抛（不接受"尽力而为"）。</summary>
    public void ValidateHash()
    {
        var computed = HashCanonical(ToCanonicalString());
        if (!string.Equals(computed, Hash, StringComparison.Ordinal))
            throw new InvalidDataException($"Party profile hash mismatch: header says '{Hash}', content computes '{computed}'.");
    }

    // 与 PlannerArtifactHeader.HashOfStrings([canonical]) 同源算法：单串加 '\n' 后 SHA-256 小写十六进制。
    private static string HashCanonical(string canonical) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((canonical ?? "<null>") + "\n")));

    // 规范串的唯一实现处：Create 与 ToCanonicalString 都走它，保证"算哈希"与"复核哈希"用的是同一份文本。
    private static string Canonicalize(
        int version,
        float dpsRatio,
        float referencePlayerDps,
        long cycleMs,
        long supportStartMs,
        long supportEndMs,
        float playerDamageFactor) => string.Create(
            CultureInfo.InvariantCulture,
            $"v={version};dpsRatio={BitConverter.SingleToInt32Bits(dpsRatio):X8};refDps={BitConverter.SingleToInt32Bits(referencePlayerDps):X8};cycle={cycleMs};support={supportStartMs}-{supportEndMs};factor={BitConverter.SingleToInt32Bits(playerDamageFactor):X8}");
}
