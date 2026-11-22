using System;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist.ACR.BardAI.Bard;
using BardActionTable = AEAssist.ACR.BardAI.Bard.BardActionTable;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 三首歌的机制价值模型：把"每拍的诗心/灵魂之声"（<see cref="BardSongValue"/>）再往前推一格——
/// 歌的**持续时间**、**落在增伤窗里的拍**与**coda → 返场余音**一起定价，于是可以回答"整轮 120 秒
/// 该按什么顺序排、空档之后从哪一首重新起头"。
///
/// <para>
/// 为什么需要这一层：<see cref="BardSongValue"/> 只比"当前这首歌还剩几拍"与"新歌满 14 拍"，
/// 对同一格织入槽里的两首候选歌是**同拍数**比较，于是顺序完全由每拍价值决定，而每拍价值的差
/// （放浪神 108、贤者 100、军神 57）不足以表达另外三件事：
/// 1. 三首歌的**持续时间不同**（<see cref="BardSongCycle.LayoutFor"/> 给放浪神/贤者 43 秒、军神 34 秒）；
/// 2. 只有落在增伤窗里的拍才吃到快照倍率，窗外的拍按 1.0 计；
/// 3. 每唱一首给一格 coda，第三格值 +300 威力（见 <see cref="CodaMarginal"/>）。
/// </para>
///
/// <para>
/// 歌轴的版本先验：首曲总是放浪神，三连次序是 放浪神 → 贤者 → 军神，切点间隔与
/// <see cref="BardSongCycle.LayoutFor"/> 的 43/43/34 一致；长时间不可选中之后也会
/// **回到放浪神重新起头**。这个模型的验收口径就是复现这两条。
/// </para>
/// </summary>
public static class BardSongModel
{
    /// <summary>贤者（<c>BardSong.MagesBallad</c>，114）。</summary>
    public const int MagesBallad = (int)BardSong.MagesBallad;

    /// <summary>军神（<c>BardSong.ArmysPaeon</c>，116）。</summary>
    public const int ArmysPaeon = (int)BardSong.ArmysPaeon;

    /// <summary>放浪神（<c>BardSong.WanderersMinuet</c>，3559）。</summary>
    public const int WanderersMinuet = (int)BardSong.WanderersMinuet;

    /// <summary>
    /// 周期里的默认顺序：放浪神 → 贤者 → 军神。与 <see cref="BardSongCycle.Next"/> 相同，
    /// 也是参考集里的主流顺序（见类型注释）。
    /// </summary>
    public static readonly int[] CycleOrder = [WanderersMinuet, MagesBallad, ArmysPaeon];

    /// <summary>coda 只有三段，第四首不会再多出一档返场余音。</summary>
    public const int MaxCodas = 3;

    /// <summary>返场余音在 1 格 coda 时的威力（<c>BardDamageModel</c> 的 <c>RadiantEncore</c> 行）。</summary>
    public const float EncorePotencyAtOneCoda = 700f;

    /// <summary>两格 coda 时返场余音的威力。</summary>
    public const float EncorePotencyAtTwoCodas = 800f;

    /// <summary>三格 coda 时返场余音的威力。</summary>
    public const float EncorePotencyAtThreeCodas = 1_100f;

    /// <summary>
    /// 增伤窗内的拍按这个倍率计价。取 1.32 是三条团辅同时挂上时的快照倍率量级
    /// （猛者 1.15 × 战斗之声 1.10 × 光明神 1.05 ≈ 1.32）；它只用来比较"同一拍放进窗里还是窗外"，
    /// 不参与任何绝对值结算。
    /// </summary>
    public const float WindowTickMultiplier = 1.32f;

    /// <summary>唱一首歌的持续时间（毫秒）；不是歌返回 0。放浪神/贤者 43 秒、军神 34 秒（120 秒周期）。</summary>
    public static long TenureMs(int song, long cycleMs = 0) =>
        song is MagesBallad or ArmysPaeon or WanderersMinuet
            ? BardSongCycle.CutDurationMs((BardSong)song, cycleMs)
            : 0;

    /// <summary>
    /// 第 <paramref name="codasHeld"/> 格 coda 的边际价值：相对"没有它时那一发 GCD"。
    /// 第一格让返场余音从"打不出"变成 700 威力（替换 220 的填充），第二格 +100、第三格 +300；
    /// 三格合计 480 + 100 + 300 = 880，正好等于三格返场余音相对一发填充的净值（1 100 − 220）。
    /// </summary>
    public static float CodaMarginal(int codasHeld)
    {
        if (codasHeld <= 0)
            return EncorePotencyAtOneCoda - BardSongValue.FillerGcdPotency;
        if (codasHeld == 1)
            return EncorePotencyAtTwoCodas - EncorePotencyAtOneCoda;
        if (codasHeld == 2)
            return EncorePotencyAtThreeCodas - EncorePotencyAtTwoCodas;
        return 0f;
    }

    /// <summary>身上现有的 coda 数（三段尾声各自一位，求和即总数）。</summary>
    public static int CodasHeld(in PlannerState state) =>
        BardMechanics.GaugeOf(in state, PlanGaugeField.CodaMage)
        + BardMechanics.GaugeOf(in state, PlanGaugeField.CodaArmy)
        + BardMechanics.GaugeOf(in state, PlanGaugeField.CodaWanderer);

    /// <summary>
    /// 一首歌在 <paramref name="tenureMs"/> 内的价值：逐拍按 <see cref="BardSongValue.PerTick"/> 计价，
    /// 落在增伤窗里的拍再乘 <see cref="WindowTickMultiplier"/>；<paramref name="startOffsetMs"/> 是这段
    /// 持续时间起点在 120 秒相位上的位置（第一段 0、第二段 43 秒、第三段 86 秒）。
    /// </summary>
    public static float TenureValue(
        int song,
        long startOffsetMs,
        long tenureMs,
        in PlannerState state,
        long partyWindowStartMs = BardObservation.DefaultPartyBuffStartMs)
    {
        if (song is not (MagesBallad or ArmysPaeon or WanderersMinuet) || tenureMs <= 0)
            return 0f;

        var perTick = BardSongValue.PerTick(song, in state);
        var ticks = BardSongValue.Ticks(0, tenureMs);
        var total = 0f;
        for (var tick = 1; tick <= ticks; tick++)
        {
            var boundaryMs = startOffsetMs + (tick * BardJobFacts.DotTickMs);
            total += perTick * TickMultiplier(boundaryMs, partyWindowStartMs);
        }

        return total;
    }

    /// <summary>
    /// 一整轮 120 秒的排列价值：三段持续时间按 <see cref="BardSongCycle.LayoutFor"/> 的长度分别给三首，
    /// 顺序由 <paramref name="order"/> 决定；每唱一首拿一格 coda，所以第三首之后 coda 计到三格。
    /// </summary>
    public static float CycleValue(
        ReadOnlySpan<int> order,
        in PlannerState state,
        long partyWindowStartMs = BardObservation.DefaultPartyBuffStartMs)
    {
        if (order.Length != 3)
            return 0f;

        var total = 0f;
        var offset = 0L;
        var codas = Math.Clamp(CodasHeld(in state), 0, MaxCodas);
        for (var index = 0; index < 3; index++)
        {
            var song = order[index];
            var tenure = TenureMs(song);
            total += TenureValue(song, offset, tenure, in state, partyWindowStartMs);
            total += CodaMarginal(codas);
            codas = Math.Min(MaxCodas, codas + 1);
            offset += tenure;
        }

        return total;
    }

    /// <summary>
    /// 最优顺序：六个排列里 <see cref="CycleValue"/> 最大的那个；并列时按 <see cref="CycleOrder"/> 的先后。
    /// 默认状态下返回 放浪神 → 贤者 → 军神。
    /// </summary>
    public static int[] PlanCycle(in PlannerState state, long partyWindowStartMs = BardObservation.DefaultPartyBuffStartMs)
    {
        var best = (int[])CycleOrder.Clone();
        var bestValue = float.NegativeInfinity;
        for (var first = 0; first < 3; first++)
        {
            for (var second = 0; second < 3; second++)
            {
                if (second == first)
                    continue;
                var third = 3 - first - second;
                var order = new[] { CycleOrder[first], CycleOrder[second], CycleOrder[third] };
                var value = CycleValue(order, in state, partyWindowStartMs);
                if (value <= bestValue + 0.001f)
                    continue;
                bestValue = value;
                best = order;
            }
        }

        return best;
    }

    /// <summary>
    /// 下一首该唱哪一首：正在唱（还有剩余）时按周期轮转到下一首（歌的复唱 120 秒只允许这么换）；
    /// 没有正在唱的歌（起手或空档后重新起头）时返回 <see cref="PlanCycle"/> 的第一首。
    /// </summary>
    public static int NextSong(in PlannerState state, long partyWindowStartMs = BardObservation.DefaultPartyBuffStartMs)
    {
        var current = (int)BardMechanics.SongOf(in state);
        if (current != 0 && BardMechanics.GaugeOf(in state, PlanGaugeField.SongRemainingMs) > 0)
            return (int)BardSongCycle.Next((BardSong)current);

        return PlanCycle(in state, partyWindowStartMs)[0];
    }

    /// <summary>
    /// 这首歌现在换得过去吗：歌是 120 秒复唱、1 层充能。读不到复唱槽时返回 **false**——
    /// "不知道"不能当作"可以"，否则弱偏好会在离线夹具里剪掉合法候选（`BardSongScheduleTests` 就是这样抓到它的）。
    /// </summary>
    public static bool IsAvailable(in PlannerState state, int song)
    {
        var spec = BardActionTable.Find(song);
        if (spec is null)
            return true;

        var group = BardActionTable.GroupKeyOf(in spec);
        var index = state.IndexOfRecastGroup(group);
        if (index < 0)
            return true;

        var slot = state.RecastGroups[index];
        if (!slot.Stamp.IsReliable)
            return true;

        return slot.HasCharge(state.NowMs) || slot.NextChargeAtMs <= state.NowMs;
    }

    /// <summary>
    /// 这一发候选歌是不是该让位：周期要求的那首更好、且它现在换得过去，就让候选等下一次。
    /// 这是**弱偏好**——只把"顺序"说清楚，不决定能不能换（换歌的时机由 `BardSongCycle` 的
    /// 剩余时间算术与候选收益共同回答）。
    /// </summary>
    public static bool PrefersAnotherSong(
        in PlannerState state,
        int candidate,
        long partyWindowStartMs = BardObservation.DefaultPartyBuffStartMs)
    {
        // 起唱阶段不偏好：没有正在唱的歌时"先唱哪一首"由起手计划与 L1 的歌价值决定，
        // 契约上任何一首都可以起头（`BardSongScheduleTests.WithNoSongAnySongMayStart`）。
        var current = (int)BardMechanics.SongOf(in state);
        if (current == 0)
            return false;

        // 候选就是正在唱的这一首 ⇒ 不是"换哪一首"的问题，交给切歌门的剩余时间判据。
        if (candidate == current)
            return false;

        var wanted = NextSong(in state, partyWindowStartMs);
        if (wanted == 0 || wanted == candidate || current == wanted)
            return false;

        if (!IsAvailable(in state, wanted) || !IsAvailable(in state, candidate))
            return false;

        var candidateValue = TenureValue(candidate, 0, TenureMs(candidate), in state, partyWindowStartMs);
        var wantedValue = TenureValue(wanted, 0, TenureMs(wanted), in state, partyWindowStartMs);
        return wantedValue > candidateValue * 1.01f;
    }

    /// <summary>
    /// 这一拍落在队友增伤窗口里时，DoT 一跳按 <see cref="WindowTickMultiplier"/> 折算。
    ///
    /// <para>
    /// 相位算术只认 <see cref="BardObservation.PartyBuffPhase"/>——包看不到世界，窗口的周期与长度由
    /// 观测层按世界常量重算一份；估值侧再抄一遍就会两处不同源。起点是参数：它随起手 GCD 数变。
    /// </para>
    /// </summary>
    private static float TickMultiplier(long atMs, long partyWindowStartMs)
    {
        var (active, _) = BardObservation.PartyBuffPhase(atMs, partyWindowStartMs);
        return active ? WindowTickMultiplier : 1f;
    }
}
