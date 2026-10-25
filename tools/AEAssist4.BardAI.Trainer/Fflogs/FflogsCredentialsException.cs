namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 凭据缺失或不可用。**单独一个类型**：命令层要把它当成"用户输入错"（退出码 2、只打消息不搬栈），
/// 和"网络/服务"的失败分开处理。消息一律是可执行的下一步，不是"unauthorized"。
/// </summary>
public sealed class FflogsCredentialsException : Exception
{
    /// <summary>只带消息。</summary>
    public FflogsCredentialsException(string message)
        : base(message)
    {
    }

    /// <summary>带内层异常。</summary>
    public FflogsCredentialsException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
