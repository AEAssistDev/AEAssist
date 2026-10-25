namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 503 = 服务在维护，不是"这次运气不好"。2026-10-24 实测：四个端点（两个站点 × 取票/API）
/// 全部 503 且 body 为空。**单列一个类型**是因为重试策略不同：整站维护时按"每块 4 次退避"跑，
/// 一场 6 分钟的战斗会白等好几分钟才失败，而这个失败是**确定的**——第一次就该停。
/// </summary>
public sealed class FflogsServiceUnavailableException : Exception
{
    /// <summary>默认消息：直说维护中，并指明不要重试。</summary>
    public FflogsServiceUnavailableException(string message)
        : base(message)
    {
    }
}
