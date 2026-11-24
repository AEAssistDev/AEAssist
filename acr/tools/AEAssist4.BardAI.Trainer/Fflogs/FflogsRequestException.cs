namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一次请求最终失败（非 2xx 且不在重试范围、应答不是 JSON、超出请求预算）。
/// 状态码与应答体原文都在消息里，别换成自定义短语。
/// </summary>
public sealed class FflogsRequestException : Exception
{
    public FflogsRequestException(string message)
        : base(message)
    {
    }

    public FflogsRequestException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
