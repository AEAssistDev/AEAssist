using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using AEAssist4.Config;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.Services;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 调试服务器的线程封送、超时、并发与生命周期相关测试。
//
// 这里全部用**同步**测试方法，理由不是风格：`MarkFrameworkThread()` 记的是**当前托管线程的 id**，
// 而 `async` 测试方法的续体可能被丢回池里——那样"测试线程就是框架线程"这条前提会在某个 await
// 之后静默失效，排空就排不到被标记的线程上。同步方法把这个前提钉死。
public sealed class DebugRpcThreadAffinityTests
{
    [Fact]
    public void ProjectionRunsOnTheFrameworkThread()
    {
        var probe = new ProbeProvider("probe");
        using var fixture = new ServerFixture([probe]);
        fixture.MarkFrameworkThread();
        fixture.Start();

        var (status, _) = fixture.Get("/snapshot");

        Assert.Equal(HttpStatusCode.OK, status);
        // 取值发生在框架线程上这条由**机制**保证：请求来自连接处理线程，闭包由排空线程执行。
        // 注意必须打 `/snapshot` 而不是 `/where`——后者只列 section 名单，根本不调 `Project`。
        Assert.True(probe.SawFrameworkThread);
    }

    [Fact]
    public void AStalledFrameLoopMakesTheRequestTimeOutInsteadOfHanging()
    {
        using var fixture = new ServerFixture([new ProbeProvider("probe")]);
        fixture.MarkFrameworkThread();
        fixture.Start();

        // **故意不排空**：帧循环卡住就是这副样子。调用方必须在超时期限附近拿到明确答复。
        var stopwatch = Stopwatch.StartNew();
        var (status, body) = fixture.Get("/where", drain: false);
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Contains("framework-thread-timeout", body, StringComparison.Ordinal);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public void TwoConcurrentRequestsEachGetTheirOwnAnswer()
    {
        // 两个请求各自看到不同的值：路由器与服务器都不持有请求间共享的可变状态。
        using var fixture = new ServerFixture([new EchoProvider("first", "one"), new EchoProvider("second", "two")]);
        fixture.MarkFrameworkThread();
        fixture.Start();

        var first = fixture.BeginGet("/query?path=first.value");
        var second = fixture.BeginGet("/query?path=second.value");
        fixture.DrainUntil(() => first.IsCompleted && second.IsCompleted);

        Assert.Contains("\"one\"", fixture.Body(first), StringComparison.Ordinal);
        Assert.Contains("\"two\"", fixture.Body(second), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFifthConcurrentRequestIsRejectedWith429()
    {
        using var fixture = new ServerFixture([new ProbeProvider("probe")]);
        fixture.MarkFrameworkThread();
        fixture.Start();

        var clients = new List<HttpClient>();
        var pending = new List<Task<HttpResponseMessage>>();
        // 四发各用**自己的 client**：服务端每个响应之后都关连接（`Connection: close`），
        // 而共享一个 client 会让池把一条正在关闭的连接交给下一个请求，偶尔拿到
        // "software aborted an established connection"。这条在单独跑时不出现、全量并行时才冒。
        for (var index = 0; index < 4; index++)
        {
            var client = fixture.NewClient();
            clients.Add(client);
            pending.Add(client.GetAsync(fixture.Url + "/where", TestContext.Current.CancellationToken));
        }

        try
        {
            var deadline = Stopwatch.StartNew();
            while (fixture.InFlight < 4 && deadline.Elapsed < TimeSpan.FromSeconds(5))
                Thread.Sleep(5);
            Assert.Equal(4, fixture.InFlight);

            // 第五发立刻被拒，而不是排队等到超时——"太忙"与"框架线程卡住"必须是两个不同的答案。
            using var fifthClient = fixture.NewClient();
            using var fifth = await fifthClient.GetAsync(fixture.Url + "/where", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.TooManyRequests, fifth.StatusCode);

            // 收工：排空让前四发拿到答复，否则它们会在 2 秒后各自超时（那也算通过，但测试会慢 2 秒）。
            fixture.DrainUntil(() => pending.All(task => task.IsCompleted));
            Assert.All(pending, task => Assert.Equal(HttpStatusCode.OK, task.Result.StatusCode));
        }
        finally
        {
            foreach (var client in clients)
                client.Dispose();
        }
    }

    [Fact]
    public async Task StopWhileARequestIsInFlightNeverLeavesTheCallerHanging()
    {
        using var fixture = new ServerFixture([new ProbeProvider("probe")]);
        fixture.MarkFrameworkThread();
        fixture.Start();

        using var client = fixture.NewClient();
        var pending = client.GetAsync(fixture.Url + "/where", TestContext.Current.CancellationToken);
        var deadline = Stopwatch.StartNew();
        while (fixture.InFlight < 1 && deadline.Elapsed < TimeSpan.FromSeconds(5))
            Thread.Sleep(5);
        Assert.Equal(1, fixture.InFlight);

        // 在途请求还在等框架线程时就停：请求方必须拿到答复或明确失败。
        fixture.StopServer();

        var response = await pending;
        Assert.True(
            response.StatusCode is HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable,
            $"expected an answer or a clear failure, got {(int)response.StatusCode}");
        Assert.False(fixture.Status.Bound);
    }

    [Fact]
    public void ABusyPortDisablesTheServerWithoutThrowing()
    {
        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Server.ExclusiveAddressUse = true;
        blocker.Start();
        var port = ((IPEndPoint)blocker.LocalEndpoint).Port;

        using var fixture = new ServerFixture([new ProbeProvider("probe")], port: port);
        // **不抛**是这条的全部要点：`Start()` 会被 `CoreEntry.Initialize` 调到，
        // 异常穿出去在 Loader 路径上就是插件加载失败。
        fixture.Start();

        Assert.False(fixture.Status.Bound);
        Assert.False(string.IsNullOrWhiteSpace(fixture.Status.FailureReason));
    }

    [Fact]
    public void AnUnwritableDiscoveryDirectoryStillServesRequests()
    {
        // 在一个**文件**的路径上当目录用：`Directory.CreateDirectory` 必抛，且不依赖文件系统权限。
        var blocker = Path.Combine(Path.GetTempPath(), $"aeassist4-debug-rpc-blocker-{Guid.NewGuid():N}");
        File.WriteAllText(blocker, "x");
        try
        {
            using var fixture = new ServerFixture([new ProbeProvider("probe")], logDirectory: blocker);
            fixture.MarkFrameworkThread();
            fixture.Start();

            Assert.True(fixture.Status.Bound);
            Assert.False(File.Exists(fixture.DiscoveryFilePath));

            // 发现文件写不进去**只**意味着它不存在，端点照常回答。
            Assert.Equal(HttpStatusCode.OK, fixture.Get("/where").Status);
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [Fact]
    public void AfterStopThePortIsNoLongerListeningAndTheDiscoveryFileIsGone()
    {
        using var fixture = new ServerFixture([new ProbeProvider("probe")]);
        fixture.MarkFrameworkThread();
        fixture.Start();
        Assert.True(File.Exists(fixture.DiscoveryFilePath));

        var url = fixture.Url;
        fixture.StopServer();

        Assert.False(File.Exists(fixture.DiscoveryFilePath));
        using var client = fixture.NewClient();
        // 连接被拒——不是 404：端口上已经没有东西在听。
        Assert.ThrowsAny<Exception>(() => client.GetAsync(url + "/where", TestContext.Current.CancellationToken).GetAwaiter().GetResult());
    }

    // 记下 `Project` 到底跑在哪条线程上。
    private sealed class ProbeProvider(string name) : IDebugStateProvider
    {
        // 由夹具把真正的 dispatcher 塞进来（provider 自己造不出那个被标记的实例）。
        public Func<bool> DispatcherIsFrameworkThread { get; set; } = () => false;

        public bool SawFrameworkThread { get; private set; }

        public IReadOnlyList<DebugSectionInfo> Sections { get; } = [new(name, $"{name} probe")];

        public bool Project(string section, JsonObject target, DebugProjectionLimits limits)
        {
            SawFrameworkThread = DispatcherIsFrameworkThread();
            target["probe"] = name;
            return true;
        }
    }

    private sealed class EchoProvider(string name, string value) : IDebugStateProvider
    {
        public IReadOnlyList<DebugSectionInfo> Sections { get; } = [new(name, $"{name} echo")];

        public bool Project(string section, JsonObject target, DebugProjectionLimits limits)
        {
            target["value"] = value;
            return true;
        }
    }

    private sealed class FakePaths(string logDirectory) : IDebugRpcPaths
    {
        public string LogDirectory { get; } = logDirectory;
    }

    private sealed class InertLogLevel : IDebugLogLevelController
    {
        public string Current => "Information";

        public string? Set(string level) => "Information";
    }

    private sealed class ServerFixture : IDisposable
    {
        private readonly FrameworkDispatcher _dispatcher = new();
        private readonly DebugRpcState _state = new();
        private readonly Configuration _configuration = new();
        private readonly DebugRpcServer _server;
        private readonly string _logDirectory;

        public ServerFixture(IDebugStateProvider[] providers, int port = 0, string? logDirectory = null)
        {
            _logDirectory = logDirectory ?? Path.Combine(Path.GetTempPath(), $"aeassist4-debug-rpc-{Guid.NewGuid():N}");
            _configuration.DebugRpc.Port = port;
            _server = new DebugRpcServer(
                _dispatcher,
                new DebugRpcRouter(new DebugProjector(providers), _state, new InertLogLevel()),
                _state,
                _configuration,
                new FakePaths(_logDirectory),
                new Clock());

            foreach (var provider in providers)
                if (provider is ProbeProvider probe)
                    probe.DispatcherIsFrameworkThread = () => _dispatcher.IsFrameworkThread;
        }

        public string Url => _state.Status.Url ?? throw new InvalidOperationException("the server is not bound");

        public DebugRpcStatus Status => _state.Status;

        public int InFlight => _server.InFlight;

        public string DiscoveryFilePath => Path.Combine(_logDirectory, "debug-rpc.json");

        public bool Bound => _state.Status.Bound;

        public void MarkFrameworkThread() => _dispatcher.MarkFrameworkThread();

        public void Drain() => _dispatcher.OnFrameworkUpdate();

        public void Start() => _server.Start();

        public void StopServer() => _server.Stop();

        // 默认带上当前令牌：`Start()` 每次都会生成一个新的，测试不该各自记住它。
        // 令牌缺失/写错的路径由 `DebugRpcAuthTests` 单独钉住。
        public HttpClient NewClient()
        {
            var client = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _state.Token);
            return client;
        }

        public (HttpStatusCode Status, string Body) Get(string path, bool drain = true) => Send(path, drain);

        public Task<HttpResponseMessage> BeginGet(string path)
        {
            var client = NewClient();
            var pending = client.GetAsync(Url + path);
            _ = pending.ContinueWith(_ => client.Dispose(), TaskScheduler.Default);
            return pending;
        }

        public string Body(Task<HttpResponseMessage> pending)
        {
            var response = pending.GetAwaiter().GetResult();
            return response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }

        // 在**调用线程**上驱动排空：只有它被 `MarkFrameworkThread` 标记过。
        //
        // **预算 20 秒，不是 5 秒。** 这个循环问的是"请求会不会完成"，不是"多快完成"——
        // 真正的挂死在这里永远完成不了，20 秒照样红。而 5 秒会在门禁并行时误伤：
        // `artifacts/gate-run.ps1` 同时跑六个测试进程，本进程的 RPC 线程被抢占，
        // 实测在这一条上量到 5.019 秒的假红（单独跑 8/8 通过）。
        // 抬高的是**耐心**，不是判据。
        public void DrainUntil(Func<bool> done)
        {
            var stopwatch = Stopwatch.StartNew();
            while (!done() && stopwatch.Elapsed < TimeSpan.FromSeconds(20))
            {
                Drain();
                Thread.Sleep(5);
            }

            Assert.True(done(), $"the request did not complete within {stopwatch.Elapsed}");
        }

        public void Dispose()
        {
            _server.Dispose();
            if (Directory.Exists(_logDirectory))
                Directory.Delete(_logDirectory, recursive: true);
        }

        private (HttpStatusCode Status, string Body) Send(string path, bool drain)
        {
            using var client = NewClient();
            var pending = client.GetAsync(Url + path);
            if (drain)
                DrainUntil(() => pending.IsCompleted);
            else
            {
                var stopwatch = Stopwatch.StartNew();
                while (!pending.IsCompleted && stopwatch.Elapsed < TimeSpan.FromSeconds(10))
                    Thread.Sleep(20);
            }

            var response = pending.GetAwaiter().GetResult();
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            return (response.StatusCode, body);
        }
    }
}
