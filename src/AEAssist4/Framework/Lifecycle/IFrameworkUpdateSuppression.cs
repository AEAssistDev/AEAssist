namespace AEAssist4.Framework.Lifecycle;

// 环境声明：按具体服务类型抑制不适用的 IFrameworkUpdate（如模拟环境中排除直读游戏内存的真实适配器）。
// 线上环境无此注册；匹配按被收集实例的实际运行时类型执行。
public interface IFrameworkUpdateSuppression
{
    /// <summary>被排除的每帧服务的**具体类型**。</summary>
    Type ServiceType { get; }

    /// <summary>为什么它在这个环境里不跑（判据是"它读的东西在本环境里不存在"）。</summary>
    string Why { get; }
}
