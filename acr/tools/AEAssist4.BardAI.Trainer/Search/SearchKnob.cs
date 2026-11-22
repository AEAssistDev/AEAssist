namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 搜索空间的一个旋钮：它指向策略装配里**一个**可写的数，且只指向一个。
///
/// <para>
/// 旋钮刻意做成闭集（枚举 + 逐项应用到 <see cref="Scenario.PolicyAssembly"/>），而不是"往 JSON 里写路径"：
/// 路径式编辑器在 <c>SchedulePlan</c> 这种带可空子结构与按 id 排序的表上，写错一格不会报错，只会静默改到别处，
/// 而搜索的结果恰恰是"看起来涨了 0.2%"。闭集让每一次写都编译期可查、且能被单元测试逐个覆盖。
/// </para>
/// <para>
/// 旋钮**只覆盖排班面与标量面**（歌轴提前量、两个排班容差、窗头槽位、绝峰箭两个门槛）。
/// 逐拍"打哪个"归收益算术，逐点上界归 <c>analyze deviation</c>；把那些也做成旋钮等于让搜索去拟合
/// 一个本来由式子回答的问题（见 <c>docs/ai-acr/negative-results.md</c> 的"局部精确解不可加"）。
/// </para>
/// </summary>
internal enum SearchKnob
{
    /// <summary>歌轴第 1 首（放浪神）的切出提前量。</summary>
    SongCutLeadFirst,

    /// <summary>歌轴第 2 首（战斗之声之歌）的切出提前量。</summary>
    SongCutLeadSecond,

    /// <summary>歌轴第 3 首（军神）的切出提前量。</summary>
    SongCutLeadThird,

    /// <summary>切歌的织入余量（标量面）。</summary>
    SongCutWeaveLeadMs,

    /// <summary>排班项过期多久作废（标量面）。</summary>
    BurstStepSkipGraceMs,

    /// <summary>窗头猛者的槽位序号。</summary>
    BurstHeadOffsetRaging,

    /// <summary>窗头战斗之声的槽位序号。</summary>
    BurstHeadOffsetBattleVoice,

    /// <summary>窗头光明神的槽位序号。</summary>
    BurstHeadOffsetRadiantFinale,

    /// <summary>窗头纷乱箭的槽位序号。</summary>
    BurstHeadOffsetBarrage,

    /// <summary>窗头猛者落在该 GCD 的第几个织入格（0 = 第一格，1 = 第二格）。</summary>
    WeaveSlotRaging,

    /// <summary>窗头战斗之声落在该 GCD 的第几个织入格。</summary>
    WeaveSlotBattleVoice,

    /// <summary>窗头光明神落在该 GCD 的第几个织入格。</summary>
    WeaveSlotRadiantFinale,

    /// <summary>窗头纷乱箭落在该 GCD 的第几个织入格。</summary>
    WeaveSlotBarrage,

    /// <summary>绝峰箭暂缓：猛者剩余至少多少毫秒。</summary>
    ApexRagingRemainingMs,

    /// <summary>绝峰箭暂缓：猛者冷却短于多少毫秒。</summary>
    ApexRagingCooldownMs,
}

/// <summary>
/// 旋钮的名字与取值范围：JSON 里写的是名字，代码里只认枚举，两边对不上就报错。
///
/// <para>
/// 名字带单位后缀（<c>-ms</c> / <c>-offset</c>）：搜索日志会被人在半年后读，一个没有单位的
/// <c>apex-raging-remaining = 16000</c> 既像毫秒也像帧。范围是**形状**约束（歌不满 45 秒、槽位不是负数），
/// 不是收益约束：收益只由配对读数判断。
/// </para>
/// </summary>
internal static class SearchKnobs
{
    /// <summary>窗头四件的动作 id（与 <c>SchedulePlan.Default</c> 同源，写在这里只为按 id 定位槽位）。</summary>
    public const uint RagingStrikesId = 101;

    /// <summary>战斗之声。</summary>
    public const uint BattleVoiceId = 118;

    /// <summary>光明神。</summary>
    public const uint RadiantFinaleId = 25785;

    /// <summary>纷乱箭。</summary>
    public const uint BarrageId = 107;

    /// <summary>全部旋钮，顺序即每轮的尝试顺序（先动大的，后动小的）。</summary>
    public static readonly SearchKnob[] All =
    [
        SearchKnob.SongCutLeadFirst,
        SearchKnob.SongCutLeadSecond,
        SearchKnob.SongCutLeadThird,
        SearchKnob.SongCutWeaveLeadMs,
        SearchKnob.BurstStepSkipGraceMs,
        SearchKnob.BurstHeadOffsetRaging,
        SearchKnob.BurstHeadOffsetBattleVoice,
        SearchKnob.BurstHeadOffsetRadiantFinale,
        SearchKnob.BurstHeadOffsetBarrage,
        SearchKnob.WeaveSlotRaging,
        SearchKnob.WeaveSlotBattleVoice,
        SearchKnob.WeaveSlotRadiantFinale,
        SearchKnob.WeaveSlotBarrage,
        SearchKnob.ApexRagingRemainingMs,
        SearchKnob.ApexRagingCooldownMs,
    ];

    /// <summary>JSON 里用的名字（kebab-case，带单位）。</summary>
    public static string Name(SearchKnob knob) => knob switch
    {
        SearchKnob.SongCutLeadFirst => "song-cut-lead-first-ms",
        SearchKnob.SongCutLeadSecond => "song-cut-lead-second-ms",
        SearchKnob.SongCutLeadThird => "song-cut-lead-third-ms",
        SearchKnob.SongCutWeaveLeadMs => "song-cut-weave-lead-ms",
        SearchKnob.BurstStepSkipGraceMs => "burst-step-skip-grace-ms",
        SearchKnob.BurstHeadOffsetRaging => "burst-head-offset-raging",
        SearchKnob.BurstHeadOffsetBattleVoice => "burst-head-offset-battle-voice",
        SearchKnob.BurstHeadOffsetRadiantFinale => "burst-head-offset-radiant-finale",
        SearchKnob.BurstHeadOffsetBarrage => "burst-head-offset-barrage",
        SearchKnob.WeaveSlotRaging => "weave-slot-raging",
        SearchKnob.WeaveSlotBattleVoice => "weave-slot-battle-voice",
        SearchKnob.WeaveSlotRadiantFinale => "weave-slot-radiant-finale",
        SearchKnob.WeaveSlotBarrage => "weave-slot-barrage",
        SearchKnob.ApexRagingRemainingMs => "apex-raging-remaining-ms",
        SearchKnob.ApexRagingCooldownMs => "apex-raging-cooldown-ms",
        _ => throw new ArgumentOutOfRangeException(nameof(knob), knob, "unknown search knob."),
    };

    /// <summary>按名字找到旋钮；不认识返回 false（调用方必须报错，不许跳过）。</summary>
    public static bool TryParse(string name, out SearchKnob knob)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), name, StringComparison.Ordinal))
            {
                knob = candidate;
                return true;
            }
        }

        knob = default;
        return false;
    }

    /// <summary>形状允许的闭区间（含端点）。超出即参数错误，不是"收益不好"。</summary>
    public static (long Min, long Max) Range(SearchKnob knob) => knob switch
    {
        // 歌 45 秒：提前量超过这是"上一首还没唱完就切"，小于 0 是"唱完了才切"。
        SearchKnob.SongCutLeadFirst or SearchKnob.SongCutLeadSecond or SearchKnob.SongCutLeadThird => (0, 45_000),
        // 织入余量实测平台 700–1000 ms；0 会让切歌指令赶不上本 GCD 的后半段。
        SearchKnob.SongCutWeaveLeadMs => (0, 2_000),
        // 过期容差 = 两个 GCD 格；再大就会把"这一轮跳过"拖成"下一轮也乱"。
        SearchKnob.BurstStepSkipGraceMs => (0, 10_000),
        // 槽位：0 = 窗头当拍，3 之后就到第二圈了。
        SearchKnob.BurstHeadOffsetRaging
            or SearchKnob.BurstHeadOffsetBattleVoice
            or SearchKnob.BurstHeadOffsetRadiantFinale
            or SearchKnob.BurstHeadOffsetBarrage => (0, 3),
        // 织入格：一个 GCD 只有两格（`BardResolver.MaxWeavesPerCycle` = 2），所以只到 1。
        SearchKnob.WeaveSlotRaging
            or SearchKnob.WeaveSlotBattleVoice
            or SearchKnob.WeaveSlotRadiantFinale
            or SearchKnob.WeaveSlotBarrage => (0, 1),
        // 绝峰箭两个门槛都写成时间；超过 30 秒就不是"暂缓一发"而是"整窗不打"。
        SearchKnob.ApexRagingRemainingMs or SearchKnob.ApexRagingCooldownMs => (0, 30_000),
        _ => throw new ArgumentOutOfRangeException(nameof(knob), knob, "unknown search knob."),
    };
}
