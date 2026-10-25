namespace AEAssist4.Framework.Lifecycle;

// 环境声明：某个具体类型的每帧服务在**这个环境里不跑**。
//
// 它只服务一类情形：**该服务读的东西在本环境里不存在**。典型是撞游戏内存的真实适配器——
// 它的接口已经被环境接走（模拟环境下 `IMemApiAction` 指向模拟战斗世界），而它的**具体类型**
// 仍是 Core 注册的每帧服务，于是那个槽既起不到作用、又每帧失败。
//
// 它**不是**"某环境跳过某优先级"或"跳过任意服务"的通用开关：声明按具体类型逐项给出，且必须带理由。
// 默认（线上）没有任何实现被注册，全部每帧服务照常执行。
//
// 匹配用的是**被收集实例的实际类型**。这条判据成立的前提是这些类一律 self-registration
// （`ServiceRegistrationGenerator` 对每个 `[Service]` 类发 `AddSingleton<Impl>()`，`IFrameworkUpdate`
// 描述符再指向它），所以实例的实际类型就是那个具体类型。将来若有每帧服务是装饰/代理注册的，
// 这条判据要改成可赋值判定，或把声明改成接口——写在这里免得下一个人重新推。
public interface IFrameworkUpdateSuppression
{
    /// <summary>被排除的每帧服务的**具体类型**。</summary>
    Type ServiceType { get; }

    /// <summary>为什么它在这个环境里不跑（判据是"它读的东西在本环境里不存在"）。</summary>
    string Why { get; }
}
