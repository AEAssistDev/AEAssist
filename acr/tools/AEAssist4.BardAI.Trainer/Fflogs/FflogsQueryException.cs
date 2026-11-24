namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// GraphQL 把错误回在 `errors[]` 里、HTTP 仍是 200，必须当失败：忽略会让"报告不存在"
/// 变成"零个事件"，重放里看起来就是整场没打技能。
/// </summary>
public sealed class FflogsQueryException : Exception
{

    public FflogsQueryException(string message)
        : base(message)
    {
    }
}
