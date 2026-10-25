namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// GraphQL 层把错误回在 `errors[]` 里、HTTP 仍是 200。**必须当失败**：忽略它会让"报告不存在"
/// 变成"零个事件"，而那在重放里看起来就是"这个人整场没打技能"。
/// </summary>
public sealed class FflogsQueryException : Exception
{
    /// <summary>只带消息（消息里拼好服务端返回的每一条 `message`）。</summary>
    public FflogsQueryException(string message)
        : base(message)
    {
    }
}
