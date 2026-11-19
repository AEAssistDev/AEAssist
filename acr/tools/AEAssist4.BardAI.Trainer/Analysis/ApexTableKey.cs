using System.Globalization;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 三槽离线表的**键**：把"此刻决定这三格怎么排"的可见事实压成一个定长字符串令牌。
///
/// <para>
/// 维度只取 <see cref="PlannerState"/> 已有的字段（外加"当前时刻 + 不可变窗表"派生的相位，
/// 见 <see cref="BattlePhaseTable"/>），不新增任何只有本命令认识的事实。逐维对照
/// `m5-local-exact-design.md` §3.1 的 C 类（绝峰箭/爆裂箭）：
/// </para>
/// <list type="bullet">
/// <item><description>灵魂之声档位（11 档：0..100 每 10 一点）→ <see cref="PlanGaugeField.SoulVoice"/>。</description></item>
/// <item><description>爆裂箭就绪 2 → 自己身上有没有 <see cref="BardStatusIds.BlastArrowReady"/>。</description></item>
/// <item><description>辉煌箭就绪 2 → 自己身上有没有 <see cref="BardStatusIds.ResonantArrowReady"/>。</description></item>
/// <item><description>诗心 5 → <see cref="PlanGaugeField.Repertoire"/>（上限 4，5 是"满/溢出"合并桶）。</description></item>
/// <item><description>窗内/窗外 2 + 距窗末 8 格 → <see cref="BattlePhaseTable.PhaseOf"/>（0/1..8/9）。</description></item>
/// </list>
/// <para>
/// 另外把 m5 §3.2 里"必须离线枚举"的其余量谱与 DoT 剩余也收进来（歌、缪斯、乐派、诗心节拍相位、
/// 主目标 DoT 剩余、可用编织槽）：它们的取值域小，多收一维不会让表爆掉，却能把
/// "同一个灵魂之声档位、不同的歌/不同的 DoT 状态"分开——不收这三维就会把它们判成同一个键。
/// </para>
/// <para>
/// **显式不进键**的量（§3.2：必须在线查询、不进表）：<see cref="PlannerState.CombatEndMs"/>、
/// <see cref="PlannerState.Phase"/>、时间轴事件、敌人血量/可选中/免疫、在途动作、义务、版本戳。
/// 它们要么无界，要么"同一键下不同取值需要不同答案"，塞进键里表就永远命中不了。
/// </para>
/// <para>
/// 键是**字符串令牌**而非结构体：表要落盘、要按哈希版本化、要在报告里逐行对照，
/// 字符串比"自定义 <c>GetHashCode</c> + 逐字段比较"更容易验证——而且本命令只需要几万次比较。
/// 含 <c>[InlineArray]</c> 的类型不能当 <see cref="Dictionary{TKey,TValue}"/> 键
/// （<c>m5</c> §4.4），字符串没有这个问题。
/// </para>
/// </summary>
internal static class ApexTableKey
{
    // 主目标 DoT 剩余的分桶宽度（毫秒）。3 秒一跳，取一跳一格。
    internal const long DotBucketMs = 3_000;

    // 主目标 DoT 剩余的最大桶号（8 格 = 24 秒，超过 bard DoT 的整段时长）。
    internal const int DotBucketCount = 8;

    /// <summary>
    /// 各维度的取值域说明；报告直接引用它，避免"键是什么"只活在代码里。
    /// </summary>
    internal static IReadOnlyList<ApexKeyDimension> Dimensions { get; } =
    [
        new("sv", "SoulVoice / 10（0..10）", 11),
        new("bl", "自己身上有 BlastArrowReady(2692)", 2),
        new("rf", "自己身上有 ResonantArrowReady(3862)", 2),
        new("rp", "Repertoire（0..4；4 = 满/溢出）", 5),
        new("ph", "相位：0 窗外 / 1..8 距窗末格数 / 9 未声明", 10),
        new("sg", "ActiveSong（0..3）", 4),
        new("mu", "MuseStacks（0..4）", 5),
        new("et", "EthosStacks（0..4）", 5),
        new("pc", "GlobalProcTicks % 5（诗心节拍相位）", 5),
        new("dt", "主目标最弱一条 DoT 剩余 / 3 秒（0..8）", 9),
        new("wv", "WeaveSlotsAvailable（0..2；2 = 2 及以上）", 3),
    ];

    /// <summary>完整键（11 维）。</summary>
    internal static string Full(in PlannerState state, BattlePhaseTable phase)
    {
        var soulVoice = Clamp(BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice) / 10, 0, 10);
        var blast = HasStatus(state, BardStatusIds.BlastArrowReady) ? 1 : 0;
        var refulgent = HasStatus(state, BardStatusIds.ResonantArrowReady) ? 1 : 0;
        var repertoire = Clamp(BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire), 0, 4);
        var phaseBucket = phase.PhaseOf(state.NowMs);
        var song = Clamp(BardMechanics.GaugeOf(state, PlanGaugeField.ActiveSong), 0, 3);
        var muse = Clamp(BardMechanics.GaugeOf(state, PlanGaugeField.MuseStacks), 0, 4);
        var ethos = Clamp(BardMechanics.GaugeOf(state, PlanGaugeField.EthosStacks), 0, 4);
        var procPhase = Math.Abs(BardMechanics.GaugeOf(state, PlanGaugeField.GlobalProcTicks)) % 5;
        var dot = Clamp((int)(WeakestDotRemaining(in state) / DotBucketMs), 0, DotBucketCount);
        var weave = state.WeaveCapacityKnown ? Clamp(state.WeaveSlotsAvailable, 0, 2) : 2;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"sv{soulVoice:00}|bl{blast}|rf{refulgent}|rp{repertoire}|ph{phaseBucket}|sg{song}|mu{muse}|et{ethos}|pc{procPhase}|dt{dot}|wv{weave}");
    }

    /// <summary>
    /// 粗键：只有 m5 §3.1 C 类的那五维（灵魂之声 / 爆裂箭 / 辉煌箭 / 诗心 / 相位）。
    /// 用来回答"把其余量谱折掉会多命中还是多碰撞"。
    /// </summary>
    internal static string Coarse(in PlannerState state, BattlePhaseTable phase)
    {
        var soulVoice = Clamp(BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice) / 10, 0, 10);
        var blast = HasStatus(state, BardStatusIds.BlastArrowReady) ? 1 : 0;
        var refulgent = HasStatus(state, BardStatusIds.ResonantArrowReady) ? 1 : 0;
        var repertoire = Clamp(BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire), 0, 4);
        var phaseBucket = phase.PhaseOf(state.NowMs);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"sv{soulVoice:00}|bl{blast}|rf{refulgent}|rp{repertoire}|ph{phaseBucket}");
    }

    /// <summary>这个状态此刻能不能打绝峰箭/爆裂箭这一类三槽点（建表只在这些点上有意义）。</summary>
    internal static bool TouchesApexOrBlast(ReadOnlySpan<GreedyCandidate> candidates)
    {
        for (var index = 0; index < candidates.Length; index++)
        {
            if (candidates[index].Catalog is BardAction.ApexArrow or BardAction.BlastArrow)
                return true;
        }

        return false;
    }

    // 自己身上有没有某个状态（与 BardMechanics 同一判据：施加者恒为玩家，Stamp 必须已知）。
    private static bool HasStatus(in PlannerState state, uint statusId) =>
        BardMechanics.IndexOfSelfStatus(state, statusId) >= 0;

    // 主目标最弱的一条 DoT 的剩余毫秒：取两条 DoT 各自"跨全部敌人"的最长剩余，再取较小者。
    // 用"最弱那条"而不是"某一条"：会掉的那条决定这三格要不要先去续 DoT，正是本表要看的分叉。
    private static long WeakestDotRemaining(in PlannerState state)
    {
        var caustic = MaxDotRemaining(in state, BardStatusIds.CausticBite);
        var storm = MaxDotRemaining(in state, BardStatusIds.Stormbite);
        return Math.Min(caustic, storm);
    }

    private static long MaxDotRemaining(in PlannerState state, uint statusId)
    {
        var best = 0L;
        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            for (var slot = 0; slot < PlanCapacity.EnemyStatusesPerEnemy; slot++)
            {
                var status = state.Enemies[enemy].Statuses[slot];
                if (!status.IsUsed || status.StatusId != statusId || !status.HasKnownExpiry)
                    continue;

                var remaining = status.ExpiresAtMs - state.NowMs;
                if (remaining > best)
                    best = remaining;
            }
        }

        return best;
    }

    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
}

/// <summary>键的一个维度：令牌、来源说明、取值域大小（报告用）。</summary>
internal sealed record ApexKeyDimension(string Id, string Source, int Buckets);
