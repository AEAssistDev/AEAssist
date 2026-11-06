using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 8 个手写估值口径的训练化投影。**唯一入口是 <see cref="FromTuning"/>**：10 维基因组里只有 DoT 刷新窗
/// 可训，其余七维取固定基准。
/// **夹取只在这里做一次**：<see cref="BardObservation"/> 与 <see cref="BardPolicy"/> 直接用结果。否则同一维
/// 会在两处各有一个边界，训练时的梯度与线上行为会对不上。
/// **先验逐项等于原先散落在消费点的硬编码常数**（8 000 / 45 000 / 60 / 7 / 140 / 700 /
/// 1 / 30 000）。
/// </summary>
public readonly record struct BardValuation
{
    // 基准值：**就是原先写死在 `BardObservation` 里的那几个数**，不是重新挑的。
    private const long DotRefreshWindowBaseMs = DefaultDotRefreshWindowMs;
    private const long SongOpportunityDivisorBaseMs = 45_000;
    private const float SameSongRepriceBase = 60f;
    private const float ApexSlopeBase = 7f;
    private const float ApexFloorBase = 140f;
    private const float ApexCapBase = 700f;
    private const long PartyBuffLookaheadBaseMs = 30_000;

    /// <summary>
    /// 伶牙俐齿刷新窗口的**先验**（毫秒）：8 000。
    /// 本项在决策侧无消费者（刷新判定走倍率比与安全策略）；仅作为先验保留。
    /// </summary>
    public const long DefaultDotRefreshWindowMs = 8_000;

    /// <summary>伶牙俐齿刷新窗口（毫秒）：仅由 <see cref="FromTuning"/> 读入并夹取存储，本项在决策侧无消费者。</summary>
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
    /// 四个爆发开关"现在交值多少"的倍率（0.4..2.5，**不乘基准**）。
    /// 只乘开关价，不乘"已经在窗内"的廉价价（猛者 120 / 乱射 100 那两档），否则会变成"爆发窗内也怂"。
    /// </summary>
    public float BurstSwitchScale { get; init; }

    /// <summary>第一层特征 23 的归一化尺度（毫秒，10 000..60 000），只喂第一层。</summary>
    public long PartyBuffLookaheadMs { get; init; }

    /// <summary>先验：每一维逐位等于原先的硬编码值。</summary>
    public static BardValuation Prior => new()
    {
        DotRefreshWindowMs = DotRefreshWindowBaseMs,
        SongOpportunityDivisorMs = SongOpportunityDivisorBaseMs,
        SameSongReprice = SameSongRepriceBase,
        ApexSlope = ApexSlopeBase,
        ApexFloor = ApexFloorBase,
        ApexCap = ApexCapBase,
        BurstSwitchScale = 1f,
        PartyBuffLookaheadMs = PartyBuffLookaheadBaseMs,
    };

    /// <summary>
    /// 从 10 维基因组 <see cref="BardTuning"/> 构造。**只有 DoT 刷新窗是可训的**（夹 3 000..15 000）；
    /// 其余七维取固定基准（10 维基因组里没有同义字段）。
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
}

