using System.Globalization;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// FFLogs v2 通道（`tools/.../Fflogs/`）的门禁：**不碰网络、不碰凭据、不碰维护中的服务**。
/// 所有断言都走 `IFFLogsTransport` 的脚本化替身，所以这套测试在 fflogs 整站 503 时（2026-10-24 实测）
/// 照常全绿——这正是"先把环境准备好"的含义。
///
/// 钉的判据分四组：凭据不外泄、票据缓存与失效、重试策略（401/429/5xx/503 各一条）、
/// 下载与缓存（翻页/切窗去重/预算/原子落盘）与探针（诗心的 gauge 认不认得出来）。
/// </summary>
public class FflogsV2ClientTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-24T00:00:00Z");

    private const string TokenBody = """{"access_token":"TOKEN-1","token_type":"bearer","expires_in":3600}""";

    [Fact]
    public void MissingCredentialsFileSaysWhereToGetThem()
    {
        var path = Path.Combine(Path.GetTempPath(), "bardai-fflogs-missing", Guid.NewGuid().ToString("N") + ".json");

        var exception = Assert.Throws<FflogsCredentialsException>(() => FflogsCredentials.Load(path));

        Assert.Contains("FFLOGS_CLIENT_ID", exception.Message, StringComparison.Ordinal);
        Assert.Contains("FFLOGS_CLIENT_SECRET", exception.Message, StringComparison.Ordinal);
        Assert.Contains("fflogs.com", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingEnvironmentVariablesSayWhereToGetThem()
    {
        var directory = NewTempDirectory();
        try
        {
            var (id, secret) = (Environment.GetEnvironmentVariable(FflogsCredentials.ClientIdVariable),
                Environment.GetEnvironmentVariable(FflogsCredentials.ClientSecretVariable));
            try
            {
                Environment.SetEnvironmentVariable(FflogsCredentials.ClientIdVariable, null);
                Environment.SetEnvironmentVariable(FflogsCredentials.ClientSecretVariable, null);

                var exception = Assert.Throws<FflogsCredentialsException>(() => FflogsCredentials.Load());
                Assert.Contains("FFLOGS_CLIENT_ID", exception.Message, StringComparison.Ordinal);
                Assert.Contains("api_key", exception.Message, StringComparison.Ordinal);
            }
            finally
            {
                Environment.SetEnvironmentVariable(FflogsCredentials.ClientIdVariable, id);
                Environment.SetEnvironmentVariable(FflogsCredentials.ClientSecretVariable, secret);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CredentialsNeverPrintTheirValues()
    {
        var directory = NewTempDirectory();
        try
        {
            var path = Path.Combine(directory, "credentials.json");
            File.WriteAllText(path, """{"clientId":"CLIENT-ID-VALUE","clientSecret":"SECRET-VALUE"}""");

            var credentials = FflogsCredentials.Load(path);
            var text = credentials.ToString();

            Assert.Equal("CLIENT-ID-VALUE", credentials.ClientId);
            Assert.DoesNotContain("CLIENT-ID-VALUE", text, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRET-VALUE", text, StringComparison.Ordinal);
            Assert.Contains("<redacted>", text, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task TokenIsFetchedOnceAndThenServedFromCache()
    {
        var directory = NewTempDirectory();
        try
        {
            var transport = new ScriptedTransport().Then(Ok(TokenBody));
            var tokens = CreateTokens(transport, Path.Combine(directory, "token.json"));

            Assert.Equal("TOKEN-1", await tokens.GetAccessTokenAsync(false, TestContext.Current.CancellationToken));
            Assert.Equal("TOKEN-1", await tokens.GetAccessTokenAsync(false, TestContext.Current.CancellationToken));

            Assert.Single(transport.Requests);
            var request = transport.Requests[0];
            Assert.Equal("grant_type=client_credentials", request.Body);
            Assert.Equal("application/x-www-form-urlencoded", HeaderOf(request, "Content-Type"));
            Assert.Contains("Basic ", HeaderOf(request, "Authorization"), StringComparison.Ordinal);

            // 缓存文件里只有票与到期时刻，没有密钥。
            var cached = File.ReadAllText(Path.Combine(directory, "token.json"));
            Assert.Contains("TOKEN-1", cached, StringComparison.Ordinal);
            Assert.DoesNotContain("CLIENT-SECRET", cached, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExpiredCachedTokenIsFetchedAgain()
    {
        var directory = NewTempDirectory();
        try
        {
            var transport = new ScriptedTransport().Then(Ok(TokenBody)).Then(Ok(TokenBody));
            var clock = Now;
            var tokens = new FflogsTokenProvider(
                FflogsEndpoint.ForRealm(FflogsRealm.Cn),
                FflogsCredentials.Load(WriteCredentials(directory)),
                Path.Combine(directory, "token.json"),
                transport,
                () => clock);

            Assert.Equal("TOKEN-1", await tokens.GetAccessTokenAsync(false, TestContext.Current.CancellationToken));

            // 一小时后（扣掉 60 秒安全边界）必须重取，不能拿一份过期票去撞 401。
            clock = Now + TimeSpan.FromHours(1);
            Assert.Equal("TOKEN-1", await tokens.GetAccessTokenAsync(false, TestContext.Current.CancellationToken));
            Assert.Equal(2, transport.Requests.Count);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task TokenFailureDoesNotLeakTheSecret()
    {
        var directory = NewTempDirectory();
        try
        {
            var transport = new ScriptedTransport()
                .Then(_ => new FFLogsHttpResponse(401, """{"error":"invalid_client","client_secret":"CLIENT-SECRET"}"""));
            var tokens = CreateTokens(transport, Path.Combine(directory, "token.json"));

            var exception = await Assert.ThrowsAsync<FflogsCredentialsException>(
                () => tokens.GetAccessTokenAsync(false, TestContext.Current.CancellationToken));

            Assert.DoesNotContain("CLIENT-SECRET", exception.Message, StringComparison.Ordinal);
            Assert.Contains("<redacted>", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task GraphQlErrorsBecomeQueryExceptions()
    {
        var harness = CreateHarness(
            new ScriptedTransport()
                .Then(Ok(TokenBody))
                .Then(Ok("""{"errors":[{"message":"This report does not exist."}],"data":null}""")));

        var exception = await Assert.ThrowsAsync<FflogsQueryException>(
            () => harness.Client.QueryAsync("{ x }", null, TestContext.Current.CancellationToken));

        Assert.Contains("This report does not exist.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnauthorizedRefreshesTheTokenExactlyOnce()
    {
        var harness = CreateHarness(
            new ScriptedTransport()
                .Then(Ok(TokenBody))
                .Then(_ => new FFLogsHttpResponse(401, "expired"))
                .Then(Ok(TokenBody))
                .Then(Ok("""{"data":{"ok":true}}""")));

        var data = await harness.Client.QueryAsync("{ x }", null, TestContext.Current.CancellationToken);

        Assert.True(data.GetProperty("ok").GetBoolean());
        Assert.Equal(2, harness.TokenRequests);
        Assert.Equal(2, harness.Client.RequestCount);
    }

    [Fact]
    public async Task RetryAfterIsHonoured()
    {
        var delays = new List<TimeSpan>();
        var harness = CreateHarness(
            new ScriptedTransport()
                .Then(Ok(TokenBody))
                .Then(_ => new FFLogsHttpResponse(429, "slow down", Headers(("Retry-After", "2"))))
                .Then(Ok("""{"data":{"ok":true}}""")),
            delays.Add);

        await harness.Client.QueryAsync("{ x }", null, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { TimeSpan.FromSeconds(2) }, delays);
    }

    [Fact]
    public async Task ServiceUnavailableStopsAfterOneRetry()
    {
        var delays = new List<TimeSpan>();
        var harness = CreateHarness(
            new ScriptedTransport()
                .Then(Ok(TokenBody))
                .Then(_ => new FFLogsHttpResponse(503, string.Empty))
                .Then(_ => new FFLogsHttpResponse(503, string.Empty)),
            delays.Add);

        var exception = await Assert.ThrowsAsync<FflogsServiceUnavailableException>(
            () => harness.Client.QueryAsync("{ x }", null, TestContext.Current.CancellationToken));

        Assert.Contains("503", exception.Message, StringComparison.Ordinal);
        Assert.Single(delays);
        Assert.DoesNotContain("CLIENT-SECRET", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerErrorsExhaustFourAttempts()
    {
        var delays = new List<TimeSpan>();
        var transport = new ScriptedTransport().Then(Ok(TokenBody));
        for (var attempt = 0; attempt < 4; attempt++)
            transport.Then(_ => new FFLogsHttpResponse(500, "boom"));

        var harness = CreateHarness(transport, delays.Add);

        await Assert.ThrowsAsync<FflogsRequestException>(
            () => harness.Client.QueryAsync("{ x }", null, TestContext.Current.CancellationToken));

        Assert.Equal(4, harness.Client.RequestCount);
        Assert.Equal(new[] { 1d, 2d, 4d }, delays.Select(static delay => delay.TotalSeconds));
    }

    [Fact]
    public async Task EventsAtAChunkBoundaryAreDroppedOnlyOnce()
    {
        // 两个 2 分钟窗，第二窗的第一页重复了第一窗最后一条事件（服务端按 startTime 含端点）。
        var shared = """{"timestamp":120000,"type":"cast","sourceID":3,"ability":{"guid":7409,"name":"Refulgent Arrow"}}""";
        var first = """{"timestamp":119000,"type":"cast","sourceID":3,"ability":{"guid":16495,"name":"Burst Shot"}}""";
        var last = """{"timestamp":121000,"type":"cast","sourceID":3,"ability":{"guid":16495,"name":"Burst Shot"}}""";

        var transport = new ScriptedTransport()
            .Then(Ok(TokenBody))
            .Then(Ok(Page(null, first, shared)))
            .Then(Ok(Page(null, shared, last)));

        var fetcher = new FflogsEventFetcher(CreateHarness(transport).Client);
        var fetched = await fetcher.FetchAsync("ABC123", 4, 0, 240_000, 100, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 119000L, 120000L, 121000L }, fetched.Events.Select(static item => item.Timestamp!.Value));
        Assert.Equal(2, fetched.Requests);
    }

    [Fact]
    public async Task NextPageTimestampChainIsFollowed()
    {
        var harness = CreateHarness(
            new ScriptedTransport()
                .Then(Ok(TokenBody))
                .Then(Ok(Page(1500, """{"timestamp":1000,"type":"cast","sourceID":3}""")))
                .Then(Ok(Page(2000, """{"timestamp":1500,"type":"cast","sourceID":3}""")))
                .Then(Ok(Page(null, """{"timestamp":2000,"type":"cast","sourceID":3}"""))));

        var fetcher = new FflogsEventFetcher(harness.Client);
        var fetched = await fetcher.FetchAsync("ABC123", 4, 0, 60_000, 100, TestContext.Current.CancellationToken);

        Assert.Equal(3, fetched.Requests);
        Assert.Equal(3, fetched.Events.Count);
    }

    [Fact]
    public async Task RequestBudgetStopsTheFetch()
    {
        var harness = CreateHarness(
            new ScriptedTransport()
                .Then(Ok(TokenBody))
                .Then(Ok(Page(1500, """{"timestamp":1000,"type":"cast","sourceID":3}"""))));

        var fetcher = new FflogsEventFetcher(harness.Client);
        var exception = await Assert.ThrowsAsync<FflogsRequestException>(() =>
            fetcher.FetchAsync("ABC123", 4, 0, 60_000, 1, TestContext.Current.CancellationToken));

        Assert.Contains("budget of 1", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownFieldsAreTolerated()
    {
        var harness = CreateHarness(
            new ScriptedTransport()
                .Then(Ok(TokenBody))
                .Then(Ok(Page(null,
                    """{"timestamp":1000,"type":"cast","sourceID":3,"brandNewField":{"x":1},"ability":{"guid":7409}}"""))));

        var fetcher = new FflogsEventFetcher(harness.Client);
        var fetched = await fetcher.FetchAsync("ABC123", 4, 0, 60_000, 100, TestContext.Current.CancellationToken);

        var item = Assert.Single(fetched.Events);
        Assert.Equal(7_409, item.Ability!.Guid);
        Assert.True(item.Extra!.ContainsKey("brandNewField"));
    }

    [Fact]
    public async Task MissingTimestampIsNamed()
    {
        var harness = CreateHarness(
            new ScriptedTransport()
                .Then(Ok(TokenBody))
                .Then(Ok(Page(null, """{"type":"cast","sourceID":3}"""))));

        var fetcher = new FflogsEventFetcher(harness.Client);
        var exception = await Assert.ThrowsAsync<FormatException>(() =>
            fetcher.FetchAsync("ABC123", 4, 0, 60_000, 100, TestContext.Current.CancellationToken));

        Assert.Contains("no timestamp", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CacheRoundTripsAndLeavesNoTemporaryFiles()
    {
        var root = NewTempDirectory();
        try
        {
            var cache = new FflogsRawCache(root);
            var dataset = SampleDataset();
            var directory = cache.Write(dataset);

            var restored = cache.Read(dataset.Meta.ReportCode, dataset.Meta.FightId);

            Assert.NotNull(restored);
            Assert.Equal(dataset.Events.Count, restored!.Events.Count);
            Assert.Equal(dataset.Events[^1].Ability!.Guid, restored.Events[^1].Ability!.Guid);
            Assert.Equal(dataset.Meta.BardActorId, restored.Meta.BardActorId);
            Assert.Equal(dataset.Actors.Count, restored.Actors.Count);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ProbeRecognisesTheRepertoireGauge()
    {
        var report = FflogsProbe.Analyze(SampleDataset(), bardActorId: 3);

        Assert.Contains(
            report.Findings,
            static finding => finding.Contains("Repertoire gauge found", StringComparison.Ordinal));
        Assert.Single(report.Gauges);
        Assert.Equal("Repertoire", report.Gauges[0].GaugeId);
        Assert.Equal(2, report.Gauges[0].Events);

        var hawksEye = report.Watch.Single(static item => item.StatusId == 3861);
        Assert.Equal(1, hawksEye.Applies);
        Assert.Equal(1_200, hawksEye.FirstRelativeMs);
    }

    [Fact]
    public void ProbeSaysSoWhenThereAreNoGaugeEvents()
    {
        var dataset = SampleDataset() with { Events = [] };

        var report = FflogsProbe.Analyze(dataset, bardActorId: 3);

        Assert.Contains(
            report.Findings,
            static finding => finding.Contains("No gaugeupdate events", StringComparison.Ordinal));
    }

    private static FflogsCachedDataset SampleDataset()
    {
        // 时刻是报告绝对毫秒；`startTime = 1_000_000` 让相对时刻落在 1000/3000/9000 这些好读的数上。
        const long start = 1_000_000;
        var events = new List<FflogsEvent>
        {
            new()
            {
                Timestamp = start + 1_000,
                Type = FflogsEventType.CombatantInfo,
                SourceId = 3,
                Auras = [new FflogsAura { Source = 3, Ability = 2216, Stacks = 1 }]
            },
            new()
            {
                Timestamp = start + 1_000,
                Type = FflogsEventType.Cast,
                SourceId = 3,
                TargetId = 46,
                Ability = new FflogsAbility { Guid = 7_407, Name = "Stormbite" }
            },
            new()
            {
                Timestamp = start + 1_200,
                Type = FflogsEventType.ApplyBuff,
                SourceId = 3,
                TargetId = 3,
                Ability = new FflogsAbility { Guid = 3_861, Name = "Hawk's Eye" },
                Duration = 30_000,
                Stack = 1
            },
            new()
            {
                Timestamp = start + 1_400,
                Type = FflogsEventType.Cast,
                SourceId = 3,
                TargetId = 46,
                Ability = new FflogsAbility { Guid = 7_409, Name = "Refulgent Arrow" }
            },
            new()
            {
                Timestamp = start + 3_000,
                Type = FflogsEventType.GaugeUpdate,
                SourceId = 3,
                GaugeId = "Repertoire",
                Data1 = "1"
            },
            new()
            {
                Timestamp = start + 6_000,
                Type = FflogsEventType.GaugeUpdate,
                SourceId = 3,
                GaugeId = "Repertoire",
                Data1 = "2"
            },
            new()
            {
                Timestamp = start + 4_500,
                Type = FflogsEventType.Damage,
                SourceId = 3,
                TargetId = 46,
                Ability = new FflogsAbility { Guid = 7_407 },
                Amount = 8_123,
                PacketId = 17
            }
        };

        var meta = new FflogsDatasetMeta
        {
            ReportCode = "ABC123",
            FightId = 4,
            Realm = "cn",
            FightName = "Test Fight",
            StartTime = start,
            EndTime = start + 390_000,
            DurationMs = 390_000,
            BardActorId = 3,
            FetchedAtUtc = Now,
            EventCount = events.Count,
            Requests = 2
        };

        return new FflogsCachedDataset(
            meta,
            [new FflogsActor { GameId = 23, Id = 3, Name = "Test Bard", SubType = "Player" }],
            events);
    }

    private static Harness CreateHarness(ScriptedTransport transport, Action<TimeSpan>? recordDelay = null)
    {
        var endpoint = FflogsEndpoint.ForRealm(FflogsRealm.Cn);
        var credentials = FflogsCredentials.FromValues("CLIENT-ID", "CLIENT-SECRET");
        var tokens = new FflogsTokenProvider(endpoint, credentials, null, transport, () => Now);
        var client = new FflogsGraphQlClient(
            endpoint,
            transport,
            tokens,
            (delay, _) =>
            {
                recordDelay?.Invoke(delay);
                return Task.CompletedTask;
            });

        return new Harness(client, transport);
    }

    private static FflogsTokenProvider CreateTokens(ScriptedTransport transport, string cachePath) =>
        new(
            FflogsEndpoint.ForRealm(FflogsRealm.Cn),
            FflogsCredentials.FromValues("CLIENT-ID", "CLIENT-SECRET"),
            cachePath,
            transport,
            () => Now);

    private static string WriteCredentials(string directory)
    {
        var path = Path.Combine(directory, "credentials.json");
        File.WriteAllText(path, """{"clientId":"CLIENT-ID","clientSecret":"CLIENT-SECRET"}""");
        return path;
    }

    private static Func<FFLogsHttpRequest, FFLogsHttpResponse> Ok(string body) =>
        _ => new FFLogsHttpResponse(200, body);

    private static string Page(long? next, params string[] events)
    {
        var nextText = next?.ToString(CultureInfo.InvariantCulture) ?? "null";
        return "{\"data\":{\"reportData\":{\"report\":{\"events\":{\"data\":[" + string.Join(",", events)
            + "],\"nextPageTimestamp\":" + nextText + "}}}}}";
    }

    private static IReadOnlyList<KeyValuePair<string, string>> Headers(params (string Name, string Value)[] items)
    {
        var list = new List<KeyValuePair<string, string>>(items.Length);
        foreach (var (name, value) in items)
            list.Add(new KeyValuePair<string, string>(name, value));
        return list;
    }

    private static string? HeaderOf(FFLogsHttpRequest request, string name)
    {
        if (request.Headers is not { } headers)
            return null;

        for (var index = 0; index < headers.Count; index++)
        {
            if (string.Equals(headers[index].Key, name, StringComparison.OrdinalIgnoreCase))
                return headers[index].Value;
        }

        return null;
    }

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "bardai-fflogs-v2-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed record Harness(FflogsGraphQlClient Client, ScriptedTransport Transport)
    {
        public int TokenRequests => Transport.Requests.Count(static request =>
            request.Uri.AbsolutePath.Contains("oauth", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class ScriptedTransport : IFFLogsTransport
    {
        private readonly Queue<Func<FFLogsHttpRequest, FFLogsHttpResponse>> _responses = new();

        public List<FFLogsHttpRequest> Requests { get; } = [];

        public ScriptedTransport Then(Func<FFLogsHttpRequest, FFLogsHttpResponse> response)
        {
            _responses.Enqueue(response);
            return this;
        }

        public Task<FFLogsHttpResponse> SendAsync(FFLogsHttpRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (_responses.Count == 0)
                throw new InvalidOperationException($"Unexpected request to {request.Uri}: {request.Body}");

            return Task.FromResult(_responses.Dequeue()(request));
        }
    }
}
