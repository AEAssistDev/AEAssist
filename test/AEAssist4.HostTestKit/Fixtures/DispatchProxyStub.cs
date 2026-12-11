using System.Reflection;

namespace AEAssist4.CombatRoutine.Tests;

// `DispatchProxy` 通用替身基类：拦截接口全部成员调用并交由 `Handler` 分发。
// 约束：基类不可为 `sealed` 且必须保留无参构造（`DispatchProxy.Create` 派生要求）。
public class DispatchProxyStub : DispatchProxy
{
    // 返回值处理器。默认给"这个类型的默认值"，与"什么都不回答"同义。
    public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = (_, _) => null;

    // 造一个 `T` 的代理；`handler` 决定每个成员怎么回答。
    public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var proxy = Create<T, DispatchProxyStub>();
        ((DispatchProxyStub)(object)proxy).Handler = handler;
        return proxy;
    }

    // `void` 返回 null，值类型与引用类型分别返回默认值；未在 Handler 中显式处理的成员均走此静默默认值。
    public static object? Default(Type type) =>
        type == typeof(void) ? null : type.IsValueType ? Activator.CreateInstance(type) : null;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
}
