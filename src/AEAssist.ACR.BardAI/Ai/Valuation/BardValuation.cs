namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 8 个手写估值口径的训练化投影。旧 388 维扁平权重末尾的 8 维是**原始系数**，本类型把它们按
/// "基准 × (1 + w) → 夹取"算成实际值。
/// **夹取只在这里做一次**：<see cref="BardObservation"/> 与 <see cref="BardPolicy"/> 直接用结果。否则同一维
/// 会在两处各有一个边界，训练时的梯度与线上行为会对不上。
/// **先验全 0 ⇒ 每一项逐位等于 2026-10-26 之前的硬编码常数**（8 000 / 45 000 / 60 / 7 / 140 / 700 /
/// 1 / 30 000）——这是本任务的零回退硬保证。
/// 两个入口：生产走 <see cref="FromTuning"/>（目前只有 DoT 刷新窗可训）；<see cref="FromWeights"/> 是旧
/// 388 布局的解码器，只留给 <see cref="BardTuning.FromWeights"/> 读旧文件。
/// </summary>
public readonly record struct BardValuation
{
    // 基准值：**就是改造前写死在 `BardObservation` 里的那几个数**，不是重新挑的。
    private const long DotRefreshWindowBaseMs = DefaultDotRefreshWindowMs;
    private const long SongOpportunityDivisorBaseMs = 45_000;
    private const float SameSongRepriceBase = 60f;
    private const float ApexSlopeBase = 7f;
    private const float ApexFloorBase = 140f;
    private const float ApexCapBase = 700f;
    private const long PartyBuffLookaheadBaseMs = 30_000;

    /// <summary>
    /// 伶牙俐齿刷新窗口的**先验**（毫秒）：DoT 剩余 ≤ 它才值得为一个 GCD 花掉伶牙俐齿。它是
    /// `BardObservation` 改造前写死的 8 000，也是搜索侧候选资格（`BardSequenceSearch.IronJawsDue`）用的数。
    /// </summary>
    public const long DefaultDotRefreshWindowMs = 8_000;

    /// <summary>伶牙俐齿刷新窗口（毫秒）：DoT 剩余 ≤ 它才计刷新价值（3 000..15 000）。</summary>
    public long DotRefreshWindowMs { get; init; }

    /// <summary>换歌估值的分母（毫秒）：`当前歌价值 × 剩余 / 它` 是拍掉剩余时间的机会成本（20 000..90 000）。</summary>
    public long SongOpportunityDivisorMs { get; init; }

    /// <summary>同歌重唱价（0..200）：重唱同一首只是续时长，不值一个新歌的价值。</summary>
    public float SameSongReprice { get; init; }

    /// <summary>绝峰箭斜率：每点灵魂之声值多少威力（2..15）。</summary>
    public float ApexSlope { get; init; }

    /// <summary>绝峰箭下限（100..220）：低灵魂之声是便宜，不是禁止。</summary>
    public float ApexFloor { get; init; }

    /// <summary>绝峰箭上限（400..800）。</summary>
    public float ApexCap { get; init; }

    /// <summary>
    /// 四个爆发开关"现在交值多少"的倍率（0.4..2.5，**不再乘基准**）。
    /// 只乘开关价，不乘"已经在窗内"的廉价价（猛者 120 / 乱射 100 那两档），否则会变成"爆发窗内也怂"。
    /// </summary>
    public float BurstSwitchScale { get; init; }

    /// <summary>第一层特征 23 的归一化尺度（毫秒，10 000..60 000），只喂第一层。</summary>
    public long PartyBuffLookaheadMs { get; init; }

    /// <summary>先验（权重全 0）：每一项逐位等于改造前的硬编码值。</summary>
    public static BardValuation Prior => FromWeights(default);

    /// <summary>
    /// 从 10 维基因组 <see cref="BardTuning"/> 构造。**只有 DoT 刷新窗是可训的**（夹 3 000..15 000）；
    /// 其余七维取既有语义的默认值——它们在旧 388 布局里是估值段的后七格，新基因组里没有同义字段。
    /// 先验路径逐位不变：<see cref="BardTuning.DotRefreshWindowMs"/> 的 8 000 与
    /// <see cref="DefaultDotRefreshWindowMs"/> 是同一个数。
    /// </summary>
    public static BardValuation FromTuning(BardTuning tuning) => new()
    {
        DotRefreshWindowMs = Math.Clamp(tuning.DotRefreshWindowMs, 3_000L, 15_000L),
        SongOpportunityDivisorMs = SongOpportunityDivisorBaseMs,
        SameSongReprice = SameSongRepriceBase,
        ApexSlope = ApexSlopeBase,
        ApexFloor = ApexFloorBase,
        ApexCap = ApexCapBase,
        BurstSwitchScale = 1f,
        PartyBuffLookaheadMs = PartyBuffLookaheadBaseMs,
    };

    /// <summary>
    /// 从**旧 388 维扁平权重**读出末尾的估值段（下标 = 380 + slot）。短于估值段的 span（含 <c>default</c>）
    /// 按先验处理：缺失的维当 0，不猜别的基准。新基因组走 <see cref="FromTuning"/>。
    /// </summary>
    /// <param name="weights">旧 388 维扁平权重（或它的前缀）。</param>
    public static BardValuation FromWeights(ReadOnlySpan<float> weights)
    {
        // 每个值先按公式算、再夹到契约边界；夹取是这一维唯一的边界声明。
        var dotRefreshWindowMs = ScaleMs(Weight(weights, 0), DotRefreshWindowBaseMs, 3_000, 15_000);
        var songOpportunityDivisorMs = ScaleMs(Weight(weights, 1), SongOpportunityDivisorBaseMs, 20_000, 90_000);
        var sameSongReprice = ScaleFloat(Weight(weights, 2), SameSongRepriceBase, 0f, 200f);
        var apexSlope = ScaleFloat(Weight(weights, 3), ApexSlopeBase, 2f, 15f);
        var apexFloor = ScaleFloat(Weight(weights, 4), ApexFloorBase, 100f, 220f);
        var apexCap = ScaleFloat(Weight(weights, 5), ApexCapBase, 400f, 800f);
        var burstSwitchScale = Math.Clamp(1f + Weight(weights, 6), 0.4f, 2.5f);
        var partyBuffLookaheadMs = ScaleMs(Weight(weights, 7), PartyBuffLookaheadBaseMs, 10_000, 60_000);

        // floor/cap 的相互约束：两个值各自夹好之后再校正一次，保证 floor 至少比 cap 低 100。
        // 按今天的上下界（floor ≤ 220、cap ≥ 400）这条分支到不了；**它仍然是公开的纯函数**，
        // 因为"以后有人把边界改宽"正是它要挡的事，而不可达的分支写在这里没人测得到。
        apexFloor = FloorWithinCap(apexFloor, apexCap);

        return new BardValuation
        {
            DotRefreshWindowMs = dotRefreshWindowMs,
            SongOpportunityDivisorMs = songOpportunityDivisorMs,
            SameSongReprice = sameSongReprice,
            ApexSlope = apexSlope,
            ApexFloor = apexFloor,
            ApexCap = apexCap,
            BurstSwitchScale = burstSwitchScale,
            PartyBuffLookaheadMs = partyBuffLookaheadMs,
        };
    }

    /// <summary>
    /// 绝峰箭下限与上限的相互约束：下限必须至少比上限低 100，否则 `Clamp(floor + slope*x, floor, cap)`
    /// 会把斜率整段吃掉。今天的边界到不了这里，但边界**可能被改**，所以校正单独做成纯函数。
    /// </summary>
    /// </summary>
    /// <param name="floor">已经夹到自己边界里的下限。</param>
    /// <param name="cap">已经夹到自己边界里的上限。</param>
    public static float FloorWithinCap(float floor, float cap) =>
        floor > cap - 100f ? cap - 100f : floor;

    // 读第 slot 维；span 不够长（先验/旧布局前缀）按 0 处理。旧 388 布局的估值段起点 = 388 − 8 = 380。
    private const int LegacyValuationOffset = BardTuning.LegacyCount - 8;

    private static float Weight(ReadOnlySpan<float> weights, int slot)
    {
        var index = LegacyValuationOffset + slot;
        return index < weights.Length ? weights[index] : 0f;
    }

    // 毫秒维：双精度算完夹取，再截成 long（基准都是整数，先验 0 时逐位回到原值）。
    private static long ScaleMs(float weight, long baseValue, long lower, long upper) =>
        (long)Math.Clamp(baseValue * (1.0 + weight), lower, upper);

    // 威力/倍率维：float 算完夹取。先验 0 时 `base × 1f` 逐位等于 base。
    private static float ScaleFloat(float weight, float baseValue, float lower, float upper) =>
        Math.Clamp(baseValue * (1f + weight), lower, upper);
}
