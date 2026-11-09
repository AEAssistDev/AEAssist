using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L2 的特征面（纯函数、定长、不含 boss 身份）：状态量 + L1 暴露给指挥层的"每组最佳 Gain 向量"。
///
/// <para>
/// **为什么把 Gain 向量放进特征**：两层的唯一耦合就在这里。指挥层不需要自己算威力，它只需要知道
/// "现在放行完美音调值多少、绝峰值多少、填充值多少"，再决定要不要把这几个组按住。把 Gain 当输入而不是
/// 让模型从资源状态里反推，模型小得多、样本效率也高得多。
/// </para>
/// <para>
/// 组增益取该组里**最高**的合法候选 Gain，没有合法候选时记 0；填充 Gain 取无组（释放组之外）的 GCD
/// 最佳 Gain。全部按千分之一威力归一，NaN 记 0——特征里的 NaN 会让训练发散，而"算不出来"与"值 0"
/// 在指挥层没有区别（该组的 Fire 会被硬掩码拒绝，本就轮不到 L2 决定）。
/// </para>
/// </summary>
public static class DirectiveFeatures
{
    /// <summary>状态量个数（下标 0..41）。与入包 directive-policy.txt 的特征行宽保持一致；新增状态量前须同批替换模型。</summary>
    public const int StateCount = 42;

    /// <summary>12 个指令组各一格，末尾一格给"填充 GCD"。</summary>
    public const int GainCount = 13;

    /// <summary>特征总长度。</summary>
    public const int Length = StateCount + GainCount;

    private const float GcdSlotMs = 2_500f;
    private const float DotWindowMs = 45_000f;
    private const long PartyBuffCycleMs = 120_000;
    internal const long PartyBuffDurationMs = 20_000;
    private const long PartyBuffStartMs = 5_000;

    /// <summary>按状态、车道与位图构造一行特征；<paramref name="buffer"/> 至少 <see cref="GreedyCandidates.Capacity"/> 长。</summary>
    public static void Build(
        BardPlanningKernel kernel,
        in PlannerState state,
        PlanActionKind lane,
        in BardDirective directive,
        Span<GreedyCandidate> buffer,
        Span<float> destination)
    {
        if (destination.Length < Length)
            throw new ArgumentException($"features need {Length} slots", nameof(destination));

        BuildState(in state, destination[..StateCount]);
        BuildGains(kernel, in state, lane, in directive, buffer, destination[StateCount..]);
    }

    /// <summary>只填状态量（0..41），不跑候选枚举——用于训练数据里的"状态快照"。</summary>
    public static void BuildState(in PlannerState state, Span<float> destination)
    {
        var song = BardMechanics.SongOf(state);
        var repertoireMax = song == 0 ? 4 : BardMechanics.MaxRepertoireFor(song);

        // 相位用"开怪后经过时间"（`PhaseNowMs`）：训练时它就是本场从 0 起算的时钟，真机帧时刻则是
        // 进程单调时钟。没投影过的状态（规划器/测试）退回帧时刻，行为与原来一致。
        var phaseNow = state.PhaseNowMs > 0 ? state.PhaseNowMs : state.NowMs;
        var (partyActive, untilParty, toNextParty) = PartyWindow(phaseNow);

        destination[0] = Fraction(phaseNow, DotWindowMs);
        destination[1] = Fraction(state.GcdRemainingMs, GcdSlotMs);
        destination[2] = state.WeaveCapacityKnown ? Math.Min(2, state.WeaveSlotsAvailable) / 2f : 1f;
        destination[3] = song == 0 ? 0f : 1f;
        destination[4] = Fraction(BardMechanics.GaugeOf(state, PlanGaugeField.SongRemainingMs), DotWindowMs);
        destination[5] = Fraction(BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire), repertoireMax);
        destination[6] = Fraction(BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice), BardMechanics.MaxSoulVoice);
        destination[7] = Fraction(BardMechanics.CodaCountOf(state), 3f);
        destination[8] = Fraction(MaxDotRemaining(in state, BardStatusIds.CausticBite), DotWindowMs);
        destination[9] = Fraction(MaxDotRemaining(in state, BardStatusIds.Stormbite), DotWindowMs);
        destination[10] = partyActive ? 1f : 0f;
        destination[11] = Fraction(untilParty, PartyBuffDurationMs);
        destination[12] = Fraction(toNextParty, PartyBuffCycleMs);
        destination[13] = Fraction(MaxDotMultiplier(in state, BardStatusIds.CausticBite), 1_250f);
        destination[14] = Fraction(MaxDotMultiplier(in state, BardStatusIds.Stormbite), 1_250f);
        destination[15] = Fraction(state.EnemyCount, 3f);
        destination[16] = state.MaxHp > 0 ? Math.Clamp(state.Hp / (float)state.MaxHp, 0f, 1f) : 1f;
        destination[17] = Fraction(RemainingCombatMs(in state), PartyBuffCycleMs);
        destination[18] = BardMechanics.GaugeOf(state, PlanGaugeField.GlobalProcTicks) % 5 / 5f;
        destination[19] = HasSelf(in state, BardStatusIds.HawksEye) ? 1f : 0f;
        destination[20] = HasSelf(in state, BardStatusIds.Barrage) ? 1f : 0f;
        destination[21] = HasSelf(in state, BardStatusIds.BlastArrowReady) ? 1f : 0f;
        destination[22] = HasSelf(in state, BardStatusIds.ResonantArrowReady) ? 1f : 0f;
        destination[23] = Fraction(ToNextBurstMs(in state), BurstCycleMs);
        destination[24] = Fraction(ToNextHeartbreakChargeMs(in state), HeartbreakRecastMs);
        // 自身爆发 buff 的剩余时间（25 猛者、26 战斗之声、27 光明神）：L2 用它判断"现在放 Fire 是否落进窗口"。
        destination[25] = Fraction(SelfRemainingMs(in state, BardStatusIds.RagingStrikes), BurstBuffDurationMs);
        destination[26] = Fraction(SelfRemainingMs(in state, BardStatusIds.BattleVoice), BurstBuffDurationMs);
        destination[27] = Fraction(SelfRemainingMs(in state, BardStatusIds.RadiantFinale), BurstBuffDurationMs);

        // ── §7.6：歌轴下放需要的 14 维（28..41） ────────────────────────────
        // 没有这些维时 L2 看不到"歌还剩多久、下一拍什么时候、三首复唱转好没有"，
        // 把切歌下放给它就只能靠时间相位的边角特征去猜。
        var songRemaining = BardMechanics.GaugeOf(state, PlanGaugeField.SongRemainingMs);
        destination[28] = song == BardMechanics.SongMagesBallad ? 1f : 0f;
        destination[29] = song == BardMechanics.SongArmysPaeon ? 1f : 0f;
        destination[30] = song == BardMechanics.SongWanderersMinuet ? 1f : 0f;
        destination[31] = song == 0 ? 0f : Fraction(SongDurationMs - songRemaining, SongDurationMs);
        destination[32] = song == 0 ? 1f : NextProcFraction(songRemaining);
        destination[33] = Fraction(RecastRemainingMs(in state, BardBalladId), SongCycleMs);
        destination[34] = Fraction(RecastRemainingMs(in state, BardArmyId), SongCycleMs);
        destination[35] = Fraction(RecastRemainingMs(in state, BardMinuetId), SongCycleMs);
        destination[36] = Fraction(BardMechanics.GaugeOf(state, PlanGaugeField.MuseStacks), BardMechanics.MuseMaxStacks);
        destination[37] = Fraction(BardMechanics.GaugeOf(state, PlanGaugeField.MuseRemainingMs), MuseDurationMs);
        destination[38] = Fraction(BardMechanics.GaugeOf(state, PlanGaugeField.EthosRemainingMs), EthosDurationMs);
        destination[39] = Fraction(ToNextBurstMs(in state), BurstCycleMs);
        destination[40] = Fraction(state.BurstCycleMs, TimelineCycleMs);
        destination[41] = repertoireMax > 0
            ? Math.Clamp((repertoireMax - BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire)) / (float)repertoireMax, 0f, 1f)
            : 0f;
    }

    // 距下一拍诗心判定的比例（1 = 就在下一拍，0 = 刚判过）。没有下一拍（已过 42 秒）记 1：
    // 那首歌的剩余拍数已经是 0，读"1"只是让"没有下一拍"与"下一拍马上到"在特征上同为高位。
    private static float NextProcFraction(long songRemainingMs)
    {
        var elapsed = SongDurationMs - songRemainingMs;
        var boundary = ((elapsed / BardMechanics.SongProcIntervalMs) + 1) * BardMechanics.SongProcIntervalMs;
        if (boundary >= SongDurationMs)
            return 1f;

        return (boundary - elapsed) / (float)BardMechanics.SongProcIntervalMs;
    }

    // 一个动作所在复唱组的剩余毫秒；已经有一层充能或读数未知时为 0（与 ToNextHeartbreakChargeMs 同口径）。
    private static long RecastRemainingMs(in PlannerState state, int actionId)
    {
        if (BardActionTable.Find(actionId) is not { } spec)
            return 0;

        var index = state.IndexOfRecastGroup(BardActionTable.GroupKeyOf(in spec));
        if (index < 0)
            return 0;

        var slot = state.RecastGroups[index];
        if (slot.NextChargeAtMs == PlannerClock.UnknownMs)
            return 0;

        var ahead = slot.NextChargeAtMs - state.NowMs;
        return ahead > 0 ? ahead : 0;
    }

    private const long SongDurationMs = 45_000;
    private const long SongCycleMs = 120_000;
    private const long MuseDurationMs = 10_000;
    private const long EthosDurationMs = 30_000;
    private const long TimelineCycleMs = 200_000;
    private const int BardBalladId = 114;
    private const int BardArmyId = 116;
    private const int BardMinuetId = 3559;

    // 距下一次自身爆发（猛者 101 / 战斗之声 118 / 光明神 25785 三组）的毫秒数；已就绪或未知时为 0。
    private static long ToNextBurstMs(in PlannerState state)
    {
        var best = long.MaxValue;
        foreach (var key in BurstGroupKeys)
        {
            var index = state.IndexOfRecastGroup(key);
            if (index < 0)
                continue;
            var at = state.RecastGroups[index].NextChargeAtMs;
            if (at == PlannerClock.UnknownMs)
                continue;
            var ahead = at - state.NowMs;
            if (ahead <= 0)
                return 0;
            if (ahead < best)
                best = ahead;
        }

        return best == long.MaxValue ? 0 : best;
    }

    // 距下一次碎心/雨充能（共享组 100 + 36975）的毫秒数；已有充能或未知时为 0。
    private static long ToNextHeartbreakChargeMs(in PlannerState state)
    {
        var index = state.IndexOfRecastGroup(HeartbreakGroupKey);
        if (index < 0)
            return 0;
        var slot = state.RecastGroups[index];
        if (slot.NextChargeAtMs == PlannerClock.UnknownMs)
            return 0;
        var ahead = slot.NextChargeAtMs - state.NowMs;
        return ahead > 0 ? ahead : 0;
    }

    private static readonly int[] BurstGroupKeys = [100 + 101, 100 + 118, 100 + 25785];
    private const int HeartbreakGroupKey = 100 + 36975;
    private const long BurstCycleMs = 120_000;
    private const float HeartbreakRecastMs = 15_000f;

    /// <summary>填 Gain 向量：每个组的最高 Gain（0..9），最后一格给填充 GCD。</summary>
    public static void BuildGains(
        BardPlanningKernel kernel,
        in PlannerState state,
        PlanActionKind lane,
        in BardDirective directive,
        Span<GreedyCandidate> buffer,
        Span<float> destination)
    {
        for (var index = 0; index < GainCount; index++)
            destination[index] = 0f;

        var count = GreedyCandidates.Collect(kernel, in state, in directive, lane, buffer, out _);
        for (var index = 0; index < count; index++)
        {
            var candidate = buffer[index];
            var group = BardDirectiveGroups.GroupOf(candidate.Action.ActionId);
            var slot = group is BardDirectiveGroup.None ? GainCount - 1 : (int)group - 1;
            var gain = float.IsFinite(candidate.Gain) ? Math.Max(0f, candidate.Gain) : 0f;
            if (gain > destination[slot])
                destination[slot] = gain;
        }

        for (var index = 0; index < GainCount; index++)
            destination[index] = Math.Clamp(destination[index] / 1_000f, 0f, 2f);
    }

    // 队友团辅的固定相位（brief 决策 2/6 的无轴口径）：每 120 秒的 [5s, 25s) 增伤。
    internal static (bool Active, long UntilMs, long ToNextMs) PartyWindow(long nowMs)
    {
        var phase = nowMs - PartyBuffStartMs;
        var offset = phase % PartyBuffCycleMs;
        if (offset < 0)
            offset += PartyBuffCycleMs;

        return offset < PartyBuffDurationMs
            ? (true, PartyBuffDurationMs - offset, 0)
            : (false, 0, PartyBuffCycleMs - offset);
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

    private static long MaxDotMultiplier(in PlannerState state, uint statusId)
    {
        var best = 0L;
        for (var enemy = 0; enemy < state.EnemyCount; enemy++)
        {
            for (var slot = 0; slot < PlanCapacity.EnemyStatusesPerEnemy; slot++)
            {
                var status = state.Enemies[enemy].Statuses[slot];
                if (!status.IsUsed || status.StatusId != statusId)
                    continue;

                var multiplier = status.DotSnapshot.DamageMultiplierMilli;
                if (multiplier != PlanDotSnapshot.UnknownMilli && multiplier > best)
                    best = multiplier;
            }
        }

        return best;
    }

    // 自身爆发 buff 的持续时长（猛者 / 战斗之声 20 s，光明神 20 s 同量级）：归一化尺度。
    private const float BurstBuffDurationMs = 20_000f;

    private static bool HasSelf(in PlannerState state, uint statusId) =>
        BardMechanics.IndexOfSelfStatus(in state, statusId) >= 0;

    // 自身状态的剩余毫秒（没挂或到期未知 = 0）：读同一个下标，与 HasSelf 的存在性判断同源。
    private static long SelfRemainingMs(in PlannerState state, uint statusId)
    {
        var index = BardMechanics.IndexOfSelfStatus(in state, statusId);
        if (index < 0)
            return 0;

        var slot = state.SelfStatuses[index];
        return slot.HasKnownExpiry ? slot.RemainingAtMs(state.NowMs) : 0;
    }

    private static long RemainingCombatMs(in PlannerState state) =>
        state.CombatEndMs > state.NowMs ? state.CombatEndMs - state.NowMs : 0;

    private static float Fraction(long value, float scale) => scale <= 0f ? 0f : Math.Clamp(value / scale, 0f, 2f);

    private static float Fraction(float value, float scale) => scale <= 0f ? 0f : Math.Clamp(value / scale, 0f, 2f);
}


