namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 搜索空间的一个旋钮：它指向策略装配里一个可写的数，且只指向一个。
///
/// 旋钮刻意做成闭集（枚举 + 逐项应用到 <see cref="Scenario.PolicyAssembly"/>），而不是"往 JSON 里写路径"：
/// 路径式编辑器在 <c>SchedulePlan</c> 这种带可空子结构的表上写错一格不会报错，只会静默改到别处。
/// 闭集让每一次写都编译期可查、且能被单元测试逐个覆盖。
///
/// 旋钮只覆盖排班面与标量面；逐拍"打哪个"归收益算术，逐点上界归 <c>analyze deviation</c>。
/// </summary>
internal enum SearchKnob
{
    // 歌轴三首（放浪神 / 战斗之声 / 军神）的切出提前量。
    SongCutLeadFirst,
    SongCutLeadSecond,
    SongCutLeadThird,

    // 标量面：切歌的织入余量、排班项过期容差。
    SongCutWeaveLeadMs,
    BurstStepSkipGraceMs,

    // 窗头四件（猛者 / 战斗之声 / 光明神 / 纷乱箭）的槽位序号。
    BurstHeadOffsetRaging,
    BurstHeadOffsetBattleVoice,
    BurstHeadOffsetRadiantFinale,
    BurstHeadOffsetBarrage,

    // 窗头四件落在该 GCD 的第几个织入格（0 = 第一格）。
    WeaveSlotRaging,
    WeaveSlotBattleVoice,
    WeaveSlotRadiantFinale,
    WeaveSlotBarrage,

    // 绝峰箭暂缓的两个门槛：猛者剩余至少多少毫秒、猛者冷却短于多少毫秒。
    ApexRagingRemainingMs,
    ApexRagingCooldownMs,
}

/// <summary>
/// 旋钮的名字与取值范围：JSON 里写的是名字，代码里只认枚举，两边对不上就报错。
///
/// 名字带单位后缀（<c>-ms</c> / <c>-offset</c>）：搜索日志要能脱离上下文读，`apex-raging-remaining = 16000`
/// 既像毫秒也像帧。范围是形状约束（歌不满 45 秒、槽位不是负数），不是收益约束。
/// </summary>
internal static class SearchKnobs
{
    /// <summary>窗头猛者的动作 id（写在这里只为按 id 定位槽位）。</summary>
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
        // 歌 45 秒：提前量超过这是"上一首还没唱完就切"。
        SearchKnob.SongCutLeadFirst or SearchKnob.SongCutLeadSecond or SearchKnob.SongCutLeadThird => (0, 45_000),
        // 织入余量 0 会让切歌指令赶不上本 GCD 的后半段。
        SearchKnob.SongCutWeaveLeadMs => (0, 2_000),
        // 过期容差 = 两个 GCD 格；再大就会把这一轮的跳过拖成下一轮也乱。
        SearchKnob.BurstStepSkipGraceMs => (0, 10_000),
        // 槽位：0 = 窗头当拍，3 之后就到第二圈了。
        SearchKnob.BurstHeadOffsetRaging
            or SearchKnob.BurstHeadOffsetBattleVoice
            or SearchKnob.BurstHeadOffsetRadiantFinale
            or SearchKnob.BurstHeadOffsetBarrage => (0, 3),
        // 织入格：一个 GCD 只有两格（`BardResolver.MaxWeavesPerCycle` = 2）。
        SearchKnob.WeaveSlotRaging
            or SearchKnob.WeaveSlotBattleVoice
            or SearchKnob.WeaveSlotRadiantFinale
            or SearchKnob.WeaveSlotBarrage => (0, 1),
        // 绝峰箭两个门槛都写成时间；超过 30 秒就不是"暂缓一发"而是"整窗不打"。
        SearchKnob.ApexRagingRemainingMs or SearchKnob.ApexRagingCooldownMs => (0, 30_000),
        _ => throw new ArgumentOutOfRangeException(nameof(knob), knob, "unknown search knob."),
    };
}
