namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 把 <see cref="Top20EnvironmentEvidence"/> 折成清单里的 <see cref="Top20Environment"/>。
/// 只做归类与窗口合并，不做推断：任何"日志里没有"的维度一律写 `unknown` + reason，绝不补 0。
/// </summary>
public static class Top20EnvironmentBuilder
{
    /// <summary>没有时长（0 / 缺失）的增益按"持续到战斗结束"记，并把这个事实写进 basis。</summary>
    public const long OpenEndedDurationMs = 0;

    /// <summary>组一次环境。`durationMs` 用来给没有 `removebuff` 的增益封口。</summary>
    public static Top20Environment Build(
        Top20EnvironmentEvidence evidence,
        long startTimeMs,
        long durationMs,
        long bardActorId,
        long? bossActorId)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        var targetability = BuildTargetability(evidence.Targetability, durationMs);
        var partyBuffs = BuildPartyBuffs(evidence.PartyBuffs, durationMs);
        var missing = Missing(evidence, targetability, partyBuffs);

        var worldFacts = new Top20WorldFacts(
            FightStart: new Top20DeclaredText(
                Top20Knownness.Known,
                startTimeMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "meta.startTime",
                null),
            DurationMs: new Top20DeclaredInt(Top20Knownness.Known, (int)Math.Min(durationMs, int.MaxValue), "meta.durationMs", null),
            BossActorId: bossActorId is { } boss
                ? new Top20DeclaredInt(Top20Knownness.Known, (int)Math.Min(boss, int.MaxValue), "actors.json subtype=Boss", null)
                : new Top20DeclaredInt(Top20Knownness.Unknown, null, null, "no boss actor could be identified in this cache"),
            Targetability: targetability,
            Geometry: evidence.Geometry,
            PartyBuffs: partyBuffs,
            ItemUses: evidence.ItemUses,
            Deaths: evidence.Deaths,
            PrePullSource: new Top20DeclaredText(
                Top20Knownness.Known,
                "combatantinfo.auras",
                "events.jsonl combatantinfo",
                "the cache carries no event earlier than meta.startTime, so pre-pull state can only come from the combatantinfo aura list"));

        var forecast = new Top20PolicyForecast(
            Timeline: "revealed-in-fight only",
            Revealed: ["targetability changes already elapsed", "party buffs already applied", "item uses already committed"],
            Withheld: ["future targetability windows", "future party buff windows", "exact boss death time", "future proc outcomes"]);

        return new Top20Environment(
            Hash: Hash(evidence, startTimeMs, durationMs, bardActorId, bossActorId),
            Completeness: missing.Count == 0 ? Top20Knownness.Known : Top20Knownness.Partial,
            Missing: missing,
            WorldFacts: worldFacts,
            PolicyForecast: forecast);
    }

    /// <summary>
    /// 名单里真正还缺的维度；空表示 `completeness` 可以写 `known`。`targetability` 只在没有变化窗口时算缺：
    /// 日志只能证明"变过"，证明不了"没变过"。
    /// </summary>
    private static List<string> Missing(
        Top20EnvironmentEvidence evidence,
        IReadOnlyList<Top20TargetabilityWindow> targetability,
        IReadOnlyList<Top20BuffWindow> partyBuffs)
    {
        var missing = new List<string>();

        // 只记"确实变过"的窗口：没有变过不等于一直可选，只是没有记录。
        if (targetability.Count == 0)
            missing.Add("target-lifecycles");

        if (evidence.Geometry.Count == 0)
            missing.Add("target-geometry");

        // 队友一个增益都没给，可能是真的没有，也可能是 subType 认不出来；证据层分不开，照实记缺。
        if (partyBuffs.Count == 0)
            missing.Add("party-buff-windows");

        // 药品级能分，但库存与初始 CD 缓存里没有——那一半永远缺，只有 v3 缓存才可能补上。
        missing.Add("potion-conditions");

        return missing;
    }

    /// <summary>
    /// 把可选中翻转折成窗口。第一条之前按"可选中"记，`basis` 写明这是假设而不是证据（多数 parse 一条
    /// `targetabilityupdate` 都没有，不给默认就只剩"不知道"）。
    /// </summary>
    private static List<Top20TargetabilityWindow> BuildTargetability(
        IReadOnlyList<Top20TargetableChange> changes,
        long durationMs)
    {
        var windows = new List<Top20TargetabilityWindow>();
        if (changes.Count == 0)
            return windows;

        var ordered = changes.OrderBy(change => change.AtMs).ThenBy(change => change.ActorId).ToArray();
        var start = ordered[0].AtMs > 0
            ? new Top20TargetabilityWindow(0, true, "assumed-targetable: the log records no change before the first one")
            : null;
        if (start is not null)
            windows.Add(start);

        foreach (var change in ordered)
            windows.Add(new Top20TargetabilityWindow(change.AtMs, change.Targetable, $"logged targetabilityupdate for actor {change.ActorId}"));

        // 最后一次翻转不是"恢复可选"时，补一条显式收尾到战斗结束。
        var last = ordered[^1];
        if (!last.Targetable && last.AtMs < durationMs)
            windows.Add(new Top20TargetabilityWindow(durationMs, false, "no further targetabilityupdate; the last logged state holds to the end"));

        return windows;
    }

    /// <summary>
    /// 把增益事件折成窗口：`apply` 开窗、`refresh` 延长、`remove` 关窗。
    /// 键是 `(source, ability)`：同一队友的同一 buff 才是一条窗，不同队友的同一 buff 并发存在。
    /// </summary>
    private static List<Top20BuffWindow> BuildPartyBuffs(
        IReadOnlyList<Top20BuffChange> changes,
        long durationMs)
    {
        var windows = new List<Top20BuffWindow>();
        var open = new Dictionary<(long Source, uint Ability), (long FromMs, long DurationMs, string Kind)>();

        foreach (var change in changes.OrderBy(change => change.AtMs))
        {
            var key = (change.SourceId, change.AbilityId);
            if (string.Equals(change.Kind, "remove", StringComparison.Ordinal))
            {
                if (open.Remove(key, out var applied))
                    windows.Add(new Top20BuffWindow(applied.FromMs, change.AtMs, change.SourceId, change.AbilityId, applied.Kind));
                continue;
            }

            // `refresh` 是"再续一段"，不是"重新开始"：窗口起点仍是首次施加的那一刻（团辅对齐看的就是它）。
            if (open.TryGetValue(key, out var existing))
            {
                open[key] = (existing.FromMs, change.DurationMs ?? OpenEndedDurationMs, existing.Kind);
            }
            else
            {
                open[key] = (change.AtMs, change.DurationMs ?? OpenEndedDurationMs, change.Kind);
            }
        }

        // 没有 remove 的增益按它自己声明的时长封口；连时长都没有就封到战斗结束。
        foreach (var (key, applied) in open)
        {
            var toMs = applied.DurationMs > 0 ? applied.FromMs + applied.DurationMs : durationMs;
            windows.Add(new Top20BuffWindow(applied.FromMs, Math.Min(toMs, durationMs), key.Source, key.Ability, applied.Kind));
        }

        return windows.OrderBy(window => window.FromMs).ThenBy(window => window.SourceId).ThenBy(window => window.AbilityId).ToList();
    }

    /// <summary>环境哈希：只吃证据本身与几个身份常数；改采集方式会改哈希，重跑同一份语料不会。</summary>
    private static string Hash(
        Top20EnvironmentEvidence evidence,
        long startTimeMs,
        long durationMs,
        long bardActorId,
        long? bossActorId)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"{startTimeMs}|{durationMs}|{bardActorId}|{bossActorId?.ToString() ?? "none"}");
        foreach (var change in evidence.Targetability)
            builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"|t:{change.AtMs}:{change.ActorId}:{change.Targetable}");
        foreach (var aggregate in evidence.Geometry)
        {
            builder.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"|g:{aggregate.ActorId}:{aggregate.Samples}:{aggregate.MinX:G17}:{aggregate.MaxX:G17}:{aggregate.MinY:G17}:{aggregate.MaxY:G17}");
        }

        foreach (var buff in evidence.PartyBuffs)
            builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"|b:{buff.Kind}:{buff.AtMs}:{buff.SourceId}:{buff.AbilityId}:{buff.DurationMs?.ToString() ?? "none"}");
        foreach (var use in evidence.ItemUses)
            builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"|i:{use.AtMs}:{use.ItemId}");
        foreach (var death in evidence.Deaths)
            builder.Append(System.Globalization.CultureInfo.InvariantCulture, $"|d:{death.AtMs}:{death.TargetId}");

        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexStringLower(bytes);
    }
}
