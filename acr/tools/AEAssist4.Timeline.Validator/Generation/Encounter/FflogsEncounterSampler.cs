using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

/// <summary>FFLogs 多击杀时长采样选项。</summary>
public sealed record FflogsEncounterSampleRequest
{
    /// <summary>目标 Encounter ID（与 <see cref="ExplicitReports"/> 或 <see cref="CacheDir"/> 配合使用）。</summary>
    public int? EncounterId { get; init; }

    /// <summary>显式指定的报告列表（格式：<c>code:fightId</c>）。</summary>
    public IReadOnlyList<ReportFightRef> ExplicitReports { get; init; } = [];

    /// <summary>离线缓存目录；命中缓存时零网络确定性读取，在线抓取时同时写入该目录。</summary>
    public string? CacheDir { get; init; }

    /// <summary>每个击杀时长桶（Fast/Median/Slow）采样的战斗数量。</summary>
    public int SamplesPerBucket { get; init; } = 3;

    /// <summary>站点区域（国际服 / 国服）。</summary>
    public FflogsSiteRealm Realm { get; init; } = FflogsSiteRealm.Global;

    /// <summary>OAuth Client ID（缺省时读取环境变量 <c>FFLOGS_CLIENT_ID</c>）。</summary>
    public string? ClientId { get; init; }

    /// <summary>OAuth Client Secret（缺省时读取环境变量 <c>FFLOGS_CLIENT_SECRET</c>）。</summary>
    public string? ClientSecret { get; init; }

    /// <summary>可选凭据 JSON 文件路径（包含 <c>clientId</c> 与 <c>clientSecret</c>）。</summary>
    public string? CredentialsPath { get; init; }

    /// <summary>可选用户配置文件路径（缺省时读取 <see cref="TimelineCliConfig.GetDefaultConfigPath"/>，便于测试隔离）。</summary>
    public string? CliConfigPath { get; init; }

    /// <summary>单场战斗最大翻页请求预算。</summary>
    public int MaxRequestsPerFight { get; init; } = 120;
}

/// <summary>
/// FFLogs 多日志采样器：
/// <list type="bullet">
/// <item>支持确定性离线 <c>--cache-dir</c> 直接读取本地缓存战斗包；</item>
/// <item>支持 <c>--reports=code:fight,...</c> 显式抓取；</item>
/// <item>支持 <c>worldData.encounter(id: $encounterId).fightRankings</c> 按 P5–P15 / P40–P60 / P85–P95 分桶采样；</item>
/// <item>抓取敌方事件（<c>hostilityType: Enemies</c>）与玩家承伤（<c>includeResources: true</c> 读取 Boss 血量）。</item>
/// </list>
/// </summary>
public sealed class FflogsEncounterSampler
{
    private const string TokenUrl = "https://www.fflogs.com/oauth/token";
    private const long ChunkMs = 120_000;

    private static readonly HashSet<string> RetainedEnemyEventTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "begincast",
        "cast",
        "applybuff",
        "removebuff",
        "targetabilityupdate",
        "death",
    };

    private static readonly HashSet<string> RetainedFriendlyDamageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "damage",
        "calculateddamage",
        "applydebuff",
        "death",
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient _http;
    private string? _cachedToken;
    private DateTimeOffset _tokenExpiresAt;

    /// <summary>构造默认 HttpClient 的采样器。</summary>
    public FflogsEncounterSampler()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }

    /// <summary>构造注入自定义 <see cref="HttpMessageHandler"/> 的采样器（供离线测试注入）。</summary>
    public FflogsEncounterSampler(HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _http = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(60) };
    }

    /// <summary>解析 <c>code:fight</c> 或完整 FFLogs 报告 URL 逗号分隔字符串（同时支持混写）。</summary>
    public static IReadOnlyList<ReportFightRef> ParseReportRefs(string raw) =>
        ParseReportRefsWithRealm(raw).Refs;

    /// <summary>
    /// 解析 <c>code:fight</c> 或完整 FFLogs 报告 URL 逗号分隔字符串，并根据 URL 主机名推断站点区服（<c>cn.</c> → Cn，其他站点 → Global，混用或无 URL → null）。
    /// </summary>
    public static (IReadOnlyList<ReportFightRef> Refs, FflogsSiteRealm? InferredRealm) ParseReportRefsWithRealm(string raw)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raw);
        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var refs = new List<ReportFightRef>(parts.Length);
        var hasCnHost = false;
        var hasGlobalHost = false;

        foreach (var part in parts)
        {
            if (Uri.TryCreate(part, UriKind.Absolute, out var uri)
                && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var reportsIdx = Array.FindIndex(segments, static s => string.Equals(s, "reports", StringComparison.OrdinalIgnoreCase));
                if (reportsIdx < 0 || reportsIdx + 1 >= segments.Length || string.IsNullOrWhiteSpace(segments[reportsIdx + 1]))
                    throw new FormatException($"Invalid FFLogs report URL '{part}': missing '/reports/<code>' segment.");

                var code = Uri.UnescapeDataString(segments[reportsIdx + 1]).Trim();
                if (!TryExtractFightId(uri.Query, out var fightId) && !TryExtractFightId(uri.Fragment, out fightId))
                {
                    throw new FormatException(
                        $"Invalid FFLogs report URL '{part}': missing numeric 'fight=<id>' in query or hash fragment (specify '?fight=<id>' / '#fight=<id>' or 'code:fightId').");
                }

                if (uri.Host.StartsWith("cn.", StringComparison.OrdinalIgnoreCase))
                    hasCnHost = true;
                else if (!string.IsNullOrWhiteSpace(uri.Host))
                    hasGlobalHost = true;

                refs.Add(new ReportFightRef(code, fightId));
                continue;
            }

            var colon = part.IndexOf(':');
            if (colon <= 0 || colon == part.Length - 1)
                throw new FormatException($"Invalid report reference '{part}'; expected 'code:fightId' or an FFLogs report URL.");
            var refCode = part[..colon].Trim();
            if (!int.TryParse(part[(colon + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var refFightId) || refFightId <= 0)
                throw new FormatException($"Invalid fightId in report reference '{part}'.");
            refs.Add(new ReportFightRef(refCode, refFightId));
        }

        FflogsSiteRealm? inferredRealm = (hasCnHost, hasGlobalHost) switch
        {
            (true, false) => FflogsSiteRealm.Cn,
            (false, true) => FflogsSiteRealm.Global,
            _ => null,
        };

        return (refs, inferredRealm);
    }

    private static bool TryExtractFightId(string queryOrFragment, out int fightId)
    {
        fightId = 0;
        if (string.IsNullOrWhiteSpace(queryOrFragment))
            return false;

        var trimmed = queryOrFragment.TrimStart('?', '#');
        if (string.IsNullOrEmpty(trimmed))
            return false;

        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0)
                continue;

            var key = pair[..eq].Trim();
            if (!string.Equals(key, "fight", StringComparison.OrdinalIgnoreCase))
                continue;

            var val = Uri.UnescapeDataString(pair[(eq + 1)..]).Trim();
            if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
            {
                fightId = parsed;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 按 P5–P15（Fast）、P40–P60（Median）、P85–P95（Slow）从排行榜行中选择代表性战斗。
    /// </summary>
    public static IReadOnlyList<ReportFightRef> BucketRankingRows(
        IReadOnlyList<(string ReportCode, int FightId, long DurationMs)> rankings,
        int samplesPerBucket)
    {
        if (rankings.Count == 0 || samplesPerBucket <= 0)
            return [];

        var sorted = rankings
            .Where(static r => !string.IsNullOrWhiteSpace(r.ReportCode) && r.FightId > 0 && r.DurationMs > 0)
            .OrderBy(static r => r.DurationMs)
            .ThenBy(static r => r.ReportCode, StringComparer.Ordinal)
            .ThenBy(static r => r.FightId)
            .ToArray();

        if (sorted.Length == 0)
            return [];

        var selected = new List<ReportFightRef>();
        var seen = new HashSet<(string, int)>();

        PickFromPercentiles(sorted, 0.05, 0.15, KillTimeBucket.Fast, samplesPerBucket, selected, seen);
        PickFromPercentiles(sorted, 0.40, 0.60, KillTimeBucket.Median, samplesPerBucket, selected, seen);
        PickFromPercentiles(sorted, 0.85, 0.95, KillTimeBucket.Slow, samplesPerBucket, selected, seen);

        return selected;
    }

    /// <summary>采样并加载所有目标战斗日志（优先使用离线缓存）。</summary>
    public async Task<IReadOnlyList<FflogsCachedFightBundle>> SampleAsync(
        FflogsEncounterSampleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var cacheDir = string.IsNullOrWhiteSpace(request.CacheDir) ? null : Path.GetFullPath(request.CacheDir);

        // 若未指定显式报告且未请求在线 encounter 抓取，或者缓存目录已存在确定性样本且无显式在线凭据需求：
        if (request.ExplicitReports.Count == 0 && request.EncounterId is null)
        {
            if (cacheDir is null)
                throw new ArgumentException("Either --encounter, --reports, or --cache-dir must be provided.");
            return LoadAllFromCache(cacheDir);
        }

        // 若提供了 cacheDir 且其中已有对应缓存（或纯离线模式未配置凭据）：优先命中离线缓存。
        if (cacheDir is not null && Directory.Exists(cacheDir))
        {
            var cached = LoadAllFromCache(cacheDir);
            if (request.ExplicitReports.Count > 0)
            {
                var byKey = cached.ToDictionary(static b => (b.ReportCode, b.FightId));
                var allCached = request.ExplicitReports.All(r => byKey.ContainsKey((r.ReportCode, r.FightId)));
                if (allCached)
                {
                    return request.ExplicitReports
                        .Select(r => byKey[(r.ReportCode, r.FightId)])
                        .ToArray();
                }
            }
            else if (request.EncounterId is { } encId && cached.Count > 0 && !HasCredentials(request))
            {
                var matching = cached.Where(c => c.EncounterId == 0 || c.EncounterId == encId).ToArray();
                return matching.Length > 0 ? matching : cached;
            }
        }

        var (clientId, clientSecret) = ResolveCredentials(request);
        var refs = request.ExplicitReports.Count > 0
            ? request.ExplicitReports
            : await FetchBucketedRankingsAsync(request.EncounterId!.Value, request.SamplesPerBucket, request.Realm, clientId, clientSecret, cancellationToken);

        if (refs.Count == 0)
            throw new InvalidOperationException("No fights matched the given encounter or report references.");

        var results = new List<FflogsCachedFightBundle>(refs.Count);
        foreach (var item in refs)
        {
            if (cacheDir is not null)
            {
                var cacheFile = GetCacheFilePath(cacheDir, item.ReportCode, item.FightId);
                if (File.Exists(cacheFile))
                {
                    var loaded = ReadCacheFile(cacheFile);
                    results.Add(loaded);
                    continue;
                }
            }

            var fetched = await FetchFightBundleAsync(
                item,
                request.EncounterId,
                request.Realm,
                clientId,
                clientSecret,
                request.MaxRequestsPerFight,
                cancellationToken);

            if (cacheDir is not null)
            {
                Directory.CreateDirectory(cacheDir);
                var cacheFile = GetCacheFilePath(cacheDir, item.ReportCode, item.FightId);
                File.WriteAllText(cacheFile, JsonSerializer.Serialize(fetched, JsonOptions));
            }

            results.Add(fetched);
        }

        return results;
    }

    /// <summary>确定性读取缓存目录中全部战斗样本。</summary>
    public static IReadOnlyList<FflogsCachedFightBundle> LoadAllFromCache(string cacheDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDir);
        if (!Directory.Exists(cacheDir))
            throw new DirectoryNotFoundException($"FFLogs cache directory not found: {cacheDir}");

        var files = Directory.GetFiles(cacheDir, "*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.Ordinal);

        var bundles = new List<FflogsCachedFightBundle>(files.Length);
        foreach (var file in files)
            bundles.Add(ReadCacheFile(file));

        bundles.Sort(static (left, right) =>
        {
            var cmp = left.DurationMs.CompareTo(right.DurationMs);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(left.ReportCode, right.ReportCode);
            return cmp != 0 ? cmp : left.FightId.CompareTo(right.FightId);
        });

        return bundles;
    }

    private static FflogsCachedFightBundle ReadCacheFile(string filePath)
    {
        var json = File.ReadAllText(filePath);
        var bundle = JsonSerializer.Deserialize<FflogsCachedFightBundle>(json, JsonOptions)
            ?? throw new FormatException($"Empty or invalid fight cache JSON: {filePath}");
        return bundle;
    }

    private static string GetCacheFilePath(string cacheDir, string reportCode, int fightId) =>
        Path.Combine(cacheDir, $"{reportCode}_{fightId}.json");

    private static void PickFromPercentiles(
        (string ReportCode, int FightId, long DurationMs)[] sorted,
        double startPct,
        double endPct,
        KillTimeBucket bucket,
        int count,
        List<ReportFightRef> output,
        HashSet<(string, int)> seen)
    {
        var lo = Math.Clamp((int)Math.Floor(startPct * (sorted.Length - 1)), 0, sorted.Length - 1);
        var hi = Math.Clamp((int)Math.Ceiling(endPct * (sorted.Length - 1)), lo, sorted.Length - 1);

        var sliceLength = hi - lo + 1;
        var take = Math.Min(count, sliceLength);
        for (var i = 0; i < take; i++)
        {
            var idx = take == 1
                ? lo + sliceLength / 2
                : lo + (int)Math.Round(i * (sliceLength - 1) / (double)(take - 1));
            var entry = sorted[idx];
            if (seen.Add((entry.ReportCode, entry.FightId)))
                output.Add(new ReportFightRef(entry.ReportCode, entry.FightId, bucket));
        }
    }

    private async Task<IReadOnlyList<ReportFightRef>> FetchBucketedRankingsAsync(
        int encounterId,
        int samplesPerBucket,
        FflogsSiteRealm realm,
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken)
    {
        const string query = """
            query EncounterRankings($encounterId: Int!, $page: Int!) {
              worldData {
                encounter(id: $encounterId) {
                  id
                  name
                  fightRankings(metric: speed, page: $page)
                }
              }
            }
            """;

        var rows = new List<(string ReportCode, int FightId, long DurationMs)>();
        for (var page = 1; page <= 2; page++)
        {
            var variables = new Dictionary<string, object?>
            {
                ["encounterId"] = encounterId,
                ["page"] = page,
            };
            var data = await QueryGraphQlAsync(query, variables, realm, clientId, clientSecret, cancellationToken);
            if (!data.TryGetProperty("worldData", out var worldData)
                || !worldData.TryGetProperty("encounter", out var encounter)
                || !encounter.TryGetProperty("fightRankings", out var rankings))
            {
                break;
            }

            if (rankings.ValueKind == JsonValueKind.Object && rankings.TryGetProperty("rankings", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (!item.TryGetProperty("duration", out var durEl) || !durEl.TryGetInt64(out var durationMs) || durationMs <= 0)
                        continue;
                    if (!item.TryGetProperty("report", out var repEl) || repEl.ValueKind != JsonValueKind.Object)
                        continue;
                    var code = repEl.TryGetProperty("code", out var codeEl) ? codeEl.GetString() : null;
                    var fightId = repEl.TryGetProperty("fightID", out var fEl) && fEl.TryGetInt32(out var f) ? f : 0;
                    if (!string.IsNullOrWhiteSpace(code) && fightId > 0)
                        rows.Add((code, fightId, durationMs));
                }
            }
        }

        return BucketRankingRows(rows, samplesPerBucket);
    }

    private async Task<FflogsCachedFightBundle> FetchFightBundleAsync(
        ReportFightRef target,
        int? encounterIdHint,
        FflogsSiteRealm realm,
        string clientId,
        string clientSecret,
        int maxRequests,
        CancellationToken cancellationToken)
    {
        const string reportMetaQuery = """
            query ReportMeta($code: String!) {
              reportData {
                report(code: $code) {
                  zone { id }
                  fights {
                    id
                    encounterID
                    name
                    startTime
                    endTime
                    kill
                  }
                  masterData {
                    actors {
                      id
                      gameID
                      name
                      type
                      subType
                    }
                  }
                }
              }
            }
            """;

        var metaData = await QueryGraphQlAsync(
            reportMetaQuery,
            new Dictionary<string, object?> { ["code"] = target.ReportCode },
            realm,
            clientId,
            clientSecret,
            cancellationToken);

        var report = metaData.GetProperty("reportData").GetProperty("report");
        int? zoneId = report.TryGetProperty("zone", out var zEl) && zEl.ValueKind == JsonValueKind.Object && zEl.TryGetProperty("id", out var zidEl) && zidEl.TryGetInt32(out var zid)
            ? zid
            : null;

        long startTime = 0;
        long endTime = 0;
        int encounterId = encounterIdHint ?? 0;
        string? encounterName = null;
        var kill = true;
        var foundFight = false;

        foreach (var fightEl in report.GetProperty("fights").EnumerateArray())
        {
            if (fightEl.GetProperty("id").GetInt32() != target.FightId)
                continue;

            foundFight = true;
            startTime = fightEl.GetProperty("startTime").GetInt64();
            endTime = fightEl.GetProperty("endTime").GetInt64();
            if (fightEl.TryGetProperty("encounterID", out var eidEl) && eidEl.TryGetInt32(out var eid))
                encounterId = eid;
            if (fightEl.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                encounterName = nameEl.GetString();
            if (fightEl.TryGetProperty("kill", out var killEl) && killEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                kill = killEl.GetBoolean();
            break;
        }

        if (!foundFight)
            throw new InvalidOperationException($"Fight {target.FightId} was not found in report '{target.ReportCode}'.");

        var actors = new List<FflogsEncounterActor>();
        if (report.TryGetProperty("masterData", out var master)
            && master.TryGetProperty("actors", out var actorsEl)
            && actorsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var actorEl in actorsEl.EnumerateArray())
            {
                actors.Add(new FflogsEncounterActor(
                    actorEl.GetProperty("id").GetInt64(),
                    actorEl.TryGetProperty("gameID", out var gid) && gid.TryGetInt64(out var g) ? g : 0L,
                    actorEl.TryGetProperty("name", out var nEl) ? nEl.GetString() : null,
                    actorEl.TryGetProperty("type", out var tEl) ? tEl.GetString() : null,
                    actorEl.TryGetProperty("subType", out var sEl) ? sEl.GetString() : null));
            }
        }

        var events = new List<FflogsEncounterEvent>();
        var requests = 0;

        // 1. 敌方事件流：begincast, cast, applybuff, targetabilityupdate, death
        requests += await FetchEventStreamAsync(
            target.ReportCode, target.FightId, startTime, endTime,
            hostilityType: "Enemies", dataType: "All",
            RetainedEnemyEventTypes, events, maxRequests - requests, realm, clientId, clientSecret, cancellationToken);

        // 2. 友方承伤流：damage / calculateddamage（includeResources: true 含 Boss 当前/最大血量）
        await FetchEventStreamAsync(
            target.ReportCode, target.FightId, startTime, endTime,
            hostilityType: "Friendlies", dataType: "DamageTaken",
            RetainedFriendlyDamageTypes, events, maxRequests - requests, realm, clientId, clientSecret, cancellationToken);

        events.Sort(static (left, right) => left.Timestamp.CompareTo(right.Timestamp));

        return new FflogsCachedFightBundle
        {
            ReportCode = target.ReportCode,
            FightId = target.FightId,
            EncounterId = encounterId,
            EncounterName = encounterName,
            ZoneId = zoneId,
            StartTime = startTime,
            EndTime = endTime,
            Kill = kill,
            Bucket = target.BucketHint?.ToString(),
            Actors = actors,
            Events = events,
        };
    }

    private async Task<int> FetchEventStreamAsync(
        string reportCode,
        int fightId,
        long startTime,
        long endTime,
        string hostilityType,
        string dataType,
        HashSet<string> allowedTypes,
        List<FflogsEncounterEvent> target,
        int remainingBudget,
        FflogsSiteRealm realm,
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken)
    {
        var usedRequests = 0;
        var seen = new HashSet<(long, string, long, uint, long)>();

        for (var chunkStart = startTime; chunkStart < endTime; chunkStart += ChunkMs)
        {
            var chunkEnd = Math.Min(chunkStart + ChunkMs, endTime);
            long? cursor = chunkStart;
            while (cursor is { } from && from < chunkEnd)
            {
                if (usedRequests >= remainingBudget)
                    throw new InvalidOperationException($"FFLogs event fetch exceeded maxRequests budget.");

                var query = $$"""
                    query FightEvents($code: String!) {
                      reportData {
                        report(code: $code) {
                          events(
                            fightIDs: [{{fightId.ToString(CultureInfo.InvariantCulture)}}],
                            startTime: {{from.ToString(CultureInfo.InvariantCulture)}},
                            endTime: {{chunkEnd.ToString(CultureInfo.InvariantCulture)}},
                            hostilityType: {{hostilityType}},
                            dataType: {{dataType}},
                            limit: 10000,
                            includeResources: true,
                            useAbilityIDs: false
                          ) {
                            data
                            nextPageTimestamp
                          }
                        }
                      }
                    }
                    """;

                var data = await QueryGraphQlAsync(
                    query,
                    new Dictionary<string, object?> { ["code"] = reportCode },
                    realm,
                    clientId,
                    clientSecret,
                    cancellationToken);
                usedRequests++;

                var eventsObj = data.GetProperty("reportData").GetProperty("report").GetProperty("events");
                if (eventsObj.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        var ev = JsonSerializer.Deserialize<FflogsEncounterEvent>(el.GetRawText(), JsonOptions);
                        if (ev is null || !allowedTypes.Contains(ev.Type))
                            continue;
                        var key = (ev.Timestamp, ev.Type, ev.SourceId ?? 0, ev.ResolvedAbilityId, ev.PacketId ?? 0);
                        if (seen.Add(key))
                            target.Add(ev);
                    }
                }

                cursor = eventsObj.TryGetProperty("nextPageTimestamp", out var nextEl)
                    && nextEl.ValueKind == JsonValueKind.Number
                    && nextEl.TryGetDouble(out var nextVal)
                        ? (long)nextVal
                        : null;
            }
        }

        return usedRequests;
    }

    private async Task<JsonElement> QueryGraphQlAsync(
        string query,
        IReadOnlyDictionary<string, object?> variables,
        FflogsSiteRealm realm,
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(clientId, clientSecret, cancellationToken);
        var endpoint = realm == FflogsSiteRealm.Cn
            ? "https://cn.fflogs.com/api/v2/client"
            : "https://www.fflogs.com/api/v2/client";

        var payload = JsonSerializer.Serialize(new { query, variables });
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await _http.SendAsync(message, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"FFLogs GraphQL failed ({(int)response.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0)
            throw new InvalidOperationException($"FFLogs GraphQL returned errors: {errors.GetRawText()}");
        return doc.RootElement.GetProperty("data").Clone();
    }

    private async Task<string> GetTokenAsync(string clientId, string clientSecret, CancellationToken cancellationToken)
    {
        if (_cachedToken is not null && DateTimeOffset.UtcNow < _tokenExpiresAt)
            return _cachedToken;

        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}"));
        using var message = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
        {
            Content = new StringContent("grant_type=client_credentials", Encoding.UTF8, "application/x-www-form-urlencoded"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);

        using var response = await _http.SendAsync(message, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"FFLogs OAuth token request failed ({(int)response.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var accessToken = doc.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("FFLogs token response missing access_token.");
        var expiresIn = doc.RootElement.TryGetProperty("expires_in", out var expEl) && expEl.TryGetInt64(out var exp)
            ? exp
            : 3600L;

        _cachedToken = accessToken;
        _tokenExpiresAt = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(Math.Max(1, expiresIn - 60));
        return accessToken;
    }

    private static bool HasCredentials(FflogsEncounterSampleRequest request)
    {
        try
        {
            var (id, secret) = TimelineCliConfig.ResolveCredentials(
                request.ClientId,
                request.ClientSecret,
                request.CredentialsPath,
                request.CliConfigPath);
            return !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(secret);
        }
        catch (Exception ex) when (ex is FileNotFoundException or FormatException or JsonException or IOException)
        {
            return false;
        }
    }

    private static (string ClientId, string ClientSecret) ResolveCredentials(FflogsEncounterSampleRequest request)
    {
        var (id, secret) = TimelineCliConfig.ResolveCredentials(
            request.ClientId,
            request.ClientSecret,
            request.CredentialsPath,
            request.CliConfigPath);
        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(secret))
            return (id, secret);

        throw new InvalidOperationException(
            "FFLogs credentials are required for online queries. Run 'init --client-id <id> --client-secret <secret>', set FFLOGS_CLIENT_ID/FFLOGS_CLIENT_SECRET, pass --credentials, or use offline --cache-dir.");
    }
}
