namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次请求最终失败（非 2xx 且不在重试范围、应答不是 JSON、超出请求预算）。
/// **状态码与应答体都在消息里**：FFLogs 的 400 会带 "Invalid command specified" 这类原文，
/// 换成自定义短语就丢掉了唯一有用的信息。
/// </summary>
public sealed class FflogsRequestException : Exception
{
    /// <summary>只带消息。</summary>
    public FflogsRequestException(string message)
        : base(message)
    {
    }

    /// <summary>带内层异常。</summary>
    public FflogsRequestException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
