namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 凭据缺失或不可用。命令层当成"用户输入错"（退出码 2、只打消息），与网络/服务失败分开。
/// </summary>
public sealed class FflogsCredentialsException : Exception
{
    public FflogsCredentialsException(string message)
        : base(message)
    {
    }

    public FflogsCredentialsException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
