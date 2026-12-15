using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

/// <summary>副本机制事件蒸馏模式。</summary>
public enum EncounterEventFilterMode : byte
{
    /// <summary>自动判定：若样本为 v2 缓存或存在玩家防御/换坦/防击退施法，启用 <see cref="PlayerResponseAnchored"/>；否则回退 <see cref="StructuralAll"/>。</summary>
    Auto = 0,

    /// <summary>保留全部结构化 Boss 事件（兼容无玩家防御施法的合成单元测试夹具）。</summary>
    StructuralAll = 1,

    /// <summary>4 信号玩家响应锚定蒸馏：仅保留防击退、换坦、团队减伤、坦克单减、致死狂暴或 <c>keepActions</c> 显式保留的事件。</summary>
    PlayerResponseAnchored = 2,
}

/// <summary>单条机制事件的跨日志 4 信号玩家响应遥测。</summary>
public readonly record struct PlayerResponseTelemetry(
    double PlayerHitPresenceRate,
    double PartyMitigationRate,
    double TankMitigationRate,
    double AntiKnockbackRate,
    double TankSwapRate,
    double MedianPlayerHitCount,
    double MaxUnmitigatedRatio,
    int AntiKnockbackFightCount = 0,
    bool HasTankDebuffOrHit = false,
    double TankHitOrDebuffRate = 0.0);

/// <summary>4 信号机制蒸馏结果。</summary>
public readonly record struct PlayerResponseFilterResult(
    bool Keep,
    TimelineEncounterEventKind Kind,
    TimelineEventSeverity Severity,
    IReadOnlyList<string> Tags);

/// <summary>
/// 4 信号玩家响应机制蒸馏器：
/// <list type="number">
/// <item>防击退响应（仅 7548/7559）：强制归类为 <see cref="TimelineEncounterEventKind.Knockback"/>；</item>
/// <item>换坦响应（7533/7537 + 开场 5s 后盾姿次级佐证）：归类为 <see cref="TimelineEncounterEventKind.TankBuster"/>；</item>
/// <item>团队承伤与团减响应（命中人数 &gt;= 3）：保留 <c>Raidwide/MultiHit/Bleed/Stack</c>；</item>
/// <item>坦克承伤与单减响应（命中人数 1..2）：保留 <c>TankBuster</c>；</item>
/// <item>尾段致死狂暴（<see cref="TimelineEventSeverity.Lethal"/>）或 <c>keepActions</c> 白名单。</item>
/// </list>
/// </summary>
public static class PlayerResponseEventFilter
{
    /// <summary>判断玩家防击退技能（7548/7559）是否在机制命中窗口 <c>[-300ms, +6200ms]</c> 内生效。</summary>
    public static bool MatchesAntiKnockbackWindow(long playerCastMs, long impactMs, long spanEndMs) =>
        playerCastMs >= impactMs - DefensiveActionCatalog.AntiKnockbackWindowAfterMs
        && playerCastMs <= Math.Max(impactMs, spanEndMs) + DefensiveActionCatalog.AntiKnockbackWindowBeforeMs;

    /// <summary>判断换坦操作（7533/7537 或开场 5s 后盾姿）是否落在双向检查窗口 <c>[-4500ms, +8500ms]</c> 内。</summary>
    public static bool MatchesTankSwapWindow(long playerCastMs, long impactMs, long spanEndMs) =>
        playerCastMs >= impactMs - DefensiveActionCatalog.TankSwapWindowBeforeMs
        && playerCastMs <= Math.Max(impactMs, spanEndMs) + DefensiveActionCatalog.TankSwapWindowAfterMs;

    /// <summary>判断减伤技能（持续 <paramref name="durationMs"/>）是否覆盖事件命中区间。</summary>
    public static bool MatchesMitigationWindow(long playerCastMs, long durationMs, long impactMs, long spanEndMs) =>
        playerCastMs <= Math.Max(impactMs, spanEndMs) + 300L
        && playerCastMs + durationMs >= impactMs - 300L;

    /// <summary>解析有效蒸馏模式（<see cref="EncounterEventFilterMode.Auto"/> 在无任何 v2/防御施法证据时回退 <see cref="EncounterEventFilterMode.StructuralAll"/>）。</summary>
    public static EncounterEventFilterMode ResolveMode(
        EncounterEventFilterMode requested,
        bool hasPlayerResponseTelemetry) =>
        requested switch
        {
            EncounterEventFilterMode.StructuralAll => EncounterEventFilterMode.StructuralAll,
            EncounterEventFilterMode.PlayerResponseAnchored => EncounterEventFilterMode.PlayerResponseAnchored,
            _ => hasPlayerResponseTelemetry
                ? EncounterEventFilterMode.PlayerResponseAnchored
                : EncounterEventFilterMode.StructuralAll,
        };

    /// <summary>根据 4 信号玩家响应遥测决定事件是否保留、重写语义类别/危急度并附加标签。</summary>
    public static PlayerResponseFilterResult Evaluate(
        uint actionId,
        TimelineEncounterEventKind currentKind,
        TimelineEventSeverity currentSeverity,
        IReadOnlyList<string>? existingTags,
        in PlayerResponseTelemetry telemetry,
        bool isBleedMetadata = false,
        int waveCount = 1,
        IReadOnlySet<uint>? keepActions = null)
    {
        var tags = existingTags is { Count: > 0 }
            ? new List<string>(existingTags)
            : new List<string>();

        // 1. 有效防击退（Arm's Length / Surecast >= 25%）
        if (telemetry.AntiKnockbackRate >= 0.25)
        {
            AddTagIfMissing(tags, "knockback-immune-valid");
            var kbSeverity = currentSeverity < TimelineEventSeverity.Medium
                ? TimelineEventSeverity.Medium
                : currentSeverity;
            return new PlayerResponseFilterResult(true, TimelineEncounterEventKind.Knockback, kbSeverity, tags);
        }

        // 无有效防击退响应时，即便元数据带击退标志（如泰坦大地动摇 11111），也不得归类为 Knockback。
        var nonKbKind = ReclassifyIgnoredKnockback(currentKind, telemetry, isBleedMetadata, waveCount);

        // 2. 换坦死刑（Provoke / Shirk >= 35%，坦克吃死刑/debuff >= 50%，且中位受击人数 <= 2）
        var effectiveTankHitRate = telemetry.TankHitOrDebuffRate > 0
            ? telemetry.TankHitOrDebuffRate
            : (telemetry.HasTankDebuffOrHit ? telemetry.PlayerHitPresenceRate : 0.0);
        if (telemetry.TankSwapRate >= 0.35
            && effectiveTankHitRate >= 0.50
            && telemetry.MedianPlayerHitCount <= 2.0)
        {
            AddTagIfMissing(tags, "tank-swap");
            var tbSeverity = currentSeverity < TimelineEventSeverity.High
                ? TimelineEventSeverity.High
                : currentSeverity;
            return new PlayerResponseFilterResult(true, TimelineEncounterEventKind.TankBuster, tbSeverity, tags);
        }

        // 3. 团队伤害（命中玩家率 >= 50%、中位受击 >= 3 人，且团减覆盖 >= 40% 或未减伤占比 >= 45%）
        if (telemetry.PlayerHitPresenceRate >= 0.50
            && telemetry.MedianPlayerHitCount >= 3.0
            && (telemetry.PartyMitigationRate >= 0.40 || telemetry.MaxUnmitigatedRatio >= 0.45))
        {
            var partyKind = nonKbKind is TimelineEncounterEventKind.Raidwide
                or TimelineEncounterEventKind.MultiHit
                or TimelineEncounterEventKind.Bleed
                or TimelineEncounterEventKind.Stack
                or TimelineEncounterEventKind.Spread
                ? nonKbKind
                : isBleedMetadata
                    ? TimelineEncounterEventKind.Bleed
                    : waveCount >= 2
                        ? TimelineEncounterEventKind.MultiHit
                        : TimelineEncounterEventKind.Raidwide;

            return new PlayerResponseFilterResult(true, partyKind, currentSeverity, tags);
        }

        // 4. 单体/双坦死刑（命中玩家率 >= 50%、中位受击 1..2 人，且坦克单减/团减 >= 40% 或未减伤占比 >= 45%）
        if (telemetry.PlayerHitPresenceRate >= 0.50
            && telemetry.MedianPlayerHitCount >= 1.0
            && telemetry.MedianPlayerHitCount <= 2.0
            && (telemetry.TankMitigationRate >= 0.40
                || telemetry.PartyMitigationRate >= 0.40
                || telemetry.MaxUnmitigatedRatio >= 0.45))
        {
            return new PlayerResponseFilterResult(true, TimelineEncounterEventKind.TankBuster, currentSeverity, tags);
        }

        // 5. 致死狂暴或阶段规格显式白名单
        if (currentSeverity == TimelineEventSeverity.Lethal
            || nonKbKind == TimelineEncounterEventKind.Enrage
            || (keepActions is not null && keepActions.Contains(actionId)))
        {
            return new PlayerResponseFilterResult(true, nonKbKind, currentSeverity, tags);
        }

        return new PlayerResponseFilterResult(false, nonKbKind, currentSeverity, tags);
    }

    private static TimelineEncounterEventKind ReclassifyIgnoredKnockback(
        TimelineEncounterEventKind kind,
        in PlayerResponseTelemetry telemetry,
        bool isBleedMetadata,
        int waveCount)
    {
        if (kind != TimelineEncounterEventKind.Knockback)
            return kind;

        if (isBleedMetadata)
            return TimelineEncounterEventKind.Bleed;
        if (waveCount >= 2 && telemetry.MedianPlayerHitCount >= 3.0)
            return TimelineEncounterEventKind.MultiHit;
        if (telemetry.MedianPlayerHitCount >= 3.0)
            return TimelineEncounterEventKind.Raidwide;
        if (telemetry.MedianPlayerHitCount is >= 1.0 and <= 2.0
            && (telemetry.HasTankDebuffOrHit || telemetry.MaxUnmitigatedRatio > 0.40))
            return TimelineEncounterEventKind.TankBuster;
        if (telemetry.PlayerHitPresenceRate > 0)
            return TimelineEncounterEventKind.Raidwide;
        return TimelineEncounterEventKind.Mechanic;
    }

    private static void AddTagIfMissing(List<string> tags, string tag)
    {
        if (!tags.Contains(tag, StringComparer.Ordinal))
            tags.Add(tag);
    }
}
