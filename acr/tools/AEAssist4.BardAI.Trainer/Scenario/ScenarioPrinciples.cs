using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 从一次配对重放的账里量原则：与 <see cref="PrincipleReading"/> 同口径，不采样、不额外跑世界。
///
/// <para>
/// 输入都是这一场已经客观存在的东西：宿主的决策日志（每发提交的动作 id、灵魂之声、诗心）、
/// 世界的状态时间轴（DoT 刷新）、世界时间轴（免疫窗）。任何一项缺失都只会让读数更保守
/// （少记浪费），不会凭空判候选更好——门要求「不劣」，少记自己这一侧的浪费是危险的，
/// 所以三条来源都必须是**两侧共用的同一条**路径，不能一边有一边没有。
/// </para>
/// </summary>
internal static class ScenarioPrinciples
{
    // 契约里的绝峰箭门槛：灵魂之声 < 80 就放 = 一次浪费。
    private const int ApexSoulVoiceFloor = 80;

    // 契约里的完美音调门槛：诗心 < 2 就放 = 一次浪费。
    private const int PitchPerfectRepertoireFloor = 2;

    // 爆发开关的价值 = 它开出来的 20 秒窗口（与 `BardEpisodeRunner.CountWastedBurst` 同口径）。
    private const long BurstWindowMs = 20_000;

    // 纷乱箭的 proc 持续 10 秒（xivanalysis `BARRAGE` duration 10 000）。
    private const long BarrageProcMs = 10_000;

    private const uint ApexArrowId = 16_496;
    private const uint PitchPerfectId = 7_404;
    private const uint BarrageId = 107;

    // 100 级毒系 DoT 的状态 id（低级形态另有两对，配对重放只跑 100 级动作）。
    private static readonly uint[] DotStatusIds = [1200u, 1201u, 124u, 129u];

    /// <summary>量这一场的六条原则读数。</summary>
    public static PrincipleReading Measure(
        IReadOnlyList<(long AtMs, uint GameId, int SoulVoice, int Repertoire)> decisions,
        IReadOnlyList<DiagnosticStatusEvent> statuses,
        FightSchedule schedule,
        long activeMs,
        long invulnerableMs,
        int controlViolations,
        int burstCoveredGcds,
        int burstWindowShortfall)
    {
        return new PrincipleReading(
            ResourceWaste(decisions),
            DotClipPerMin(statuses, activeMs),
            WastedBurstMs(decisions, schedule, invulnerableMs),
            controlViolations,
            burstCoveredGcds,
            burstWindowShortfall);
    }

    // 三项浪费：绝峰箭时灵魂之声不足、完美音调时诗心不足、纷乱箭的 proc 没被消费。
    private static int ResourceWaste(IReadOnlyList<(long AtMs, uint GameId, int SoulVoice, int Repertoire)> decisions)
    {
        var waste = 0;
        for (var index = 0; index < decisions.Count; index++)
        {
            var (atMs, gameId, soulVoice, repertoire) = decisions[index];
            if (gameId == ApexArrowId)
            {
                if (soulVoice < ApexSoulVoiceFloor)
                    waste++;
            }
            else if (gameId == PitchPerfectId)
            {
                if (repertoire < PitchPerfectRepertoireFloor)
                    waste++;
            }
            else if (gameId == BarrageId && !ConsumesBarrageProc(decisions, index, atMs + BarrageProcMs))
            {
                waste++;
            }
        }

        return waste;
    }

    // 纷乱箭之后的第一发 GCD 必须是辉煌箭 / 影噬箭 / 爆破箭（10 秒内），否则那层 proc 白给。
    private static bool ConsumesBarrageProc(
        IReadOnlyList<(long AtMs, uint GameId, int SoulVoice, int Repertoire)> decisions,
        int barrageIndex,
        long deadlineMs)
    {
        for (var index = barrageIndex + 1; index < decisions.Count; index++)
        {
            var (atMs, gameId, _, _) = decisions[index];
            if (atMs > deadlineMs)
                return false;
            if (!BardActions.TryFindByCanonicalId(gameId, out var action))
                continue;
            ref readonly var definition = ref BardActions.Of(action);
            if ((definition.Tags & BardActionTag.Gcd) == 0)
                continue;
            return action is BardAction.RefulgentArrow or BardAction.Shadowbite or BardAction.BlastArrow;
        }

        // 10 秒内没有下一格 GCD 且战斗在这 10 秒内结束 = 没有机会，不算浪费（契约同条）。
        return true;
    }

    // 每次刷新时被裁掉的旧剩余之和 ÷ (activeMs / 60 000)，单位秒/分钟（契约同单位）。
    private static double DotClipPerMin(IReadOnlyList<DiagnosticStatusEvent> statuses, long activeMs)
    {
        var minutes = Math.Max(1d, activeMs / 60_000d);
        var clippedMs = 0d;
        var remaining = new Dictionary<(uint StatusId, ulong Target), long>();
        foreach (var status in statuses)
        {
            if (System.Array.IndexOf(DotStatusIds, status.StatusId) < 0)
                continue;

            var key = (status.StatusId, status.TargetObjectId);
            if (status.Change == DiagnosticStatusChange.Removed)
            {
                remaining.Remove(key);
                continue;
            }

            if (status.Change == DiagnosticStatusChange.Refreshed && remaining.TryGetValue(key, out var expiresAt))
                clippedMs += Math.Max(0L, expiresAt - status.AtMs);

            remaining[key] = status.AtMs + (status.RemainingMs ?? 0L);
        }

        return clippedMs / 1_000d / minutes;
    }

    // 爆发开关发数 × 它开出来的窗口落在免疫里的部分（免疫窗外的部分不算）。
    private static long WastedBurstMs(
        IReadOnlyList<(long AtMs, uint GameId, int SoulVoice, int Repertoire)> decisions,
        FightSchedule schedule,
        long invulnerableMs)
    {
        if (invulnerableMs <= 0)
            return 0;

        var wasted = 0L;
        foreach (var (atMs, gameId, _, _) in decisions)
        {
            if (!BardActions.TryFindByCanonicalId(gameId, out var action))
                continue;
            ref readonly var definition = ref BardActions.Of(action);
            if ((definition.Tags & BardActionTag.BurstCooldown) == 0)
                continue;
            wasted += schedule.CoveredMs(FightWindow.Invulnerable, atMs, atMs + BurstWindowMs);
        }

        return wasted;
    }
}
