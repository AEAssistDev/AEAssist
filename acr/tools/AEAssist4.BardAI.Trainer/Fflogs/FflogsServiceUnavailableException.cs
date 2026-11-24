namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 503 = 服务在维护，不是"这次运气不好"。重试策略不同：整站维护时第一次就该停，不按 5xx 退避。
/// </summary>
public sealed class FflogsServiceUnavailableException : Exception
{
    public FflogsServiceUnavailableException(string message)
        : base(message)
    {
    }
}
