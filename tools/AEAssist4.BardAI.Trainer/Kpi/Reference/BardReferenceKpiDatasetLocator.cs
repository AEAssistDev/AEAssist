using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 在 `--out` 数据根下找"这条参考 parse 的那份 v2 缓存"。
///
/// **目录名不可信**：`v2-101-a&lt;actor&gt;` 里的 actor 只是下载参数，同一份报告同一场可能有多份缓存，
/// 其中有的诗人 actor 是错的（0 条 cast）。实测 `v2-101-a2/nNGd68rLvMRhJTHq/f1` 的 `meta.bardActorId = 2`
/// 而这条 parse 的 573 条 cast 在 `v2-101-a10/nNGd68rLvMRhJTHq/f1`；`CgA7H8vnjzahWdPQ|10` 更极端：
/// 五份缓存的诗人是空号，只有 a947 那份对。所以定位器分三步：
///   1. 递归枚举数据根下所有 `<reportCode>/f&lt;fightId&gt;` 目录（不限层数），用 `meta.json` 对
///      code + fight 过滤；
///   2. **序列身份校验**：把该候选里 `meta.bardActorId` 的 `cast` 建成
///      <c>(floor((timestamp − startTime)/100), ability.guid)</c> 集合，数参考序列里 gcd/ogcd 行命中多少；
///      命中率 ≥ <see cref="IdentityHitRateThreshold"/> 才算"这份缓存就是这条 parse"；
///   3. 多个候选都过时按命中率降序、相对路径升序取第一个，并把用了哪份、命中率写进读数。
///
/// 三条跳过原因**分开写**（合并成一个数字就等于静默少算）：没有缓存 / 缓存里诗人没有 cast / 缓存对不上。
/// </summary>
internal static class BardReferenceKpiDatasetLocator
{
    /// <summary>身份校验的通过线：gcd / ogcd 行按 100 ms 桶命中的比例。</summary>
    internal const double IdentityHitRateThreshold = 0.99;

    /// <summary>定位的副产品：用的是哪份缓存、身份校验命中率。</summary>
    /// <param name="Dataset">已经读进内存的数据集。</param>
    /// <param name="Label">缓存相对数据根的路径（`&lt;set&gt;/&lt;code&gt;/f&lt;id&gt;`，不含绝对路径）。</param>
    /// <param name="HitRate">gcd / ogcd 行的命中率（0..1）。</param>
    /// <param name="Matched">命中的行数。</param>
    /// <param name="Expected">参与校验的行数。</param>
    /// <param name="BardActorId">被采信的诗人 actor id。</param>
    /// <param name="PickedFrom">这个 id 从哪来：`meta`（`meta.bardActorId`）或 `actors`（`actors.json` 的 Bard）。</param>
    internal sealed record Match(
        FflogsCachedDataset Dataset,
        string Label,
        double HitRate,
        int Matched,
        int Expected,
        int BardActorId,
        string PickedFrom);

    /// <summary>没有缓存（数据根下没有任何 meta 对得上的目录）。</summary>
    internal const string NoCacheReason = "no v2 cache under the data root";

    /// <summary>缓存对不上这条 parse 的动作序列。</summary>
    internal const string NoIdentityMatchReason = "no cached v2 dataset matches the reference sequence";

    /// <summary>
    /// 找这条 parse 的缓存。找不到时返回 null 并给出 <paramref name="skipReason"/>（不会抛出——
    /// 缺数据是这批数据的常态，命令要如实逐条报出来）。
    /// </summary>
    /// <param name="dataRoot">数据根（`--out`，已解析成绝对路径）。</param>
    /// <param name="sequence">榜上的那一行。</param>
    /// <param name="skipReason">跳过原因；找到时是 null。</param>
    public static Match? Locate(string dataRoot, FflogsReferenceSequence sequence, out string? skipReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentNullException.ThrowIfNull(sequence);

        var root = Path.GetFullPath(dataRoot);
        var candidates = CandidateDirectories(root);
        var metaMatches = 0;
        var anyBardCasts = false;
        Match? best = null;
        for (var index = 0; index < candidates.Count; index++)
        {
            var (directory, label) = candidates[index];
            if (!TryReadMeta(directory, out var meta))
                continue;
            if (!string.Equals(meta.ReportCode, sequence.ReportId, StringComparison.Ordinal)
                || meta.FightId != sequence.FightId)
            {
                continue;
            }

            metaMatches++;
            var code = Path.GetFileName(Path.GetDirectoryName(directory));
            if (string.IsNullOrEmpty(code))
                continue;
            var cacheRoot = Path.GetDirectoryName(Path.GetDirectoryName(directory));
            if (string.IsNullOrEmpty(cacheRoot))
                continue;
            var dataset = new FflogsRawCache(cacheRoot).Read(meta.ReportCode, meta.FightId);
            if (dataset is null)
                continue;

            // 诗人 actor **不止 meta 一个候选**：同一份报告里可能有两个诗人，`meta.bardActorId` 选错时
            // 另一个才是这条 parse（`reference` rank 18 的 meta 报 9，真正在打的是 actors 里的 241）。
            // 每个候选各做一次序列身份校验，取命中率最高的那个。
            var actorCandidates = BardActorCandidates(dataset);
            for (var actorIndex = 0; actorIndex < actorCandidates.Count; actorIndex++)
            {
                var (actorId, pickedFrom) = actorCandidates[actorIndex];
                var (expected, matched, bardCasts) = Identity(dataset, sequence, actorId);
                if (bardCasts == 0)
                    continue;
                anyBardCasts = true;
                var hitRate = expected == 0 ? 0d : matched / (double)expected;
                if (best is not null && !Beats(hitRate, label, best))
                    continue;
                // 采信这个 actor：把 meta 的诗人改成它，下游（轨迹 / buff / DoT / 停手）全部按它读。
                var chosen = dataset with { Meta = dataset.Meta with { BardActorId = actorId } };
                best = new Match(chosen, label, hitRate, matched, expected, actorId, pickedFrom);
            }
        }

        if (best is not null && best.HitRate >= IdentityHitRateThreshold)
        {
            skipReason = null;
            return best;
        }

        skipReason = metaMatches == 0
            ? NoCacheReason
            : !anyBardCasts && best is null
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"cached dataset has no cast events for bardActorId={EmptyBardActor(candidates, sequence)}")
                : NoIdentityMatchReason;
        return null;
    }

    // 候选诗人 actor：`meta.bardActorId` 优先（pickedFrom=meta），再补 `actors.json` 里所有 `subType == "Bard"`
    // 的 id（去重；顺序 = meta 在前、actors 按 id 升序，保证确定性）。
    private static List<(int ActorId, string PickedFrom)> BardActorCandidates(FflogsCachedDataset dataset)
    {
        var candidates = new List<(int ActorId, string PickedFrom)>(4);
        var metaBard = dataset.Meta.BardActorId;
        if (metaBard > 0)
            candidates.Add((metaBard, "meta"));

        var fromActors = new SortedSet<long>();
        foreach (var actor in dataset.Actors)
        {
            if (string.Equals(actor.SubType, "Bard", StringComparison.Ordinal) && actor.Id is > 0 and <= int.MaxValue)
                fromActors.Add(actor.Id);
        }

        foreach (var id in fromActors)
        {
            var value = (int)id;
            if (value == metaBard)
                continue;
            candidates.Add((value, "actors"));
        }

        return candidates;
    }

    // 没有采信任何诗人时的原因里那个 actor id：取 meta 的（与旧行为一致），meta 没有就取最小候选。
    private static int EmptyBardActor(List<(string Directory, string Label)> candidates, FflogsReferenceSequence sequence)
    {
        foreach (var candidate in candidates)
        {
            if (!TryReadMeta(candidate.Directory, out var meta))
                continue;
            if (string.Equals(meta.ReportCode, sequence.ReportId, StringComparison.Ordinal)
                && meta.FightId == sequence.FightId)
            {
                return meta.BardActorId;
            }
        }

        return 0;
    }

    // 候选：名字是 f<数字> 的目录，父目录名是报告 code。按相对路径 ordinal 排序——
    // 枚举顺序取决于文件系统，排序是对"两次跑同一份数据逐位相同"的必要条件。
    private static List<(string Directory, string Label)> CandidateDirectories(string root)
    {
        var candidates = new List<(string Directory, string Label)>();
        if (!Directory.Exists(root))
            return candidates;

        foreach (var directory in Directory.EnumerateDirectories(root, "f*", SearchOption.AllDirectories))
        {
            if (!IsFightDirectoryName(Path.GetFileName(directory)))
                continue;
            var code = Path.GetFileName(Path.GetDirectoryName(directory));
            if (string.IsNullOrEmpty(code) || !IsAlphanumeric(code))
                continue;
            var label = Path.GetRelativePath(root, directory).Replace('\\', '/');
            candidates.Add((directory, label));
        }

        candidates.Sort(static (left, right) => string.CompareOrdinal(left.Label, right.Label));
        return candidates;
    }

    private static bool TryReadMeta(string directory, out FflogsDatasetMeta meta)
    {
        meta = new FflogsDatasetMeta();
        var path = Path.Combine(directory, "meta.json");
        if (!File.Exists(path))
            return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<FflogsDatasetMeta>(File.ReadAllText(path), FflogsPayload.JsonOptions);
            if (parsed is null)
                return false;
            meta = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // 身份校验：参考序列里 gcd / ogcd 行有多少能在该候选的 cast 流里按 (100 ms 桶, guid) 找到。
    // `bard` 由调用方按候选 actor 传（不一定是 `meta.bardActorId`）。
    private static (int Expected, int Matched, int BardCasts) Identity(
        FflogsCachedDataset dataset,
        FflogsReferenceSequence sequence,
        int bard)
    {
        var meta = dataset.Meta;
        var keys = new HashSet<(long Bucket, long Guid)>();
        var bardCasts = 0;
        foreach (var item in dataset.Events)
        {
            if (!string.Equals(item.Type, FflogsEventType.Cast, StringComparison.Ordinal) || item.SourceId != bard)
                continue;
            if (item.Ability is not { } ability || ability.Guid <= 0)
                continue;
            bardCasts++;
            keys.Add((Bucket(item.RelativeMs(meta.StartTime)), ability.Guid));
        }

        var expected = 0;
        var matched = 0;
        foreach (var row in sequence.Actions)
        {
            if (!string.Equals(row.Kind, "gcd", StringComparison.Ordinal)
                && !string.Equals(row.Kind, "ogcd", StringComparison.Ordinal))
            {
                continue;
            }

            expected++;
            if (keys.Contains((Bucket(row.T), row.Id)))
                matched++;
        }

        return (expected, matched, bardCasts);
    }

    // 命中率降序；同率时相对路径升序（确定性）。
    private static bool Beats(double hitRate, string label, Match current) =>
        hitRate > current.HitRate
        || (hitRate.Equals(current.HitRate) && string.CompareOrdinal(label, current.Label) < 0);

    private static long Bucket(long atMs) => atMs >= 0 ? atMs / 100 : -(((-atMs) + 99) / 100);

    private static bool IsFightDirectoryName(string name)
    {
        if (name.Length < 2 || name[0] != 'f')
            return false;
        for (var index = 1; index < name.Length; index++)
        {
            if (!char.IsAsciiDigit(name[index]))
                return false;
        }

        return true;
    }

    private static bool IsAlphanumeric(string code)
    {
        for (var index = 0; index < code.Length; index++)
        {
            if (!char.IsAsciiLetterOrDigit(code[index]))
                return false;
        }

        return true;
    }
}
