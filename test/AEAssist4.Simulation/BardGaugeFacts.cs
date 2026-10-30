using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

/// <summary>
/// 诗人量谱的**数值事实**：唯一的声明处。量谱模型与事实导出器都读这一份，
/// 于是"模型里的数"与"发布出去的数"不可能各写一次而互相跑开。
///
/// <para>
/// 为什么单独有这么一个类型，而不是直接从 <see cref="BardGaugeModel"/> 读：
/// 量谱模型是内部的实现类（它持可变状态、有一堆私有字段），而事实导出器在另一个工程里、
/// 只要数不要状态。把这十几个数抬出来，既让导出器读得到，也不会顺手把模型的内部形状暴露出去。
/// </para>
/// <para>
/// <b>这里只放数值与一次性规则，不放"怎么用"</b>。谁在什么时候给诗心、复唱减少怎么结算，
/// 那是世界的机制，属于 <see cref="BardGaugeModel"/>；这里只回答"上限是多少、持续多久、几拍给一次"。
/// </para>
/// <para>
/// 出处见各成员的注释：官方 Job Guide 7.5、xivanalysis 状态表、2026-10-18 真机日志，
/// 以及本仓的知识文档。**改任何一个数都必须同时改出处**，否则下一次审计无从判断谁对。
/// </para>
/// </summary>
public static class BardGaugeFacts
{
    /// <summary>灵魂之声上限。出处：官方职业技能表 Apex Arrow 的灵魂之声条（0..100）。</summary>
    public const int MaxSoulVoice = 100;

    /// <summary>
    /// 诗心上限按**当前战歌**分：放浪神 3、军神 4、贤者 0（不显示层数）。
    /// 出处：真机 2026-10-18 日志与客户端说明（放浪神"最大档数：3档"、军神"最大档数：4档"）。
    /// </summary>
    public static int MaxRepertoireFor(BardSong song) => song switch
    {
        BardSong.ArmysPaeon => 4,
        BardSong.WanderersMinuet => 3,
        _ => 0
    };

    /// <summary>
    /// Army's Muse 的速度曲线：1/2/3/4 层分别加速 1% / 2% / 4% / 12%。
    /// 出处：官方 Job Guide 7.5（**不是**每层 3%）。返回 0 表示没有加速。
    /// </summary>
    public static float MuseSpeedFor(int stacks) => MuseSpeedPercentFor(stacks) / 100f;

    /// <summary>
    /// 同一条曲线的**百分数**形态：{1, 2, 4, 12}，下标 0 = 1 层。
    ///
    /// <para>
    /// 为什么事实发布的是这个整数形态而不是浮点比例：<c>0.01f</c> 这样的值写成 JSON 会变成
    /// <c>0.009999999776482582</c>，一份"1%"的事实读出来是一串噪声，审计的人无法判断它是不是被改过。
    /// 百分数是精确整数，既好读又逐位可比；需要比例的调用方自己除 100。
    /// </para>
    /// </summary>
    public static ReadOnlySpan<int> MuseSpeedPercentByStack => [1, 2, 4, 12];

    /// <summary>按层数取那条曲线的百分数；超出 1..4 返回 0。</summary>
    public static int MuseSpeedPercentFor(int stacks) =>
        stacks >= 1 && stacks <= MuseSpeedPercentByStack.Length
            ? MuseSpeedPercentByStack[stacks - 1]
            : 0;

    /// <summary>Army's Muse 的持仓时长（10 秒，官方词条）。</summary>
    public const long MuseDurationMs = 10_000;

    /// <summary>Army's Muse 的层数上限（4 层）。</summary>
    public const int MuseMaxStacks = 4;

    /// <summary>
    /// Army's Ethos 的持仓时长（30 秒，官方词条）。它只存层数、不给速度，所以不进速度乘子。
    /// </summary>
    public const long EthosDurationMs = 30_000;

    /// <summary>
    /// Soul Voice 特性（80 级，官方 7.5 原文）：每次获得诗心 +5 灵魂之声。
    /// </summary>
    public const int SoulVoicePerRepertoire = 5;

    /// <summary>战歌自身的判定节拍：3 秒一次。出处：真机 2026-10-18（起唱/换歌时相位归零）。</summary>
    public const long SongProcIntervalMs = 3_000;

    /// <summary>
    /// 诗心判定的**成功率千分比**（800 = 80 %）。真机 2026-10-18 的读数。
    ///
    /// <para>
    /// <b>这是概率，是唯一真相。</b>R1.2 之前世界用 <see cref="ProcCycleLength"/> /
    /// <see cref="ProcSuccessesPerCycle"/> 那条"每 5 次给前 4 次"的固定网格近似它：
    /// 均值对，但方差、连击长度、以及"这一首歌到底给了几层"的分布全错——而策略要应对的
    /// 恰恰是分布。现在裁决走 <see cref="SimulatedProcSampler"/>（按语义键的独立伯努利），
    /// 网格只作为历史口径留在下面两个常量里。
    /// </para>
    /// </summary>
    public const int ProcPermille = 800;

    /// <summary>
    /// 诗心判定的确定性节拍：每 5 次判定中前 4 次给诗心。
    ///
    /// <para>
    /// <b>这一档已被 R1.2 取代，不再参与裁决。</b>它留在事实表里只有一个理由：
    /// <c>facts.json</c> 的 <c>procCycleLength</c> / <c>procSuccessesPerCycle</c> 两个字段
    /// 仍在发布，删掉常量会让导出链断掉。裁决读 <see cref="ProcPermille"/>。
    /// </para>
    /// <para>
    /// 原注释（保留以记住为什么当初这么写）："真机是 80% 概率，但本项目禁止随机数，
    /// 于是用『每 5 次给 4 次』的确定性网格近似——长期频率一致。**这不是概率**：
    /// 消费方不许把它当 0.8 去乘"。
    /// </para>
    /// </summary>
    public const int ProcCycleLength = 5;

    /// <summary>上面那个网格里给诗心的次数（4/5）。已不参与裁决，理由见 <see cref="ProcCycleLength"/>。</summary>
    public const int ProcSuccessesPerCycle = 4;

    /// <summary>
    /// 贤者的叙事谣给的诗心不加层数，效果是即时把碎心箭那一组（复唱组 9）的复唱提前。
    /// </summary>
    public const int HeartbreakRecastGroup = 9;

    /// <summary>上面那条复唱提前的量：7 500 ms。</summary>
    public const long BalladRecastReductionMs = 7_500;

    // ── 时间口径 ───────────────────────────────────────────────────────────────
    //
    // 这四个是职业时间事实，**手写源就在这里**（与 `SimulatedActionSpecs.BardDefaults` 同一个角色：
    // 世界的声明是上游，`facts.json` 与 `Facts.g.cs` 都是它的下游产物）。
    //
    // 为什么不能反过来读 `BardJobFacts` / `GeneratedFacts`：那两个是**生成物**，
    // 而生成物的输入正是这里导出的 `facts.json`。一旦从下游取值，导出器就会拿上一次的产物
    // 生成这一次的产物——一个没有外部锚点的闭环，改了数也看不出来是"源头变了"还是"产物旧了"。
    // 我在这一轮真的踩过：把 `Build()` 改成读 `BardJobFacts` 之后，四个数照样对，
    // 但链子已经首尾相接了。所以方向只能是这一边往下。
    //
    // 对账由测试钉住（`GeneratedGaugeMatchesTheGaugeModel`）：生成物与这里不一致就红。

    /// <summary>战歌持续时长（45 秒）。出处：官方三首战歌 Duration 45 s。</summary>
    public const long SongDurationMs = 45_000;

    /// <summary>三首战歌的复唱周期（120 秒）。出处：三首歌 recast 各 120 s。</summary>
    public const long SongCycleMs = 120_000;

    /// <summary>DoT 一跳的间隔（3 秒）。出处：官方 DoT 每 3 s 结算。</summary>
    public const long DotTickMs = 3_000;

    /// <summary>一条 DoT 的完整时长（45 秒，15 跳）。出处：Caustic Bite / Stormbite 45 s。</summary>
    public const long DotDurationMs = 45_000;
}
