using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 快照读取器：在切点时刻从 <see cref="SimulatedCombatWorld"/> 读出 <see cref="LearnedDecisionSnapshot"/>。
/// 只读世界的公开读数；无法从公开接口得到的量按下列保守值写入（偏差见 <c>docs</c> 外的命令摘要）：
/// Caustic/Mind Wind 充能 = 不可用（0/0）、DoT 快照倍率与 M_now = 1、溢出 = 已满则 0 否则 +∞、
/// 目标可选中 = 真、目标存活 = +∞、无禁区（FightSchedule.Free，permit = +∞）。
/// </summary>
public static class LearnedLabelSnapshotReader
{
    // 队友增益循环（与 BardKpi 的 120 秒周期一致）。
    private const double PartyCycleMs = 120_000d;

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
        var main = (uint)TrainingWorld.MainTargetObjectId;

        var coda = 0;
        var songRemaining = 0d;
        if (world.TryReadGauge(out var payload) && payload.Bard is { } gauge)
        {
            coda = CodaCount(gauge);
            songRemaining = gauge.SongRemainingMs;
        }

        var window = context.Window;
        var now = (double)tMs;
        var sv = (int)world.SoulVoice;
        var rep = (int)world.Repertoire;

        return new LearnedDecisionSnapshot
        {
            SoulVoice = sv,
            Repertoire = rep,
            CodaCount = coda,
            ActiveSong = (int)world.ActiveSong,
            SongRemainingMs = songRemaining,
            BloodletterCharge = Charge(world, RReadRowRecorder.BloodletterId),
            CausticBiteCharge = new LearnedChargeReading(0, 0, 0d),
            MindWindCharge = new LearnedChargeReading(0, 0, 0d),
            DistToWindowStartMs = window.Found ? window.StartMs - now : double.PositiveInfinity,
            DistToWindowEndMs = window.Found ? window.EndMs - now : double.PositiveInfinity,
            GcdsRemainingInWindow = context.GcdsInWindow,
            SoulVoiceOverflowMs = sv >= LearnedLabelConstants.SoulVoiceCap ? 0d : double.PositiveInfinity,
            RepertoireOverflowMs = rep >= LearnedLabelConstants.RepertoireCap ? 0d : double.PositiveInfinity,
            MsToNextGcd = world.GetRemainingGCDMs(),
            CausticBiteDot = Dot(world, BardStatusIds.CausticBite, main),
            StormbiteDot = Dot(world, BardStatusIds.Stormbite, main),
            CurrentMultiplier = 1d,
            TargetSelectable = true,
            TargetAliveMs = double.PositiveInfinity,
            MsToFightEnd = context.DurationMs - now,
            FightEndKnown = true,
            NowMs = now,
            PermitUntilMs = double.PositiveInfinity,
            NextForbiddenStartMs = double.PositiveInfinity,
            PartyBuffActive = world.PartySupportActive,
            PartyWindowPhaseMs = now % PartyCycleMs,
        };
    }

    // 充能读数：不可用（MaxCharges = 0）写 0/0/0；满层时倒计时为 0，否则下一层时间 + 余下层数 × 单层时长。
    private static LearnedChargeReading Charge(SimulatedCombatWorld world, uint spellId)
    {
        var max = world.MaxCharges(spellId);
        if (max <= 0)
            return new LearnedChargeReading(0, 0, 0d);
        var charges = (int)world.CurrentCharges(spellId);
        if (charges >= max)
            return new LearnedChargeReading(charges, max, 0d);
        var perCharge = world.GetRecastTime(spellId).TotalMilliseconds;
        var fullIn = world.GetNextChargeMs(spellId) + (max - charges - 1) * perCharge;
        return new LearnedChargeReading(charges, max, fullIn);
    }

    // DoT 读数：剩余读自世界（不在场为 0）；快照倍率按 1 占位。
    private static LearnedDotReading Dot(SimulatedCombatWorld world, uint statusId, uint target)
    {
        var remaining = world.TryGetStatus(statusId, target, out var ms) ? (double)Math.Max(0L, ms) : 0d;
        return new LearnedDotReading(remaining, 1d);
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
