using System.Text;
using AEAssist4.Framework.Diagnostics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 最小 HTTP 协议层测试：请求解析、响应字节与 `Incomplete` / `Malformed` 边界（确保流式读取不抛异常）。
public sealed class DebugRpcHttpTests
{
    public static TheoryData<string, DebugHttpReadOutcome> ReadOutcomes => new()
    {
        { "empty", DebugHttpReadOutcome.Incomplete },
        { "request-line-only", DebugHttpReadOutcome.Incomplete },
        { "body-shorter-than-declared", DebugHttpReadOutcome.Incomplete },
        { "garbage", DebugHttpReadOutcome.Malformed },
        { "single-huge-line", DebugHttpReadOutcome.Malformed },
        { "headers-over-limit", DebugHttpReadOutcome.Malformed },
        { "body-over-limit", DebugHttpReadOutcome.Malformed },
        { "post-without-length", DebugHttpReadOutcome.Malformed },
        { "unsupported-method", DebugHttpReadOutcome.Malformed },
        { "header-without-colon", DebugHttpReadOutcome.Malformed }
    };

    [Theory]
    [MemberData(nameof(ReadOutcomes))]
    public void MalformedAndIncompleteInputsAreClassifiedWithoutThrowing(string name, DebugHttpReadOutcome expected)
    {
        var bytes = Payload(name);

        var outcome = DebugHttpProtocol.ReadRequest(bytes, out _, out var consumed);

        Assert.Equal(expected, outcome);
        // 不完整时 consumed 必须是 0：调用方靠这个把已收到的字节留着继续累积。
        Assert.Equal(0, consumed);
    }

    [Fact]
    public void AGetRequestParsesPathQueryAndHeaders()
    {
        var bytes = Ascii("GET /query?path=frame.player&token=abc HTTP/1.1\r\nHost: 127.0.0.1:27183\r\nAuthorization: Bearer xyz\r\n\r\n");

        var outcome = DebugHttpProtocol.ReadRequest(bytes, out var request, out var consumed);

        Assert.Equal(DebugHttpReadOutcome.Ok, outcome);
        Assert.Equal(bytes.Length, consumed);
        Assert.Equal("GET", request.Method);
        Assert.Equal("/query", request.Path);
        Assert.Equal("path=frame.player&token=abc", request.Query);
        Assert.Equal("127.0.0.1:27183", request.Headers["host"]);
        Assert.Equal("Bearer xyz", request.Headers["Authorization"]);
        Assert.Equal(string.Empty, request.Body);
    }

    [Fact]
    public void APostBodyIsReadByDeclaredLength()
    {
        var bytes = Ascii("POST /loglevel HTTP/1.1\r\nContent-Length: 5\r\n\r\ndebugTAIL");

        var outcome = DebugHttpProtocol.ReadRequest(bytes, out var request, out var consumed);

        Assert.Equal(DebugHttpReadOutcome.Ok, outcome);
        // consumed 只到声明的长度为止：后面那截 "TAIL" 不属于这个请求。
        Assert.Equal(bytes.Length - 4, consumed);
        Assert.Equal("debug", request.Body);
    }

    [Fact]
    public void AResponseIsByteExact()
    {
        var bytes = DebugHttpProtocol.WriteResponse(DebugHttpResponse.Json(200, "{\"a\":1}"));

        Assert.Equal(
            "HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: 7\r\nConnection: close\r\n\r\n{\"a\":1}",
            Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void AResponseCarriesTheByteLengthNotTheCharLength()
    {
        // 中文一个字符三个字节：按字符算 Content-Length 会让调用方截断响应。
        var bytes = DebugHttpProtocol.WriteResponse(DebugHttpResponse.Text(404, "没有"));

        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("Content-Length: 6\r\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n没有", text, StringComparison.Ordinal);
    }

    private static byte[] Payload(string name) => name switch
    {
        "empty" => [],
        "request-line-only" => Ascii("GET / HTTP/1.1\r\n"),
        "body-shorter-than-declared" => Ascii("POST /loglevel HTTP/1.1\r\nContent-Length: 100\r\n\r\n0123456789"),
        "garbage" => Ascii("GARBAGE\r\n\r\n"),
        "single-huge-line" => Ascii(new string('a', 100_000)),
        "headers-over-limit" => Ascii("GET / HTTP/1.1\r\n" + string.Concat(Enumerable.Repeat("X-Pad: 0123456789abcdef\r\n", 1_000))),
        "body-over-limit" => Ascii("POST /loglevel HTTP/1.1\r\nContent-Length: 70000\r\n\r\n"),
        "post-without-length" => Ascii("POST /loglevel HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"),
        "unsupported-method" => Ascii("DELETE /where HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"),
        "header-without-colon" => Ascii("GET / HTTP/1.1\r\nHost 127.0.0.1\r\n\r\n"),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
    };

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}
