using System.Globalization;
using System.Text.Json;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `fflogs-v2-*` 两条命令的参数面与打印。不经过 `CliOptions`：那套参数是"跑一场战斗"的，
/// 而这里连世界都不建。放在 `CliOptions.Parse` 之前分发，既有子命令一个字节都不动。
///
/// 三个约定：
///  * 缓存命中就一个请求都不发（`--refresh` 才重下）——配额是点数制；
///  * 缺凭据时打"从哪拿、设哪个环境变量、或用哪个文件"，退出码 2，不搬栈；
///  * 服务 503 时退出码 1 并直说维护中（整站 503 是常态，不是偶发）。
/// </summary>
public static class FflogsV2Command
{
    /// <summary>诗人的 `classJob` id（`--actor` 缺省时用它从 actor 表里认人）。</summary>
    private const int BardJobId = 23;

    private const int DefaultMaxRequests = 400;

    private static readonly string[] Modes = ["fflogs-v2-fetch", "fflogs-v2-probe", "fflogs-v2-import", "fflogs-v2-script", "fflogs-v2-schedule"];

    /// <summary>是否是本命令的子命令。</summary>
    public static bool Handles(string mode)
    {
        for (var index = 0; index < Modes.Length; index++)
        {
            if (string.Equals(Modes[index], mode, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>入口。</summary>
    public static int Run(string mode, string[] args)
    {
        try
        {
            return RunCore(mode, args);
        }
        catch (FflogsCredentialsException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
        catch (FflogsServiceUnavailableException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (Exception exception) when (exception is FflogsRequestException or FflogsQueryException or InvalidDataException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static int RunCore(string mode, string[] args)
    {
        var options = Options.Parse(args);
        if (options.Help)
        {
            WriteUsage();
            return 0;
        }

        if (options.DryRun)
        {
            // 只打"将要发什么"：没有凭据也能确认查询串与窗口切法。
            Console.WriteLine("fflogs-v2 dry run, nothing will be sent.");
            Console.WriteLine(FflogsQueries.Fights);
            Console.WriteLine(FflogsQueries.Actors);
            Console.WriteLine(FflogsQueries.Events(options.Fight <= 0 ? 1 : options.Fight, 0, 120_000));
            return 0;
        }

        if (mode == "fflogs-v2-schedule")
        {
            if (string.IsNullOrWhiteSpace(options.ScheduleId))
                throw new ArgumentException("fflogs-v2-schedule needs --id=<kebab-case-id>.");
            if (options.Fight <= 0)
                throw new ArgumentException("fflogs-v2-schedule needs --fight=<id> of one cached fight.");
            if (options.GapThresholdMs <= 0)
                throw new ArgumentException("--gap-ms must be positive.");
        }

        var endpoint = FflogsEndpoint.ForRealm(options.Realm);
        if (options.TokenUrl is { Length: > 0 } tokenUrl)
            endpoint = endpoint with { Token = new Uri(tokenUrl) };

        var outRoot = options.OutRoot ?? Path.Combine(RepositoryRoot.Find(), "artifacts", "fflogs", "v2");
        var cache = new FflogsRawCache(outRoot);

        // 先读缓存，再问凭据。 反过来会让"整份数据已在磁盘上"也必须先有一对可用的
        // client id/secret 才能读——离线复核（重新分类、重算脚本、校对读数）就全部做不了，
        // 而这正是这条通道最常见的用法。与本类头部第三条约定一致：缓存命中一个请求都不发。
        //
        // `--fight` 缺省时缓存目录是 `f0`，永远读不到；那种调用本来就只能下载。
        var cached = options.Refresh ? null : cache.Read(options.ReportCode, options.Fight <= 0 ? 0 : options.Fight);
        FflogsCachedDataset dataset;
        if (cached is not null)
        {
            dataset = cached;
        }
        else
        {
            var credentials = FflogsCredentials.Load(options.CredentialsPath);
            using var transport = new HttpClientTransport();
            var tokens = new FflogsTokenProvider(
                endpoint,
                credentials,
                Path.Combine(outRoot, ".token.json"),
                transport,
                static () => DateTimeOffset.UtcNow);
            var client = new FflogsGraphQlClient(endpoint, transport, tokens);
            dataset = Download(client, cache, options, CancellationToken.None);
        }

        Console.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "{0} report={1} fight={2} realm={3} events={4:N0} duration={5:N0}ms cached={6}",
            mode,
            dataset.Meta.ReportCode,
            dataset.Meta.FightId,
            dataset.Meta.Realm,
            dataset.Events.Count,
            dataset.Meta.DurationMs,
            cached is not null ? "yes" : "no"));

        if (mode == "fflogs-v2-fetch")
        {
            Console.WriteLine("  " + Path.Combine(
                cache.Root, dataset.Meta.ReportCode, "f" + dataset.Meta.FightId.ToString(CultureInfo.InvariantCulture)));
            return 0;
        }

        if (mode == "fflogs-v2-schedule")
            return WriteSchedule(dataset, options);

        if (mode != "fflogs-v2-probe")
        {
            // import / script：同一条读法，只差要不要把行落盘。
            var import = FflogsV2Importer.Import(dataset);
            Console.WriteLine(import.Describe());
            foreach (var reading in import.Readings)
                Console.WriteLine("  " + reading.Describe());

            var script = FflogsV2ProcScript.Derive(import);
            Console.WriteLine("  " + script.Describe());
            if (mode == "fflogs-v2-script")
            {
                if (options.ScriptOutDir is { Length: > 0 } scriptDir)
                {
                    var name = ProcScriptFile.FileNameFor(dataset.Meta.ReportCode, dataset.Meta.FightId);
                    var scriptPath = Path.GetFullPath(Path.Combine(scriptDir, name));
                    ProcScriptFile.Write(scriptPath, script.Script);
                    Console.WriteLine("wrote " + scriptPath);
                }
                return 0;
            }

            var outDir = options.OutDir ?? Path.Combine(RepositoryRoot.Find(), "artifacts", "fflogs", "reference-v2");
            var path = Path.GetFullPath(Path.Combine(outDir, FflogsSequenceImporter.SequencesFileName));
            FflogsSequenceImporter.WriteJsonl(path, [import.Sequence]);
            Console.WriteLine("wrote " + path);
            return 0;
        }

        var report = FflogsProbe.Analyze(dataset, dataset.Meta.BardActorId);
        foreach (var line in FflogsProbe.Describe(report))
            Console.WriteLine(line);

        var probePath = Path.Combine(
            cache.DirectoryFor(dataset.Meta.ReportCode, dataset.Meta.FightId), "probe.json");
        File.WriteAllText(probePath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("wrote " + probePath);
        return 0;
    }

    private static int WriteSchedule(FflogsCachedDataset dataset, Options options)
    {
        var outPath = options.ScheduleOut
                      ?? Path.Combine(RepositoryRoot.Find(), FflogsV2ScheduleDraft.DefaultOutDir, options.ScheduleId + ".json");
        var file = FflogsV2ScheduleDraft.Generate(dataset, new FflogsV2ScheduleDraft.Options(
            options.ScheduleId!, outPath, options.Title, options.Encounter, options.Zone, options.Patch,
            options.LengthMs, options.GapThresholdMs));
        Console.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "fflogs-v2-schedule: id={0} lengthMs={1} segments={2} evidence={3} unresolved={4} -> {5}",
            file.Id, file.LengthMs, file.Schedule.Segments.Count, file.Evidence.Count, file.Unresolved.Count, outPath));
        return 0;
    }

    private static FflogsCachedDataset Download(
        FflogsGraphQlClient client,
        FflogsRawCache cache,
        Options options,
        CancellationToken cancellationToken)
    {
        var fights = QueryFights(client, options.ReportCode, cancellationToken);
        var fight = options.Fight <= 0
            ? fights[^1]
            : fights.Find(item => item.Id == options.Fight)
              ?? throw new ArgumentException(
                  $"fight id {options.Fight} is not in report {options.ReportCode} (available: " +
                  string.Join(", ", fights.ConvertAll(static item => item.Id)) + ").");

        var actors = QueryActors(client, options.ReportCode, cancellationToken);
        var bardActorId = ResolveBardActor(actors, options.ActorId);

        Console.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "  fight {0} \"{1}\" {2:N0}ms kill={3}",
            fight.Id, fight.Name ?? "(unnamed)", fight.DurationMs, fight.Kill?.ToString() ?? "?"));

        var fetched = new FflogsEventFetcher(client)
            .FetchAsync(options.ReportCode, fight.Id, fight.StartTime, fight.EndTime, options.MaxRequests, cancellationToken)
            .GetAwaiter()
            .GetResult();

        var meta = new FflogsDatasetMeta
        {
            ReportCode = options.ReportCode,
            FightId = fight.Id,
            Realm = options.Realm == FflogsRealm.Cn ? "cn" : "global",
            FightName = fight.Name,
            StartTime = fight.StartTime,
            EndTime = fight.EndTime,
            DurationMs = fight.DurationMs,
            BardActorId = bardActorId,
            Kill = fight.Kill,
            FetchedAtUtc = DateTimeOffset.UtcNow,
            EventCount = fetched.Events.Count,
            // `fetched.Requests` 只数 `FetchAsync` 的事件页；这份报告的 GraphQL 总账还要加上
            // `QueryFights` 与 `QueryActors` 各一次（token 请求不算报告调用）。`--max-requests` 仍是
            // 事件页预算，所以总数可以比它多 2。
            Requests = fetched.Requests + 2
        };

        var dataset = new FflogsCachedDataset(meta, actors, fetched.Events);
        cache.Write(dataset);
        return dataset;
    }

    private static List<FflogsFight> QueryFights(
        FflogsGraphQlClient client,
        string reportCode,
        CancellationToken cancellationToken)
    {
        var data = client
            .QueryAsync(FflogsQueries.Fights, new Dictionary<string, object?> { ["code"] = reportCode }, cancellationToken)
            .GetAwaiter()
            .GetResult();

        var report = FflogsPayload.Report(data);
        if (!report.TryGetProperty("fights", out var fights) || fights.ValueKind != JsonValueKind.Array)
            throw new FflogsQueryException("FFLogs response has no fights element.");

        var list = new List<FflogsFight>();
        foreach (var element in fights.EnumerateArray())
            list.Add(FflogsPayload.Deserialize<FflogsFight>(element));

        return list.Count > 0
            ? list
            : throw new FflogsQueryException($"Report {reportCode} has no fights.");
    }

    private static List<FflogsActor> QueryActors(
        FflogsGraphQlClient client,
        string reportCode,
        CancellationToken cancellationToken)
    {
        var data = client
            .QueryAsync(FflogsQueries.Actors, new Dictionary<string, object?> { ["code"] = reportCode }, cancellationToken)
            .GetAwaiter()
            .GetResult();

        var report = FflogsPayload.Report(data);
        if (!report.TryGetProperty("masterData", out var masterData)
            || masterData.ValueKind != JsonValueKind.Object
            || !masterData.TryGetProperty("actors", out var actors)
            || actors.ValueKind != JsonValueKind.Array)
        {
            throw new FflogsQueryException("FFLogs response has no masterData.actors element.");
        }

        var list = new List<FflogsActor>();
        foreach (var element in actors.EnumerateArray())
            list.Add(FflogsPayload.Deserialize<FflogsActor>(element));

        return list;
    }

    // `--actor` 给了就认它（哪怕 gameID 认不出职业：备用 actor id 是合法输入）；
    // 没给就按 classJob=23 找，找到 0 个或 2 个都把候选人列出来——猜一个会静默分析错人。
    private static int ResolveBardActor(List<FflogsActor> actors, int? requested)
    {
        if (requested is { } explicitId)
        {
            return actors.Exists(item => item.Id == explicitId)
                ? explicitId
                : throw new ArgumentException($"actor id {explicitId} is not in this report.");
        }

        var players = actors.FindAll(static item => string.Equals(item.SubType, "Player", StringComparison.Ordinal));
        var candidates = players.FindAll(item => item.GameId == BardJobId);
        if (candidates.Count == 1)
            return (int)candidates[0].Id;

        var listing = new List<string>();
        foreach (var player in players)
            listing.Add($"{player.Id}:{player.Name ?? "?"}(job={player.GameId})");

        throw new ArgumentException(
            $"Cannot pick the bard actor automatically ({candidates.Count} match job {BardJobId}). " +
            "Pass --actor=<id>. Players: " + string.Join(", ", listing));
    }

    private static void WriteUsage()
    {
        Console.WriteLine("""
            fflogs-v2-fetch / -probe / -import / -script / -schedule — FFLogs v2 (OAuth + GraphQL) channel.

            Required:
              --report=<code>          report code from the FFLogs URL (/reports/<code>)
              --fight=<id>             fight id (required by -schedule)
            Optional:
              --actor=<id>             bard actor id; default = the single player with job 23
              --realm=cn|global        which site holds the report; default cn
              --out=<dir>              cache root; default artifacts/fflogs/v2
              --out-dir=<dir>          import output directory; default artifacts/fflogs/reference-v2
              --script-out=<dir>       proc-script directory (-script); writes <report>-f<fight>.json per parse
              --id=<kebab-id>          schedule id (-schedule)
              --schedule-out=<path>    schedule draft path; default artifacts/fflogs/schedules/<id>.json
              --title=<text>           schedule title
              --encounter=<id>         FFLogs encounter id
              --zone=<id>              FFLogs zone id
              --patch=<text>           game patch label
              --length-ms=<n>          fight length; default dataset duration
              --gap-ms=<n>             downtime gap threshold; default 4000
              --credentials=<path>     JSON {clientId, clientSecret}; default = env vars
              --max-requests=<n>       event-page request budget per fight; default 400
              --refresh                ignore the cache and download again
              --token-url=<url>        override the OAuth token endpoint
              --dry-run                print the queries and exit (no credentials needed)
              -h, --help               this text

            fflogs-v2-probe prints the raw decode; fflogs-v2-import writes one reference-sequence row
            (cast-only) plus per-reading evidence levels; fflogs-v2-script prints the derived
            SimulatedProcScript line (script=exact(buff)+derived ...) and, with --script-out=<dir>,
            writes the two-field proc-script JSON as <report>-f<fight>.json; fflogs-v2-schedule
            writes a schema 2 schedule draft from one cached dataset.
            Credentials come from FFLOGS_CLIENT_ID / FFLOGS_CLIENT_SECRET, or from --credentials.
            Only an OAuth client-credentials app can read buff, damage or gauge events.
            """);
    }

    private sealed record Options
    {
        public string ReportCode { get; init; } = string.Empty;

        public int Fight { get; init; } = -1;

        public int? ActorId { get; init; }

        public FflogsRealm Realm { get; init; } = FflogsRealm.Cn;

        public string? OutRoot { get; init; }

        public string? OutDir { get; init; }

        public string? ScriptOutDir { get; init; }

        public string? ScheduleId { get; init; }

        public string? ScheduleOut { get; init; }

        public string? Title { get; init; }

        public int? Encounter { get; init; }

        public int? Zone { get; init; }

        public string? Patch { get; init; }

        public long LengthMs { get; init; }

        public long GapThresholdMs { get; init; } = 4_000;

        public string? CredentialsPath { get; init; }

        public int MaxRequests { get; init; } = DefaultMaxRequests;

        public bool Refresh { get; init; }

        public bool DryRun { get; init; }

        public bool Help { get; init; }

        public string? TokenUrl { get; init; }

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (var index = 1; index < args.Length; index++)
            {
                var argument = args[index];
                var (name, value) = Split(argument);
                options = name switch
                {
                    "--report" => options with { ReportCode = Require(name, value) },
                    "--fight" => options with { Fight = int.Parse(Require(name, value), CultureInfo.InvariantCulture) },
                    "--actor" => options with { ActorId = int.Parse(Require(name, value), CultureInfo.InvariantCulture) },
                    "--realm" => options with { Realm = ParseRealm(Require(name, value)) },
                    "--out" => options with { OutRoot = Require(name, value) },
                    "--out-dir" => options with { OutDir = Require(name, value) },
                    "--script-out" => options with { ScriptOutDir = Require(name, value) },
                    "--id" => options with { ScheduleId = Require(name, value) },
                    "--schedule-out" => options with { ScheduleOut = Require(name, value) },
                    "--title" => options with { Title = Require(name, value) },
                    "--encounter" => options with { Encounter = int.Parse(Require(name, value), CultureInfo.InvariantCulture) },
                    "--zone" => options with { Zone = int.Parse(Require(name, value), CultureInfo.InvariantCulture) },
                    "--patch" => options with { Patch = Require(name, value) },
                    "--length-ms" => options with { LengthMs = long.Parse(Require(name, value), CultureInfo.InvariantCulture) },
                    "--gap-ms" => options with { GapThresholdMs = long.Parse(Require(name, value), CultureInfo.InvariantCulture) },
                    "--credentials" => options with { CredentialsPath = Require(name, value) },
                    "--max-requests" => options with
                    {
                        MaxRequests = int.Parse(Require(name, value), CultureInfo.InvariantCulture)
                    },
                    "--token-url" => options with { TokenUrl = Require(name, value) },
                    "--refresh" => options with { Refresh = true },
                    "--dry-run" => options with { DryRun = true },
                    "-h" or "--help" => options with { Help = true },
                    _ => throw new ArgumentException($"Unknown argument \"{argument}\". Run with --help.")
                };
            }

            if (!options.Help && !options.DryRun && options.ReportCode.Length == 0)
                throw new ArgumentException("--report=<code> is required. Run with --help.");

            if (options.MaxRequests <= 0)
                throw new ArgumentException("--max-requests must be positive.");

            return options;
        }

        private static (string Name, string? Value) Split(string argument)
        {
            var separator = argument.IndexOf('=', StringComparison.Ordinal);
            return separator < 0
                ? (argument, null)
                : (argument[..separator], argument[(separator + 1)..]);
        }

        private static string Require(string name, string? value) =>
            string.IsNullOrEmpty(value) ? throw new ArgumentException($"{name} needs a value.") : value;

        private static FflogsRealm ParseRealm(string value) => value switch
        {
            "cn" => FflogsRealm.Cn,
            "global" or "www" => FflogsRealm.Global,
            _ => throw new ArgumentException($"--realm must be cn or global (got \"{value}\").")
        };
    }
}
