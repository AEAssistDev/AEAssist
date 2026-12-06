namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

// 量谱字段的身份。条件是对着字段说的，不是对着"诗人"说的——这是"加职业不改世界"的那一半。
//
// `Id` 是封闭枚举、`Name` 是失败原因里显示的词（例如"活动歌"）；`None` 表示"这条条件不引用量谱"。
// 字段怎么从载荷里读出来不在这里，在 `JobGaugeModel.ReadField` —— 那一层才是各职业自己的事。
public readonly record struct SimulatedGaugeField(SimulatedGaugeFieldId Id, string Name)
{
    // 这些 Name 是模拟器诊断消息里的显示名，直接出现在失败原因里（例如"活动歌"）。
    // 它们是中文字符串字面量，所以下面豁免 AEAS0001：这一层不做 i18n。
    // 改这些词等于改诊断消息的文本。
    #pragma warning disable AEAS0001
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

    /// <summary>诗人：已持有的尾声种类数（0..3）。派生字段——从三个 Coda 槽位数出来，不是载荷里的独立字段。</summary>
    public static SimulatedGaugeField CodaCount => new(SimulatedGaugeFieldId.CodaCount, "尾声种类数");

    // 下面四个是 Army's Muse / Army's Ethos 的剩余量。它们是世界侧本来就有的状态
    //（`BardGaugeModel` 的四个私有字段），只是从前没有任何读取口——于是推演侧算出来的 Muse/Ethos
    // 无法与世界对账，两边"看起来一致"只是因为没人比。
    //
    // 为什么单独给层数与剩余毫秒各一个 id，而不是合成一条"有没有 Muse"：推演侧存的是
    //（层数, 剩余毫秒）两个量，速度乘子只读层数、换歌继承只读剩余是否为正；
    // 合成一条就再也分不清"0 层但有剩余"与"有层且快到期"这两种不同的状态。

    /// <summary>诗人：Army's Muse 的层数（0..4）。</summary>
    public static SimulatedGaugeField MuseStacks => new(SimulatedGaugeFieldId.MuseStacks, "军神的加护层数");

    /// <summary>诗人：Army's Muse 的剩余毫秒（0 = 没有）。</summary>
    public static SimulatedGaugeField MuseRemainingMs => new(SimulatedGaugeFieldId.MuseRemainingMs, "军神的加护剩余");

    /// <summary>诗人：Army's Ethos 存下来的层数（0..4）。</summary>
    public static SimulatedGaugeField EthosStacks => new(SimulatedGaugeFieldId.EthosStacks, "军神的意志层数");

    /// <summary>诗人：Army's Ethos 的剩余毫秒（0 = 没有）。</summary>
    public static SimulatedGaugeField EthosRemainingMs => new(SimulatedGaugeFieldId.EthosRemainingMs, "军神的意志剩余");

    /// <summary>机工士枪管热度。</summary>
    public static SimulatedGaugeField Heat => new(SimulatedGaugeFieldId.Heat, "枪管热度");

    /// <summary>机工士电能。</summary>
    public static SimulatedGaugeField Battery => new(SimulatedGaugeFieldId.Battery, "电能");

    /// <summary>机工士过热标志；写入时给出层数，读取时返回是否仍在过热。</summary>
    public static SimulatedGaugeField Overheat => new(SimulatedGaugeFieldId.Overheat, "过热");

    /// <summary>机工士人偶是否在场。</summary>
    public static SimulatedGaugeField RobotActive => new(SimulatedGaugeFieldId.RobotActive, "人偶在场");
    #pragma warning restore AEAS0001
}

/// <summary>
/// 量谱字段的封闭名单。加职业 = 在这里加字段 + 在 `JobGaugeModel` 的实现里加读取支，
/// 世界那一侧的判定与描述一个字都不改。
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
    CodaCount,
    // 新字段一律追加在末尾：`Id` 的数值进了事实导出与保真比对（按名字发布，但调试日志里
    // 出现的是数值），插在中间会让既有读数整体错位。
    /// <summary>Army's Muse 层数（世界侧私有状态，不在 `BardGauge` 载荷里）。</summary>
    MuseStacks,
    /// <summary>Army's Muse 剩余毫秒。</summary>
    MuseRemainingMs,
    /// <summary>Army's Ethos 存储层数。</summary>
    EthosStacks,
    /// <summary>Army's Ethos 剩余毫秒。</summary>
    EthosRemainingMs,
    /// <summary>枪管热度。</summary>
    Heat,
    /// <summary>电能。</summary>
    Battery,
    /// <summary>过热。</summary>
    Overheat,
    /// <summary>人偶在场。</summary>
    RobotActive,
    /// <summary>白魔法师治疗百合。</summary>
    HealingLily,
    /// <summary>白魔法师血百合。</summary>
    BloodLily,
    /// <summary>白魔法师百合充能剩余毫秒。</summary>
    LilyRemainingMs,
    /// <summary>战士兽魂。</summary>
    Beast,
    /// <summary>诗人当前战歌生效以来的资源判定次数（模拟侧探针读数）。</summary>
    SongProcCount
}
