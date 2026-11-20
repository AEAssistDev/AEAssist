using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 端到端验收：真容器 + 真 section + 真 socket。
//
// 这条是本功能唯一一处把四段接起来的地方。前面的测试各自覆盖一段——真 provider 的八个 section、
// 服务器与线程封送、路由与鉴权、协议层、真容器的每帧装配——但"DI 解析出来的那个服务器，用 DI
// 解析出来的那个 provider，通过一个真的 socket 回答一个真的 HTTP 请求"只有这里能证。
// 少这一段，前面每一段都可能是绿的而合起来不工作。
//
// 它同时是"无人值守查问题"这条链的可执行版本：发现（`/where`）→ 问一个具体问题（`/query`）→
// 路径写错时靠接口自己给出的键继续往下问（404 的 availableKeys）→ 需要历史就打开详细日志
// （`POST /loglevel`）。四步都不需要人坐在游戏里。
[Collection("CoreLogger Dalamud sink")]
public sealed class DebugRpcEndToEndTests
{
    [Fact]
    public void TheRealContainerAnswersOverARealSocket()
    {
        // `CoreLogger` 的级别开关只在 `Initialize` 之后才存在（生产里由 `App.Initialize` 装上）。
        // 这个端到端测试不跑 `App`，所以要自己装一次：否则 `/loglevel` 在 Release 构建里是空操作，
        // 而这条测试会依赖"同进程里别的用例先装过日志"这种顺序——独占集合把顺序改掉就会红。
        var logDirectory = Path.Combine(Path.GetTempPath(), "ae4-rpc-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDirectory);
        CoreLogger.Initialize(logDirectory);

        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(new SimulatedCombatWorld()));
        ServiceRegistrar.Register(services);
        using var provider = services.BuildServiceProvider();

        var configuration = provider.GetRequiredService<Configuration>();
        configuration.DebugRpc.Enabled = true;
        // 端口 0 = 拿一个临时端口。这条测试不该与真机上正开着的那个 27183 抢。
        configuration.DebugRpc.Port = 0;

        // 取值必须发生在被标记的那条线程上，而排空由测试驱动——所以本测试是同步方法，
        // 且 `Fetch` 在调用线程上排空（`async` 测试的续体可能被丢回池里，标记会静默失效）。
        var dispatcher = provider.GetRequiredService<FrameworkDispatcher>();
        dispatcher.MarkFrameworkThread();

        var state = provider.GetRequiredService<DebugRpcState>();
        using var server = provider.GetRequiredService<DebugRpcServer>();
        server.Start();
        Assert.True(state.Status.Bound, state.Status.FailureReason);

        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", state.Token);
        var url = state.Status.Url!;

        try
        {
            // 1. 发现。这条端点在实现上不读任何状态，所以它回答的是"你能问什么"。
            var where = Fetch(client, url + "/where", dispatcher, null, null);
            Assert.Equal(HttpStatusCode.OK, where.Status);
            var sections = Json(where.Body)["sections"]!.AsArray()
                .Select(item => item!["name"]!.GetValue<string>())
                .Order()
                .ToArray();
            Assert.Equal(["actions", "config", "frame", "identity", "runtime", "scheduler", "state", "stats", "targetSelection", "verdicts", "window"], sections);

            // 2. 问一个具体问题，拿一个具体答案。冷启动（没加载 rotation、没跑过帧）也得答得出来。
            var identity = Fetch(client, url + "/query?path=identity", dispatcher, null, null);
            Assert.Equal(HttpStatusCode.OK, identity.Status);
            var identityValue = Json(identity.Body)["value"]!.AsObject();
            Assert.True(identityValue.ContainsKey("diagnosticsEnabled"));

            // 3. 路径写错时，响应里带着最后成功那一层的键——排障的人靠它继续往下问，
            //    不必先知道 schema。这条是"无人值守"的关键，所以它在验收里。
            var miss = Fetch(client, url + "/query?path=identity.nope", dispatcher, null, null);
            Assert.Equal(HttpStatusCode.NotFound, miss.Status);
            Assert.NotEmpty(Json(miss.Body)["availableKeys"]!.AsArray());

            // 4. 唯一的写端点：把详细日志打开，好让下一次能拿到更多行。它必须真的落到配置上。
            var level = Fetch(client, url + "/loglevel", dispatcher, HttpMethod.Post, "debug");
            Assert.Equal(HttpStatusCode.OK, level.Status);
            Assert.Equal("Debug", Json(level.Body)["current"]!.GetValue<string>());
            Assert.True(configuration.CombatRoutine.VerboseLog);
        }
        finally
        {
            server.Stop();
            CoreLogger.ResetMinimumLevel();
            CoreLogger.Shutdown();
            try
            {
                Directory.Delete(logDirectory, recursive: true);
            }
            catch (IOException)
            {
                // 异步 sink 可能还攥着文件句柄；临时目录留给系统清理即可，不影响断言。
            }
        }
    }

    // 发一个请求，并在调用线程上驱动排空直到它完成——只有调用线程被标记成框架线程。
    private static (HttpStatusCode Status, string Body) Fetch(
        HttpClient client,
        string url,
        FrameworkDispatcher dispatcher,
        HttpMethod? method,
        string? body)
    {
        using var message = new HttpRequestMessage(method ?? HttpMethod.Get, url);
        if (body is not null)
            message.Content = new StringContent(body, Encoding.UTF8, "text/plain");

        var pending = client.SendAsync(message);
        var stopwatch = Stopwatch.StartNew();
        while (!pending.IsCompleted && stopwatch.Elapsed < TimeSpan.FromSeconds(5))
        {
            dispatcher.OnFrameworkUpdate();
            Thread.Sleep(5);
        }

        Assert.True(pending.IsCompleted, $"the request did not complete within {stopwatch.Elapsed}");
        using var response = pending.GetAwaiter().GetResult();
        return (response.StatusCode, response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
    }

    private static JsonObject Json(string body) => JsonNode.Parse(body)!.AsObject();
}
