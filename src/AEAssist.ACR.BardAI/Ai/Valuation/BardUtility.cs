using System.Security.Cryptography;
using System.Text;
using AEAssist.ACR.Shared;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// D4 的**续期价值** `V(s)`（`brd-utility-v1`）：从任意状态到战斗结束的期望伤害，线性模型
/// `V(s) = Σ β_i · f_i(s)`。特征定义与顺序在 <see cref="BardUtilityFeatures"/>，系数由训练器的
/// 拟合值迭代产出（`eval utility`）。
///
/// **默认不存在**：<see cref="BardPolicyOptions.Utility"/> 为 null 时 <see cref="BardSequenceSearch"/>
/// 的叶子与没有这一层时逐位相同（一次空判都不多）。非 null 时叶分换成
/// `roll.Damage + V(s)`——即"这条序列已经兑现的伤害 + 从这个状态起按价值估计还能拿多少"。
/// 它**替换** `TerminalStock`（V 的训练目标包含状态里的 DoT 剩余，两项并加会重复计数）。
///
/// **V 不是逐位复现的承诺**：D4 的 V_0 由采样状态上的当前搜索分初始化，之后的拟合值迭代是近似解，
/// 与 D0 的"同一输入逐位相同"不同级（`brd-utility-v1.md` 的「可复现性」）。
///
/// 本类型不读文件、不读时钟、不持有策略状态：训练器装载 `utility.json` 后把这一份纯值交给
/// `BardPolicyOptions.Utility`，与 D3 的 `BardPrices` 同形。
/// </summary>
public sealed class BardUtility
{
    /// <summary>契约 schema（`docs/contracts/brd-utility-v1.md`）。</summary>
    public const string Schema = "brd-utility-v1";

    /// <summary>契约版本；v1 固定 <see cref="BardUtilityFeatures.Count"/> 个特征。</summary>
    public const int Version = 1;

    /// <summary>特征个数（装载、拟合与叶子三处共用同一个数）。</summary>
    public const int FeatureCount = BardUtilityFeatures.Count;

    /// <summary>战斗结束未知时的假想视界（毫秒）；特征 `fightEndKnown` 把它标成 0。</summary>
    public const long NominalHorizonMs = BardUtilityFeatures.NominalHorizonMs;

    private readonly double[] _coefficients;

    /// <summary>
    /// **事实哈希**：`brd-utility-v1` 的一份系数只对一份特征定义 + 一份职业事实表有效。
    /// 覆盖 `brd-utility-facts-v1` + `GeneratedFacts.FactsHash` + 44 个特征名（按顺序），
    /// 对 UTF-8 取 SHA-256 小写十六进制。特征增删/重排会自动换哈希。
    /// </summary>
    public static readonly string FactsHash = ComputeFactsHash();

    /// <summary>
    /// 造一份价值函数。系数长度必须等于 <see cref="FeatureCount"/> 且全部有限；拷贝一份，外部改数组
    /// 不影响已装配的策略。
    /// </summary>
    public BardUtility(IReadOnlyList<double> coefficients)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        if (coefficients.Count != FeatureCount)
        {
            throw new ArgumentException(
                $"A {Schema} value function needs {FeatureCount} coefficients, got {coefficients.Count}.",
                nameof(coefficients));
        }

        _coefficients = new double[FeatureCount];
        for (var index = 0; index < FeatureCount; index++)
        {
            var value = coefficients[index];
            if (!double.IsFinite(value))
            {
                throw new ArgumentException(
                    $"Coefficient '{BardUtilityFeatures.Names[index]}' is not finite ({value}).", nameof(coefficients));
            }

            _coefficients[index] = value;
        }
    }

    /// <summary>系数只读投影（顺序 = <see cref="BardUtilityFeatures.Names"/>）。</summary>
    public IReadOnlyList<double> Coefficients => _coefficients;

    /// <summary>系数全部有限（构造时已保证；装载端再判一次，与价格层同一条纪律）。</summary>
    public bool IsValid
    {
        get
        {
            for (var index = 0; index < _coefficients.Length; index++)
                if (!double.IsFinite(_coefficients[index]))
                    return false;
            return true;
        }
    }

    /// <summary>
    /// 这个节点/状态的价值 `V(s)`。**不分配、不读时钟**；`Utility` 为 null 的路径完全不进这里。
    /// </summary>
    /// <param name="roll">要估的节点。</param>
    /// <param name="frame">决策帧事实（与拟合时同一份）。</param>
    /// <param name="fightEndElapsedMs">绝对战斗结束时刻；≤ 0 = 不知道（用 <see cref="NominalHorizonMs"/>）。</param>
    public double Value(in BardRollout roll, in BardState frame, long fightEndElapsedMs)
    {
        Span<float> features = stackalloc float[FeatureCount];
        BardUtilityFeatures.Fill(in roll, in frame, fightEndElapsedMs, features);
        return Dot(features);
    }

    /// <summary>直接对一份已算好的特征向量取值（训练器复算/单测用）。</summary>
    public double Value(ReadOnlySpan<float> features)
    {
        if (features.Length < FeatureCount)
        {
            throw new ArgumentException(
                $"Feature vector needs {FeatureCount} values, got {features.Length}.", nameof(features));
        }

        return Dot(features);
    }

    private double Dot(ReadOnlySpan<float> features)
    {
        var value = 0d;
        for (var index = 0; index < FeatureCount; index++)
            value += _coefficients[index] * features[index];
        return value;
    }

    // factsHash 的规范输入：schema 标记 + 职业事实哈希 + 44 个特征名。没有墙钟、没有随机数。
    private static string ComputeFactsHash()
    {
        var builder = new StringBuilder(1_024);
        builder.Append("brd-utility-facts-v1\n");
        builder.Append(GeneratedFacts.FactsHash).Append('\n');
        foreach (var name in BardUtilityFeatures.Names)
            builder.Append(name).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
