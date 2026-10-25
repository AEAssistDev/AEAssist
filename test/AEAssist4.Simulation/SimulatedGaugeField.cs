using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

// 量谱字段的身份。条件是**对着字段**说的，不是对着"诗人"说的——这是"加职业不改世界"的那一半。
//
// `Id` 是封闭枚举、`Name` 是失败原因里显示的词（例如"活动歌"）；`None` 表示"这条条件不引用量谱"。
// 字段**怎么从载荷里读出来**不在这里，在 `JobGaugeModel.ReadField` —— 那一层才是各职业自己的事。
public readonly record struct SimulatedGaugeField(SimulatedGaugeFieldId Id, string Name)
{
    /// <summary>不引用任何量谱字段（`OwnsStatus` 那类条件用）。默认值就是它。</summary>
    public static SimulatedGaugeField None => new(SimulatedGaugeFieldId.None, string.Empty);

    /// <summary>诗人：当前活动歌（`BardSong` 的数值，0 = 没在唱）。</summary>
    public static SimulatedGaugeField ActiveSong => new(SimulatedGaugeFieldId.ActiveSong, "活动歌");

    /// <summary>诗人：灵魂之声。</summary>
    public static SimulatedGaugeField SoulVoice => new(SimulatedGaugeFieldId.SoulVoice, "灵魂之声");

    /// <summary>诗人：诗心层数。</summary>
    public static SimulatedGaugeField Repertoire => new(SimulatedGaugeFieldId.Repertoire, "诗心");

    /// <summary>诗人：当前歌的剩余毫秒。</summary>
    public static SimulatedGaugeField SongRemainingMs => new(SimulatedGaugeFieldId.SongRemainingMs, "歌剩余");

    /// <summary>诗人：已持有的尾声种类数（0..3）。**派生字段**——从三个 Coda 槽位数出来，不是载荷里的独立字段。</summary>
    public static SimulatedGaugeField CodaCount => new(SimulatedGaugeFieldId.CodaCount, "尾声种类数");
}

/// <summary>
/// 量谱字段的封闭名单。加职业 = 在这里加字段 + 在 `JobGaugeModel` 的实现里加读取支，
/// 世界那一侧的判定与描述**一个字都不改**。
/// </summary>
public enum SimulatedGaugeFieldId : byte
{
    /// <summary>不引用任何字段。</summary>
    None,
    /// <summary>活动歌。</summary>
    ActiveSong,
    /// <summary>灵魂之声。</summary>
    SoulVoice,
    /// <summary>诗心。</summary>
    Repertoire,
    /// <summary>歌剩余毫秒。</summary>
    SongRemainingMs,
    /// <summary>尾声种类数（由三个 Coda 槽位派生）。</summary>
    CodaCount
}
