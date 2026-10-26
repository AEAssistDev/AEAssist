using System.Security.Cryptography;
using System.Text;
using AEAssist.ACR.Shared;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// D4 价值函数的**模型形状**（`brd-utility-v1` 的 `model` 字段）。
/// <list type="bullet">
/// <item><see cref="State"/>：第一轮的 `V(s)`——44 个状态特征，叶子用 `Damage + V(s)`。</item>
/// <item><see cref="Advantage"/>：第二轮的 `Q(s, a)`——44 个状态特征 + 21 个动作特征
///       （<see cref="BardUtilityActionFeatures"/>），叶子用 `Damage + max_a Q(s_leaf, a)`。
///       同一决策帧上状态主项对所有动作相同，所以 `argmax_a Q = argmax_a (Q − V)`；比较的是动作，
///       不是 V 的水平。</item>
/// </list>
/// </summary>
public enum BardUtilityModel : byte
{
    State = 0,
    Advantage = 1,
}

/// <summary>
/// D4 的续期价值（`brd-utility-v1`）。<see cref="BardUtilityModel.State"/> 时是
/// `V(s) = Σ β_i · f_i(s)`（第一轮）；<see cref="BardUtilityModel.Advantage"/> 时是
/// `Q(s, a) = Σ β_i · f_i(s) + Σ γ_j · g_j(s, a)`（第二轮，动作条件模型）。
///
/// **默认不存在**：<see cref="BardPolicyOptions.Utility"/> 为 null 时 <see cref="BardSequenceSearch"/>
/// 的叶子与没有这一层时逐位相同（一次空判都不多）。非 null 时叶分换成 `roll.Damage + Value(...)`：
/// 状态模型返回 `V(s)`；优势模型返回 `max_a Q(s, a)`（候选面 = 采样器的**诊断 GCD 面**：只含
/// `Rollout.CanUse` + DoT 黑名单 + 伶牙俐齿前提，不含三道资格门）。优势模型的**第一槽 GCD** 另由
/// 搜索在决策帧上取 `argmax_a Q(s,a)`（生产候选面）钉死；两种模型都**替换** `TerminalStock`
/// （训练目标已包含状态里的 DoT 剩余，两项并加会重复计数）。
///
/// **不是逐位复现的承诺**：拟合是近似解（岭回归 / 有限轮迭代），与 D0 的"同一输入逐位相同"不同级
/// （`brd-utility-v1.md` 的「可复现性」）。
///
/// 本类型不读文件、不读时钟、不持有策略状态：训练器装载 `utility.json` 后把这一份纯值交给
/// `BardPolicyOptions.Utility`，与 D3 的 `BardPrices` 同形。
/// </summary>
public sealed class BardUtility
{
    /// <summary>契约 schema（`docs/contracts/brd-utility-v1.md`）。</summary>
    public const string Schema = "brd-utility-v1";

    /// <summary>契约版本；v1 的 `model` 字段只追加、不重排特征。</summary>
    public const int Version = 1;

    /// <summary>状态特征个数（装载、拟合与叶子三处共用同一个数）。</summary>
    public const int FeatureCount = BardUtilityFeatures.Count;

    /// <summary>动作特征个数（只有 <see cref="BardUtilityModel.Advantage"/> 用）。</summary>
    public const int ActionFeatureCount = BardUtilityActionFeatures.Count;

    /// <summary>优势模型的系数个数 = 状态特征 + 动作特征。</summary>
    public const int AdvantageFeatureCount = FeatureCount + ActionFeatureCount;

    /// <summary>战斗结束未知时的假想视界（毫秒）；特征 `fightEndKnown` 把它标成 0。</summary>
    public const long NominalHorizonMs = BardUtilityFeatures.NominalHorizonMs;

    private readonly double[] _coefficients;

    /// <summary>优势模型的特征名（状态 44 + 动作 21，顺序 = 系数下标）。</summary>
    public static readonly string[] AdvantageFeatureNames =
    [
        .. BardUtilityFeatures.Names,
        .. BardUtilityActionFeatures.Names,
    ];

    /// <summary>
    /// **事实哈希**（状态模型）：`brd-utility-v1` 的一份系数只对一份特征定义 + 一份职业事实表有效。
    /// 覆盖 `brd-utility-facts-v1` + `GeneratedFacts.FactsHash` + 44 个状态特征名（按顺序），
    /// 对 UTF-8 取 SHA-256 小写十六进制。特征增删/重排会自动换哈希。
    /// </summary>
    public static readonly string FactsHash = ComputeFactsHash(FeatureCount);

    /// <summary>
    /// **事实哈希**（优势模型）：同一条规则，但特征名 = 44 个状态特征 + 21 个动作特征（按顺序）。
    /// 状态模型的哈希因此逐字不变（第一轮的 `utility.json` 仍能装载）。
    /// </summary>
    public static readonly string AdvantageFactsHash = ComputeFactsHash(AdvantageFeatureCount);

    // 诊断 GCD 面（与 `UtilitySampler` 的动作枚举同一条）：只保留 GCD lane，热路径每帧只遍历这 11 个。
    private static readonly BardAction[] GcdActions = BuildGcdActions();

    /// <summary>模型形状（`state` = 第一轮，`advantage` = 第二轮）。</summary>
    public BardUtilityModel Model { get; }

    /// <summary>
    /// 造一份**状态模型**（第一轮口径）。系数长度必须等于 <see cref="FeatureCount"/> 且全部有限；
    /// 拷贝一份，外部改数组不影响已装配的策略。
    /// </summary>
    public BardUtility(IReadOnlyList<double> coefficients)
        : this(BardUtilityModel.State, coefficients)
    {
    }

    /// <summary>
    /// 造一份价值函数。系数长度必须等于该模型的系数个数且全部有限；拷贝一份，外部改数组不影响
    /// 已装配的策略。
    /// </summary>
    public BardUtility(BardUtilityModel model, IReadOnlyList<double> coefficients)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        if (model is not (BardUtilityModel.State or BardUtilityModel.Advantage))
            throw new ArgumentOutOfRangeException(nameof(model), model, "unknown utility model");
        var expected = CoefficientCountOf(model);
        if (coefficients.Count != expected)
        {
            throw new ArgumentException(
                $"A {Schema} {ModelName(model)} value function needs {expected} coefficients, "
                + $"got {coefficients.Count}.",
                nameof(coefficients));
        }

        Model = model;
        _coefficients = new double[expected];
        for (var index = 0; index < expected; index++)
        {
            var value = coefficients[index];
            if (!double.IsFinite(value))
            {
                throw new ArgumentException(
                    $"Coefficient '{FeatureNameOf(model, index)}' is not finite ({value}).", nameof(coefficients));
            }

            _coefficients[index] = value;
        }
    }

    /// <summary>系数只读投影（顺序 = 该模型的特征名顺序）。</summary>
    public IReadOnlyList<double> Coefficients => _coefficients;

    /// <summary>这份模型的系数个数。</summary>
    public int CoefficientCount => _coefficients.Length;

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

    /// <summary>模型名（`state` / `advantage`，契约字段的值）。</summary>
    public static string ModelName(BardUtilityModel model) => model switch
    {
        BardUtilityModel.State => "state",
        BardUtilityModel.Advantage => "advantage",
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, "unknown utility model"),
    };

    /// <summary>按模型解析 `model` 字段的值；空 = 第一轮的 `state`（向后兼容）。</summary>
    public static bool TryParseModel(string? name, out BardUtilityModel model)
    {
        if (string.IsNullOrEmpty(name))
        {
            model = BardUtilityModel.State;
            return true;
        }

        switch (name)
        {
            case "state":
                model = BardUtilityModel.State;
                return true;
            case "advantage":
                model = BardUtilityModel.Advantage;
                return true;
            default:
                model = BardUtilityModel.State;
                return false;
        }
    }

    /// <summary>一个模型的系数个数。</summary>
    public static int CoefficientCountOf(BardUtilityModel model) => model switch
    {
        BardUtilityModel.State => FeatureCount,
        BardUtilityModel.Advantage => AdvantageFeatureCount,
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, "unknown utility model"),
    };

    /// <summary>一个模型的特征名（顺序 = 系数下标；进 `utilityHash`）。</summary>
    public static IReadOnlyList<string> FeatureNamesOf(BardUtilityModel model) => model switch
    {
        BardUtilityModel.State => BardUtilityFeatures.Names,
        BardUtilityModel.Advantage => AdvantageFeatureNames,
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, "unknown utility model"),
    };

    /// <summary>一个模型的事实哈希（`UtilityDocument` 装载/落盘用同一个）。</summary>
    public static string FactsHashOf(BardUtilityModel model) => model switch
    {
        BardUtilityModel.State => FactsHash,
        BardUtilityModel.Advantage => AdvantageFactsHash,
        _ => throw new ArgumentOutOfRangeException(nameof(model), model, "unknown utility model"),
    };

    /// <summary>
    /// 这个节点/状态的取值。状态模型 = `V(s)`；优势模型 = `max_a Q(s, a)`（候选面见类注释）。
    /// **不分配、不读时钟**；`Utility` 为 null 的路径完全不进这里。
    /// </summary>
    /// <param name="roll">要估的节点。</param>
    /// <param name="frame">决策帧事实（与拟合时同一份）。</param>
    /// <param name="fightEndElapsedMs">绝对战斗结束时刻；≤ 0 = 不知道（用 <see cref="NominalHorizonMs"/>）。</param>
    public double Value(in BardRollout roll, in BardState frame, long fightEndElapsedMs)
    {
        Span<float> stateFeatures = stackalloc float[FeatureCount];
        BardUtilityFeatures.Fill(in roll, in frame, fightEndElapsedMs, stateFeatures);
        return Model == BardUtilityModel.State
            ? DotState(stateFeatures)
            : BestActionValue(in roll, in frame, stateFeatures);
    }

    /// <summary>
    /// 显式取一个动作的 `Q(s, a)`（只有优势模型有定义；诊断/单测用，不判候选资格）。
    /// 状态模型调用会抛 <see cref="InvalidOperationException"/>。
    /// </summary>
    public double ActionValue(
        in BardRollout roll, in BardState frame, long fightEndElapsedMs, BardAction action)
    {
        if (Model != BardUtilityModel.Advantage)
            throw new InvalidOperationException("Action-conditioned values require the advantage model.");
        Span<float> stateFeatures = stackalloc float[FeatureCount];
        BardUtilityFeatures.Fill(in roll, in frame, fightEndElapsedMs, stateFeatures);
        Span<float> actionFeatures = stackalloc float[ActionFeatureCount];
        BardUtilityActionFeatures.Fill(action, stateFeatures, actionFeatures);
        return DotState(stateFeatures) + DotActions(actionFeatures);
    }

    /// <summary>
    /// 优势模型的 greedy 选择：诊断 GCD 面上 `argmax_a Q(s, a)`。没有可选动作时返回 false，
    /// 值由调用方按状态主项处理（`Value` 会退回 `V(s)`）。
    /// </summary>
    public bool TryBestAction(
        in BardRollout roll,
        in BardState frame,
        long fightEndElapsedMs,
        out BardAction action,
        out double value)
    {
        if (Model != BardUtilityModel.Advantage)
            throw new InvalidOperationException("Action-conditioned values require the advantage model.");
        Span<float> stateFeatures = stackalloc float[FeatureCount];
        BardUtilityFeatures.Fill(in roll, in frame, fightEndElapsedMs, stateFeatures);
        return TryBestAction(in roll, in frame, stateFeatures, out action, out value);
    }

    /// <summary>直接对一份已算好的**状态**特征向量取值（训练器复算/单测用；优势模型请用
    /// <see cref="ActionValue"/>）。</summary>
    public double Value(ReadOnlySpan<float> features)
    {
        if (Model != BardUtilityModel.State)
            throw new InvalidOperationException("A pre-computed state feature vector only applies to the state model.");
        if (features.Length < FeatureCount)
        {
            throw new ArgumentException(
                $"Feature vector needs {FeatureCount} values, got {features.Length}.", nameof(features));
        }

        return DotState(features);
    }

    // 优势模型的最大化：状态主项只算一次，动作特征逐候选算。候选面与采样器一致（诊断 GCD 面）。
    private double BestActionValue(in BardRollout roll, in BardState frame, ReadOnlySpan<float> stateFeatures)
    {
        var stateValue = DotState(stateFeatures);
        var best = stateValue;
        Span<float> actionFeatures = stackalloc float[ActionFeatureCount];
        foreach (var action in GcdActions)
        {
            if (!Eligible(in roll, in frame, action))
                continue;
            BardUtilityActionFeatures.Fill(action, stateFeatures, actionFeatures);
            var value = stateValue + DotActions(actionFeatures);
            if (value > best)
                best = value;
        }

        return best;
    }

    private bool TryBestAction(
        in BardRollout roll,
        in BardState frame,
        ReadOnlySpan<float> stateFeatures,
        out BardAction action,
        out double value)
    {
        var stateValue = DotState(stateFeatures);
        action = default;
        value = stateValue;
        var found = false;
        Span<float> actionFeatures = stackalloc float[ActionFeatureCount];
        foreach (var candidate in GcdActions)
        {
            if (!Eligible(in roll, in frame, candidate))
                continue;
            BardUtilityActionFeatures.Fill(candidate, stateFeatures, actionFeatures);
            var candidateValue = stateValue + DotActions(actionFeatures);
            if (!found || candidateValue > value)
            {
                found = true;
                action = candidate;
                value = candidateValue;
            }
        }

        return found;
    }

    // 候选资格与 `UtilitySampler` 的动作枚举逐条相同：GCD lane + `CanUse`（复唱/前提）+ DoT 黑名单
    // + 伶牙俐齿的"两条 DoT 至少一条在场"硬前提。三道资格门（到期/80 点/切歌相位）**不在这里**：
    // 模型是在关掉它们的诊断面上拟合的，叶子用同一个面取值才不会自证循环。
    private static bool Eligible(in BardRollout roll, in BardState frame, BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        if ((def.Tags & BardActionTag.Gcd) == 0)
            return false;
        if (frame.CurrentTarget.IsDotBlacklisted
            && (def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
        {
            return false;
        }

        if (!roll.CanUse(action))
            return false;
        return action != BardAction.IronJaws
               || roll.CausticRemainingMs > 0
               || roll.StormRemainingMs > 0;
    }

    private double DotState(ReadOnlySpan<float> stateFeatures)
    {
        var value = 0d;
        for (var index = 0; index < FeatureCount; index++)
            value += _coefficients[index] * stateFeatures[index];
        return value;
    }

    private double DotActions(ReadOnlySpan<float> actionFeatures)
    {
        var value = 0d;
        for (var index = 0; index < ActionFeatureCount; index++)
            value += _coefficients[FeatureCount + index] * actionFeatures[index];
        return value;
    }

    private static string FeatureNameOf(BardUtilityModel model, int index) =>
        model == BardUtilityModel.State
            ? BardUtilityFeatures.Names[index]
            : AdvantageFeatureNames[index];

    private static BardAction[] BuildGcdActions()
    {
        var actions = new List<BardAction>(11);
        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            if ((BardActions.Of(action).Tags & BardActionTag.Gcd) != 0)
                actions.Add(action);
        }

        return actions.ToArray();
    }

    // factsHash 的规范输入：schema 标记 + 职业事实哈希 + 该模型的全部特征名。没有墙钟、没有随机数。
    private static string ComputeFactsHash(int featureCount)
    {
        var builder = new StringBuilder(1_024);
        builder.Append("brd-utility-facts-v1\n");
        builder.Append(GeneratedFacts.FactsHash).Append('\n');
        var names = featureCount == FeatureCount ? BardUtilityFeatures.Names : AdvantageFeatureNames;
        foreach (var name in names)
            builder.Append(name).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
