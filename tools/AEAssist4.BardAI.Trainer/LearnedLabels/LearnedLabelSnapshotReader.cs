using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 快照读取器：在切点时刻从 <see cref="SimulatedCombatWorld"/> 的公开读数读出 <see cref="LearnedDecisionSnapshot"/>。
/// 读不出的量写 NaN 并登记到 <see cref="LearnedDecisionSnapshot.UnreadFields"/>，不补 0 / 1 / +∞ 冒充真值。
/// 来源：DoT 快照倍率与当前倍率来自世界的只读访问器；充能来自 MaxCharges / CurrentCharges / GetNextChargeMs；
/// 目标可选中与存活来自实体读数与窗口；禁区来自 FightSchedule 的锁行动 / 死亡窗口。
/// </summary>
public static class LearnedLabelSnapshotReader
{
    // 队友增益循环（与 BardKpi 的 120 秒周期一致）。
    private const double PartyCycleMs = 120_000d;

    // 烈毒咬（Caustic Bite）动作 id，对应 SimulatedActionSpecs.BardDefaults 中的 Gcd(7406)。
    private const uint CausticBiteActionId = 7_406;

    // 心神风：SimulatedActionSpecs 中未声明，读数不可得。
    private const string MindWindUnreadReason = "未读出：心神风未在 SimulatedActionSpecs 中声明";

    /// <summary>在切点重放前缀并读出快照；前缀不产生切点行时返回 null。</summary>
    public static LearnedDecisionSnapshot? Capture(
        FflogsReferenceSequence parse,
        LearnedLabelCut cut,
        LearnedLabelCutContext context,
        long? gcdMs,
        bool secondTarget,
        ulong seed)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var prefix = PrefixReplay.Truncate(parse, cut.RowIndex);
        var observer = new LearnedLabelSnapshotObserver(cut, context);
        DirectWorldReplay.Run(
            prefix,
            FightSchedule.Free,
            gcdDurationMs: gcdMs,
            dotPhaseMs: 0,
            stepMs: 10,
            secondTarget: secondTarget,
            observer: observer,
            procSeed: seed);
        return observer.Snapshot;
    }

    /// <summary>在 <paramref name="tMs"/> 时刻读出快照（调用方必须在行前回调里调用，此时世界处于切点）。</summary>
    public static LearnedDecisionSnapshot Read(SimulatedCombatWorld world, long tMs, LearnedLabelCutContext context)
    {
        ArgumentNullException.ThrowIfNull(world);
        var mainId = TrainingWorld.MainTargetObjectId;
        var main = (uint)mainId;
        var now = (double)tMs;
        var unread = new List<string>();

        // 尾声数与歌剩余时长：读自量谱。
        var coda = 0;
        var songRemaining = 0d;
        if (world.TryReadGauge(out var payload) && payload.Bard is { } gauge)
        {
            coda = CodaCount(gauge);
            songRemaining = gauge.SongRemainingMs;
        }

        var song = world.ActiveSong;
        var sv = (int)world.SoulVoice;
        var rep = (int)world.Repertoire;
        var repMax = BardGaugeFacts.MaxRepertoireFor(song);
        var window = context.Window;

        // 充能：放血读自 Bloodletter 声明；烈毒咬读自 7406 声明；心神风无声明，直接登记 unread。
        var bloodletter = Charge(world, RReadRowRecorder.BloodletterId, "BloodletterCharge", unread);
        var causticCharge = Charge(world, CausticBiteActionId, "CausticBiteCharge", unread);
        var mindWindCharge = MindWindUnread(unread);

        // 溢出：已到上限读 0；未到上限依赖未来随机判定，公开读数给不出确定时刻，记 NaN 并登记。
        var svOverflow = OverflowMs(sv >= LearnedLabelConstants.SoulVoiceCap, "SoulVoiceOverflowMs", unread);
        var repOverflow = OverflowMs(repMax > 0 && rep >= repMax, "RepertoireOverflowMs", unread);

        // 目标：可选中 = 实体在场 + 可选中 + 未死亡 + 当前窗口不压 Untargetable；存活 = 无 despawn 声明时 +∞。
        var selectable = false;
        var aliveMs = 0d;
        if (world.TryReadLiveEntity(mainId, out var entity))
        {
            var blocked = (world.Schedule.WindowAt(tMs) & FightWindow.Untargetable) != 0;
            selectable = entity.IsTargetable == true && entity.IsDead != true && !blocked;
            aliveMs = entity.IsDead == true ? 0d : DespawnRemainingMs(world, mainId, tMs);
        }

        // 禁区：锁行动 / 死亡窗口的半开区间表；permitUntil 与下一禁区起点由它推出。
        var forbidden = ForbiddenIntervals(world);
        var permit = LearnedTimelineMask.PermitUntil(tMs, forbidden);
        var permitMs = permit == long.MaxValue ? double.PositiveInfinity : permit;

        var causticDot = Dot(world, BardStatusIds.CausticBite, main, "CausticBiteDot", unread);
        var stormDot = Dot(world, BardStatusIds.Stormbite, main, "StormbiteDot", unread);

        return new LearnedDecisionSnapshot
        {
            SoulVoice = sv,
            Repertoire = rep,
            CodaCount = coda,
            ActiveSong = (int)song,
            SongRemainingMs = songRemaining,
            BloodletterCharge = bloodletter,
            CausticBiteCharge = causticCharge,
            MindWindCharge = mindWindCharge,
            DistToWindowStartMs = window.Found ? window.StartMs - now : double.PositiveInfinity,
            DistToWindowEndMs = window.Found ? window.EndMs - now : double.PositiveInfinity,
            GcdsRemainingInWindow = context.GcdsInWindow,
            SoulVoiceOverflowMs = svOverflow,
            RepertoireOverflowMs = repOverflow,
            MsToNextGcd = world.GetRemainingGCDMs(),
            CausticBiteDot = causticDot,
            StormbiteDot = stormDot,
            CurrentMultiplier = (double)world.CurrentDamageMultiplierFor(mainId),
            TargetSelectable = selectable,
            TargetAliveMs = aliveMs,
            MsToFightEnd = context.DurationMs - now,
            FightEndKnown = true,
            NowMs = now,
            PermitUntilMs = permitMs,
            NextForbiddenStartMs = NextForbiddenStartMs(forbidden, tMs),
            PartyBuffActive = world.PartySupportActive,
            PartyWindowPhaseMs = now % PartyCycleMs,
            UnreadFields = unread,
        };
    }

    // 充能读数：动作声明的 MaxCharges（0 = 未声明）；未声明登记 unread；满层时倒计时为 0，
    // 否则 = 下一层时间 + 余下层数 × 单层时长（单层时长取 GetRecastTime 的 PerChargeMs）。
    private static LearnedChargeReading Charge(SimulatedCombatWorld world, uint spellId, string field, List<string> unread)
    {
        var max = world.MaxCharges(spellId);
        if (max <= 0)
        {
            unread.Add($"{field}:未读出（动作 {spellId} 未在 SimulatedActionSpecs 中声明）");
            return new LearnedChargeReading(-1, -1, double.NaN);
        }

        var charges = (int)world.CurrentCharges(spellId);
        if (charges >= max)
            return new LearnedChargeReading(charges, max, 0d);
        // 单层动作：世界的 NextChargeInMs 在 MaxCharges<=1 时恒报 0，"攒满"即"可再按"，取 GetCooldownMs（ReadyInMs）。
        if (max == 1)
            return new LearnedChargeReading(charges, max, (double)world.GetCooldownMs(spellId));
        var perCharge = world.GetRecastTime(spellId).TotalMilliseconds;
        var fullIn = world.GetNextChargeMs(spellId) + (max - charges - 1) * perCharge;
        return new LearnedChargeReading(charges, max, fullIn);
    }

    // 心神风：无声明，MaxCharges = -1、FullInMs = NaN，并登记 unread（非 0 静默值）。
    private static LearnedChargeReading MindWindUnread(List<string> unread)
    {
        unread.Add($"MindWindCharge:{MindWindUnreadReason}");
        return new LearnedChargeReading(-1, -1, double.NaN);
    }

    // 溢出时刻：已到上限读 0（真值）；否则 NaN 并登记（依赖未来歌曲判定，公开读数无确定时刻）。
    private static double OverflowMs(bool full, string field, List<string> unread)
    {
        if (full)
            return 0d;
        unread.Add($"{field}:未读出（未满时距溢出依赖未来随机判定，公开读数无确定时刻）");
        return double.NaN;
    }

    // DoT 读数：不在场时剩余 0、快照 NaN（无快照）；在场但访问器失败则登记 unread；在场则读剩余与快照倍率。
    private static LearnedDotReading Dot(SimulatedCombatWorld world, uint statusId, uint target, string field, List<string> unread)
    {
        if (!world.TryGetStatus(statusId, target, out var ms))
            return new LearnedDotReading(0d, double.NaN);
        var remaining = (double)Math.Max(0L, ms);
        if (!world.TryGetStatusSnapshotMultiplier(statusId, target, out var snapshot))
        {
            unread.Add($"{field}:未读出（状态在场但快照倍率访问失败）");
            return new LearnedDotReading(remaining, double.NaN);
        }
        return new LearnedDotReading(remaining, snapshot);
    }

    // 目标剩余存活：有 DespawnMs 声明则为 despawn - now（不小于 0），否则 +∞（时间轴未声明消失）。
    private static double DespawnRemainingMs(SimulatedCombatWorld world, ulong objectId, long tMs)
    {
        foreach (var target in world.TimelineTargets)
        {
            if (target.ObjectId == objectId && target.DespawnMs is { } despawn)
                return Math.Max(0L, despawn - tMs);
        }
        return double.PositiveInfinity;
    }

    // 禁区 = 玩家不可行动的窗口（锁行动 / 死亡）；半开区间 [StartMs, EndMs)。
    private static List<(long StartMs, long EndMs)> ForbiddenIntervals(SimulatedCombatWorld world)
    {
        var result = new List<(long StartMs, long EndMs)>();
        foreach (var segment in world.Schedule.Segments)
        {
            if ((segment.Window & (FightWindow.ActionLocked | FightWindow.PlayerDead)) != 0)
                result.Add((segment.StartMs, segment.EndMs));
        }
        return result;
    }

    // 下一个禁区起点（严格晚于 tMs）；之后无禁区为 +∞。
    private static double NextForbiddenStartMs(List<(long StartMs, long EndMs)> forbidden, long tMs)
    {
        var next = double.PositiveInfinity;
        foreach (var (start, _) in forbidden)
        {
            if (start > tMs && start < next)
                next = start;
        }
        return next;
    }

    // 三个尾声槽里非 None 的个数。
    private static int CodaCount(BardGauge gauge)
    {
        var count = 0;
        if (gauge.Coda1 != BardCoda.None) count++;
        if (gauge.Coda2 != BardCoda.None) count++;
        if (gauge.Coda3 != BardCoda.None) count++;
        return count;
    }
}

