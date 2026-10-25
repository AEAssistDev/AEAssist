namespace AEAssist4.Simulation;

/// <summary>
/// 机制 profile 不能用于当前技能表时抛出的异常：`deployable=false` 且没有显式选择研究模式，
/// 或者 JSON 里的 `tableHash` 与当前技能表对不上（profile 描述的是另一张表）。
/// <para>
/// 它是**失败而不是警告**：拿着过期的机制口径去训练/评测，读数看起来正常，结论却建在另一套机制上。
/// </para>
/// </summary>
public sealed class ProfileNotCalibratedException : Exception
{
    /// <summary>用一条说明创建异常。</summary>
    public ProfileNotCalibratedException(string message) : base(message)
    {
    }

    /// <summary>带内层异常创建。</summary>
    public ProfileNotCalibratedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
