using System.Text;
using System.Text.Json.Nodes;
using AEAssist4.Framework.Diagnostics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 端点路由与鉴权：token、Host 头、`/where` 的 section 清单、未知路径的 404 与 availableKeys。
//
// 路由器不知道线程这回事：封送在服务器里做，这一层只管语义。所以它可以在这里裸跑——
// 而"两条并发请求不串味"这种事的根因恰好在这一层（路由器不能持有请求间共享的可变状态）。
public sealed class DebugRpcAuthTests
{
    private const string Token = "secret";

    [Fact]
    public void AMissingOrWrongTokenIsRejectedWith401()
    {
        Assert.Equal(401, Router().Handle(Request("GET", "/where", token: null)).Status);
        Assert.Equal(401, Router().Handle(Request("GET", "/where", token: "guess")).Status);
        // 长度不同也要走同一条路：`FixedTimeEquals` 要求等长，别在那之前就把短的那个判掉而露出长度信息。
        Assert.Equal(401, Router().Handle(Request("GET", "/where", token: string.Empty)).Status);
    }

    [Fact]
    public void ANonLoopbackHostHeaderIsRejectedWith403()
    {
        var response = Router().Handle(Request("GET", "/where", host: "evil.example.com"));

        Assert.Equal(403, response.Status);
        // 令牌是对的：挡下它的是 Host，不是鉴权。
        Assert.Equal(403, Router().Handle(Request("GET", "/where", host: "127.0.0.1.evil.com")).Status);
        Assert.Equal(200, Router().Handle(Request("GET", "/where", host: "localhost:27183")).Status);
    }

    [Fact]
    public void WhereListsEverySectionWithItsDescriptionAndTheRpcStatus()
    {
        var response = Router().Handle(Request("GET", "/where"));

        Assert.Equal(200, response.Status);
        var body = Json(response);
        Assert.True(body["rpc"]!["bound"]!.GetValue<bool>());
        Assert.Equal("http://127.0.0.1:27183", body["rpc"]!["url"]!.GetValue<string>());
        var sections = body["sections"]!.AsArray();
        Assert.Equal(["alpha", "beta"], sections.Select(item => item!["name"]!.GetValue<string>()).Order().ToArray());
        Assert.All(sections, item => Assert.False(string.IsNullOrWhiteSpace(item!["description"]!.GetValue<string>())));
    }

    [Fact]
    public void SnapshotReturnsEveryAvailableSection()
    {
        var response = Router().Handle(Request("GET", "/snapshot"));

        Assert.Equal(200, response.Status);
        var sections = Json(response)["sections"]!.AsObject();
        Assert.Equal(["alpha", "beta"], sections.Select(pair => pair.Key).Order().ToArray());
        Assert.Equal("alpha", sections["alpha"]!["value"]!.GetValue<string>());
    }

    [Fact]
    public void QueryWithoutAPathReturnsTheSectionList()
    {
        var response = Router().Handle(Request("GET", "/query"));

        Assert.Equal(200, response.Status);
        var value = Json(response)["value"]!.AsObject();
        Assert.Equal(["alpha", "beta"], value.Select(pair => pair.Key).Order().ToArray());
    }

    [Fact]
    public void AnUnknownQueryPathReturns404WithTheAvailableKeys()
    {
        var hit = Router().Handle(Request("GET", "/query?path=alpha.value"));
        Assert.Equal(200, hit.Status);
        Assert.Equal("alpha", Json(hit)["value"]!.GetValue<string>());

        var miss = Router().Handle(Request("GET", "/query?path=alpha.nope"));
        Assert.Equal(404, miss.Status);
        // 报的是最后成功那一层的键，不是空列表：调用方靠它继续往下问。
        Assert.Equal(["value"], Json(miss)["availableKeys"]!.AsArray().Select(item => item!.GetValue<string>()));
    }

    [Fact]
    public void LogLevelPostChangesTheLevelAndReturnsThePrevious()
    {
        var logLevel = new FakeLogLevel();
        var response = Router(logLevel).Handle(Request("POST", "/loglevel", body: "debug"));

        Assert.Equal(200, response.Status);
        var body = Json(response);
        Assert.Equal("Information", body["previous"]!.GetValue<string>());
        Assert.Equal("Debug", body["current"]!.GetValue<string>());
        Assert.Equal("Debug", logLevel.Current);
    }

    [Fact]
    public void LogLevelPostWithAnUnknownLevelIsRejectedAndChangesNothing()
    {
        var logLevel = new FakeLogLevel();
        var response = Router(logLevel).Handle(Request("POST", "/loglevel", body: "loud"));

        Assert.Equal(400, response.Status);
        Assert.Equal("Information", Json(response)["previous"]!.GetValue<string>());
        Assert.Equal("Information", logLevel.Current);
    }

    [Fact]
    public void AnUnknownEndpointReturns404()
    {
        Assert.Equal(404, Router().Handle(Request("GET", "/nope")).Status);
        // 方法不对是 405 而不是 404：路径存在，只是不能用这个方法问。
        Assert.Equal(405, Router().Handle(Request("POST", "/where", body: string.Empty)).Status);
        Assert.Equal(405, Router().Handle(Request("GET", "/loglevel")).Status);
    }

    private static DebugRpcRouter Router(FakeLogLevel? logLevel = null)
    {
        var state = new DebugRpcState { Token = Token };
        state.Status = new DebugRpcStatus(true, true, "http://127.0.0.1:27183", null);
        return new(new DebugProjector([new FakeProvider("alpha"), new FakeProvider("beta")]), state, logLevel ?? new FakeLogLevel());
    }

    private static DebugHttpRequest Request(string method, string target, string? token = Token, string host = "127.0.0.1:27183", string body = "")
    {
        var separator = target.IndexOf('?');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Host"] = host };
        if (token is not null)
            headers["Authorization"] = $"Bearer {token}";
        return new(
            method,
            separator < 0 ? target : target[..separator],
            separator < 0 ? string.Empty : target[(separator + 1)..],
            headers,
            body);
    }

    private static JsonObject Json(DebugHttpResponse response)
        => JsonNode.Parse(Encoding.UTF8.GetString(response.Body))!.AsObject();

    private sealed class FakeProvider(string name) : IDebugStateProvider
    {
        public IReadOnlyList<DebugSectionInfo> Sections { get; } = [new(name, $"{name} description")];

        public bool Project(string section, JsonObject target, DebugProjectionLimits limits)
        {
            target["value"] = name;
            return true;
        }
    }

    private sealed class FakeLogLevel : IDebugLogLevelController
    {
        public string Current { get; private set; } = "Information";

        // 只认这几个名字（大小写不敏感，与生产实现的 Serilog 级别解析一致）：认不出就返回 null
        // 且不改，这条是契约里写明的。
        public string? Set(string level)
        {
            var normalized = level.Trim().ToLowerInvariant() switch
            {
                "debug" => "Debug",
                "information" => "Information",
                "warning" => "Warning",
                "error" => "Error",
                _ => null
            };
            if (normalized is null)
                return null;
            var previous = Current;
            Current = normalized;
            return previous;
        }
    }
}
