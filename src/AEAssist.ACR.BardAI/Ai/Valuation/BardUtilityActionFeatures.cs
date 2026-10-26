namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// D4 第二轮的**动作条件特征** `g(s, a)`（`brd-utility-v1` 的 `model = "advantage"`）。
///
/// 第一轮只学 `V(s)`，把 44 个状态特征直接当成价值；DoT 剩余与时间强共线，分区岭回归之后
/// `causticRemainingOf45s` / `stormRemainingOf45s` 仍是负系数，叶子（`Damage + V(s')`）因此惩罚
/// "刷新后 DoT 剩余变高"这一个事实，DoT 覆盖率崩到 34–56 %。根因是**状态 × 动作的交互项不在函数类里**：
/// "这一发是刷新"与"刷新时 DoT 还剩多久"是两件事，状态单独说不出来。
///
/// 这一层把候选 GCD 的动作类别与关键交互补上，使模型可以表达
/// <c>Q(s, a) = Σ β_i f_i(s) + Σ γ_j g_j(s, a)</c>。**状态主项在同一个决策帧上对所有动作相同**，
/// 所以 <c>argmax_a Q(s, a) = argmax_a A(s, a)</c>（`A = Q − V`，`V(s) = max_a Q(s, a)`）——
/// 第二轮比较的是动作，不是 V 的水平。所有交互都从**已经算好的 44 个状态特征**派生（乘一个动作
/// 类别指示量），不另读时钟、不用随机数，拟合端与热路径读同一份定义。
/// </summary>
public static class BardUtilityActionFeatures
{
    /// <summary>动作特征个数（= <see cref="Names"/> 的长度；随模型进 `utilityHash`）。</summary>
    public const int Count = 21;

    /// <summary>
    /// 动作特征名（**顺序即下标**，进 `utilityHash`）。7 个类别指示量 + 14 个状态×动作交互；
    /// "other"（既不是刷新、填充、proc、绝峰/爆破、歌）是**参考类别**，不单列——否则 7 个指示量
    /// 与状态里的 `bias` 列完全共线。
    /// </summary>
    public static readonly string[] Names =
    [
        // 动作类别：候选 GCD 的六类 + 歌（歌是 oGCD，GCD lane 采不到，系数因此恒为 0；
        // 保留它是为了把"动作类别"这套编码补全，换成含歌的动作面时不用改契约）。
        "isCausticRefresh",
        "isStormRefresh",
        "isIronJawsRefresh",
        "isFiller",
        "isProcSpender",
        "isApexOrBlast",
        "isSong",
        // 状态 × 动作：状态主项在帧内被消掉，靠这些交互表达"什么时候做这一发"。
        "causticRemainingXIsCausticRefresh",
        "stormRemainingXIsStormRefresh",
        "minDotRemainingXIsIronJaws",
        "dotMissingOrLowXIsDotRefresh",
        "nextDotTickXIsDotRefresh",
        "targetLifeXIsDotRefresh",
        "soulVoiceXIsProcSpender",
        "soulVoiceXIsApexOrBlast",
        "repertoireXIsApexOrBlast",
        "blastReadyXIsApexOrBlast",
        "burstRemainingXIsApexOrBlast",
        "partyBuffActiveXIsApexOrBlast",
        "hawksEyeXIsProcSpender",
        "barrageRemainingXIsProcSpender",
    ];

    // 状态特征下标**按名字解析**（特征表是 append-only 的契约，但写死下标在重排时会静默错位；
    // 与 `UtilityFit.ResolveTrendColumns` 同一条纪律）。任一名字缺失即构造失败，不猜。
    private static readonly int SoulVoice = IndexOf("soulVoiceOf100");
    private static readonly int Repertoire = IndexOf("repertoireOf3");
    private static readonly int CausticRemaining = IndexOf("causticRemainingOf45s");
    private static readonly int StormRemaining = IndexOf("stormRemainingOf45s");
    private static readonly int BlastReady = IndexOf("blastReady");
    private static readonly int HawksEyeRemaining = IndexOf("hawksEyeRemainingOf30s");
    private static readonly int BarrageRemaining = IndexOf("barrageRemainingOf10s");
    private static readonly int RagingRemaining = IndexOf("ragingRemainingOf20s");
    private static readonly int BattleVoiceRemaining = IndexOf("battleVoiceRemainingOf20s");
    private static readonly int RadiantFinaleRemaining = IndexOf("radiantFinaleRemainingOf20s");
    private static readonly int PartyBuffActive = IndexOf("partyBuffActive");
    private static readonly int NextDotTick = IndexOf("nextDotTickOf3000ms");
    private static readonly int TargetLife = IndexOf("targetLifeOf45s");

    // "DoT 快没了"的门槛：6 秒（归一化后的同一口径，不写死 45 000 的分母）。
    private static readonly float LowDotRemaining = 6_000f / BardRollout.DotDurationMs;

    /// <summary>
    /// 写入一份动作特征。<paramref name="stateFeatures"/> 是同一状态的 44 个状态特征（顺序 = 
    /// <see cref="BardUtilityFeatures.Names"/>）；<paramref name="destination"/> 至少 <see cref="Count"/> 个槽。
    /// 同一个 `(state, action)` 一定给同一组数。
    /// </summary>
    public static void Fill(BardAction action, ReadOnlySpan<float> stateFeatures, Span<float> destination)
    {
        if (stateFeatures.Length < BardUtilityFeatures.Count)
        {
            throw new ArgumentException(
                $"State feature vector needs {BardUtilityFeatures.Count} values, got {stateFeatures.Length}.",
                nameof(stateFeatures));
        }

        if (destination.Length < Count)
        {
            throw new ArgumentException(
                $"Action feature buffer needs {Count} slots, got {destination.Length}.", nameof(destination));
        }

        var isCaustic = action == BardAction.CausticBite;
        var isStorm = action == BardAction.Stormbite;
        var isIronJaws = action == BardAction.IronJaws;
        var isFiller = action is BardAction.BurstShot or BardAction.Ladonsbite;
        var isProcSpender = action is BardAction.RefulgentArrow or BardAction.Shadowbite
            or BardAction.ResonantArrow or BardAction.RadiantEncore;
        var isApexOrBlast = action is BardAction.ApexArrow or BardAction.BlastArrow;
        var isSong = action is BardAction.WanderersMinuet or BardAction.MagesBallad or BardAction.ArmysPaeon;

        var causticRemaining = stateFeatures[CausticRemaining];
        var stormRemaining = stateFeatures[StormRemaining];
        var anyDotRefresh = isCaustic || isStorm || isIronJaws;
        var dotMissingOrLow = causticRemaining < LowDotRemaining || stormRemaining < LowDotRemaining;
        var burstRemaining = Math.Max(
            stateFeatures[RagingRemaining],
            Math.Max(stateFeatures[BattleVoiceRemaining], stateFeatures[RadiantFinaleRemaining]));

        destination[0] = Flag(isCaustic);
        destination[1] = Flag(isStorm);
        destination[2] = Flag(isIronJaws);
        destination[3] = Flag(isFiller);
        destination[4] = Flag(isProcSpender);
        destination[5] = Flag(isApexOrBlast);
        destination[6] = Flag(isSong);

        destination[7] = causticRemaining * destination[0];
        destination[8] = stormRemaining * destination[1];
        destination[9] = Math.Min(causticRemaining, stormRemaining) * destination[2];
        destination[10] = (dotMissingOrLow ? 1f : 0f) * (anyDotRefresh ? 1f : 0f);
        destination[11] = stateFeatures[NextDotTick] * (anyDotRefresh ? 1f : 0f);
        destination[12] = stateFeatures[TargetLife] * (anyDotRefresh ? 1f : 0f);
        destination[13] = stateFeatures[SoulVoice] * destination[4];
        destination[14] = stateFeatures[SoulVoice] * destination[5];
        destination[15] = stateFeatures[Repertoire] * destination[5];
        destination[16] = stateFeatures[BlastReady] * destination[5];
        destination[17] = burstRemaining * destination[5];
        destination[18] = stateFeatures[PartyBuffActive] * destination[5];
        destination[19] = stateFeatures[HawksEyeRemaining] * destination[4];
        destination[20] = stateFeatures[BarrageRemaining] * destination[4];
    }

    /// <summary>动作是否属于 DoT 刷新（含伶牙俐齿）。</summary>
    public static bool IsDotRefresh(BardAction action) =>
        action is BardAction.CausticBite or BardAction.Stormbite or BardAction.IronJaws;

    private static float Flag(bool value) => value ? 1f : 0f;

    private static int IndexOf(string name)
    {
        var found = Array.IndexOf(BardUtilityFeatures.Names, name);
        if (found < 0)
        {
            throw new InvalidOperationException(
                $"Action feature input '{name}' is missing from BardUtilityFeatures.Names.");
        }

        return found;
    }
}
