namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 把 <see cref="Top20EnvironmentEvidence"/> 折成清单里的 <see cref="Top20Environment"/>。
/// 这里只做归类与窗口合并，不做推断：任何"日志里没有"的维度一律写 `unknown` + reason，
/// 绝不补 0、绝不补默认装备、绝不用"没记录"冒充"没发生"（`Data/AGENTS.md` 的硬规矩）。
///
/// 各维度的真实可得性（91 份语料实测）：
/// - 可选中：`targetabilityupdate` 共 901 条、多数 parse 是 0 条 ⇒ 只能记"确实变过的窗口"。
/// - 几何：`cast` 的 `*Resources` 带坐标，350043/350049 条有 ⇒ 基本全覆盖，但只在有 cast 的 actor 上。
/// - 队友增益：只收打在诗人身上那一路，20–50 窗/份，可全量入清单。
/// - 药品级：物品 guid 可分档，但库存与初始 CD v2 缓存没有 ⇒ 记 unknown。
/// - 起手前状态：只能来自 `combatantinfo.auras`，语料无任何 `timestamp < startTime` 的事件。
/// - 玩家控制状态：91 份里只有 1 次诗人死亡 ⇒ 只能证明"没死过"，不能证明"没被控"。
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
    /// 名单里真正还缺的维度。一项都没有时返回空——那时 `completeness` 才允许写 `known`。
    /// 注意 `targetability` 永远进这份名单：日志只能证明"变过"，证明不了"没变过"。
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

        // 一份 parse 里队友一个增益都没给诗人，可能是真的没有，也可能是队友 subType 认不出来。
        // 两种情况在证据层区分不了，所以照实记缺。
        if (partyBuffs.Count == 0)
            missing.Add("party-buff-windows");

        // 药品级能分，但库存与初始 CD 缓存里没有——那一半永远缺，只有 v3 缓存才可能补上。
        missing.Add("potion-conditions");

        return missing;
    }

    /// <summary>
    /// 把可选中翻转折成窗口。第一条之前按"可选中"记，`basis` 写明这是假设而不是证据——
    /// 语料里多数 parse 一条 `targetabilityupdate` 都没有，如果不给这个默认，
    /// 整个目标生命周期就只剩一句"不知道"，反而丢掉了"日志期间没变过"这条信息。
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

        // 最后一次翻转如果不是"恢复可选"，那它一直持续到战斗结束；补一条显式收尾，
        // 免得读的人以为窗口表漏了尾巴。
        var last = ordered[^1];
        if (!last.Targetable && last.AtMs < durationMs)
            windows.Add(new Top20TargetabilityWindow(durationMs, false, "no further targetabilityupdate; the last logged state holds to the end"));

        return windows;
    }

    /// <summary>
    /// 把增益事件折成窗口：`apply` 开窗、`refresh` 延长、`remove` 关窗。
    /// 键是 `(source, ability)`——同一个队友的同一个 buff 才是一条窗，不同队友的同一个 buff 是并发存在的两条。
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

            // `refresh` 是"还在，再续一段"，不是"重新开始"：窗口起点仍然是首次施加的那一刻。
            // 把起点挪到刷新时刻会让一条 20 秒的增益看起来只持续了 14 秒，
            // 而"这个 buff 从什么时候开始覆盖"正是判断团辅对齐时唯一要看的东西。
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

    /// <summary>
    /// 环境哈希：只吃证据本身与几个身份常数。改采集方式会改哈希（对的），
    /// 重跑同一份语料不会（也是对的）。
    /// </summary>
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
