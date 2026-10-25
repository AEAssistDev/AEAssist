using System.Reflection;

namespace AEAssist4.CombatRoutine.Tests;

// `DispatchProxy` 的最小通用基类（S16）。
//
// 测试里要伪造的接口越来越宽（`IPluginLog` 的成员几十个、`IDalamudHost` 十八个、`IMemApiAction` 二十几个），
// 所以统一用 `DispatchProxy` 接住全部成员、只回答被测的那几个。以前这里有 4 份一模一样的基类
// （`ProductionAcceptanceTests.Proxy<T>`、`RotationUiTests.LogProxy`、`CombatRoutineServiceFixture.InterfaceProxy`
// 与两个行为专用的 `ActionProxy`/`PluginInterfaceProxy`），差别只在类名。
//
// 两条形状约束（`DispatchProxy` 自己的要求，别改）：
// - 基类**不能是 `sealed`**：它要派生子类，sealed 会在 `Create` 时抛 `ArgumentException`；
// - 必须有无参构造（隐式即可）。
internal class DispatchProxyStub : DispatchProxy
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

    // `void` 返回 null、值类型返回它的默认值、引用类型返回 null。
    // **别把它当成"实现"**：没列出的成员就是静默返回默认值，语义是假的——新增查询成员时
    // 要像 `ActionProxy` 那样显式列出来，让它在场。
    public static object? Default(Type type) =>
        type == typeof(void) ? null : type.IsValueType ? Activator.CreateInstance(type) : null;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
}
