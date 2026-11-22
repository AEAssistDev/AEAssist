using System.Reflection;
using AEAssist4.Framework.Di;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 宿主服务面：`IDalamudHost` 的每个属性都必须真的在容器里，而且 Loader 那条反射入口的参数要跟它对齐。
//
// 这两条钉的是同一个事实的两个方向。`IDalamudHost` 是宿主与 Core 之间唯一的契约面：
//   - 少一条 DI 注册 → 业务代码构造注入某个 Dalamud 服务时在运行期解析失败，而启动路径上没有任何编译期信号；
//   - Loader 入口签名少一项 → 不是编译错误，是 `CoreBridge.Load` 里那句 `Initialize ... not found`
//     之后直接 return（插件"加载成功"但什么都没发生）。
// 所以两边都要有会失败的断言，而不是靠人数字数。
public sealed class HostServiceSurfaceTests
{
    // 容器的注册由源生成器（`DalamudHostServiceGenerator`）按 `IDalamudHost` 的属性补全，
    // 所以这条断言的真正含义是"生成器的覆盖是完整的"：往宿主袋里加一个属性，就必须同时有它的注册。
    // 用 `GetService` 而不是 `GetRequiredService`：缺的那几项要一次全报出来，而不是撞第一个就停。
    //
    // 断言分两档，缺一档就是假绿：①能解析；②解析到的就是宿主袋里的那一个实例。
    // 只断言①时，"容器另造一个同类型的对象"这种缺陷全绿——两边类型都对、都能解析，而宿主与业务代码
    // 各读一个对象，谁都不报错（`IKeyState` 那次就是这么漏掉的：`KeyState = new MockKeyState()`
    // 让模拟器按的键永远传不到派发路径）。所以两个列表都要空。
    [Fact]
    public void EveryHostServicePropertyHasAServiceRegistration()
    {
        var host = new MockDalamudHost(new SimulatedCombatWorld());
        var provider = ServiceRegistrar.Build(host);
        try
        {
            var missing = new List<string>();
            var notTheSameInstance = new List<string>();
            foreach (var property in typeof(IDalamudHost).GetProperties())
            {
                var resolved = provider.GetService(property.PropertyType);
                if (resolved is null)
                {
                    missing.Add($"{property.Name} ({property.PropertyType.Name})");
                    continue;
                }

                if (!ReferenceEquals(resolved, property.GetValue(host)))
                    notTheSameInstance.Add($"{property.Name} ({property.PropertyType.Name})");
            }

            Assert.True(missing.Count == 0, $"这些宿主属性在容器里解析不到：{string.Join(", ", missing)}");
            Assert.True(notTheSameInstance.Count == 0,
                $"这些宿主属性在容器里解析到的不是宿主袋里的同一个实例：{string.Join(", ", notTheSameInstance)}");
        }
        finally
        {
            (provider as IDisposable)?.Dispose();
        }
    }

    // 上面那条遍历属性，对"还没加进接口的那一项"是瞎的——它守的是下一个加进来的人。
    // 这一条把本次要交付的那一项点名：`IDalamudHost.KeyState` 必须存在、类型必须是 `IKeyState`，
    // 而且真的能从容器里解析到（热键输入换源之后，它会是键盘的唯一读取点）。
    [Fact]
    public void TheHostSurfaceCarriesTheKeyboardService()
    {
        var property = typeof(IDalamudHost).GetProperty("KeyState");
        Assert.True(property is not null, "IDalamudHost 必须把 IKeyState 交出来（热键的唯一输入源）");
        Assert.Equal(typeof(IKeyState), property!.PropertyType);

        var provider = ServiceRegistrar.Build(new MockDalamudHost(new SimulatedCombatWorld()));
        try
        {
            Assert.NotNull(provider.GetService(typeof(IKeyState)));
        }
        finally
        {
            (provider as IDisposable)?.Dispose();
        }
    }

    // `IKeyState` 代表输入设备，进容器的那个必须就是模拟器能驱动的那一个：
    // 两份键盘 = 按了键没人看见——`MockDalamudHost.MockKeyState` 上按下的键，派发路径永远读不到。
    // 所以这里的判据是实例同一性，不是"解析到的东西类型是 `MockKeyState`"：
    // 把 `MockDalamudHost` 里的 `KeyState = MockKeyState;` 改成 `KeyState = new MockKeyState();`
    // 之后，类型断言依然全绿，而缺陷已经成立——那正是这条测试要挡的那一种。
    // 取值路径刻意经过容器（业务代码拿到的就是容器那一个）：直接读宿主属性等于把被测对象换成答案。
    // 它不在 `SimulatorEnvironment` 的归属表里，理由见 `DalamudMock/AGENTS.md`：那张表是 MemApi
    // 适配器的账目（`EveryMemApiAdapterHasALedgerEntry` 把它钉成恰好 14 行），而键盘是 Dalamud 服务，
    // 走宿主袋，与 `MockFramework`/`MockUiBuilder` 同一个形状。
    [Fact]
    public void TheContainerResolvesTheSameKeyboardTheSimulatorDrives()
    {
        var host = new MockDalamudHost(new SimulatedCombatWorld());
        var provider = ServiceRegistrar.Build(host);
        try
        {
            var resolved = provider.GetService(typeof(IKeyState));

            // 先钉"是替身、不是真实实现"，再钉"是同一个对象"——两条缺一不可。
            Assert.IsType<MockKeyState>(resolved);
            Assert.Same(host.MockKeyState, resolved);
        }
        finally
        {
            (provider as IDisposable)?.Dispose();
        }
    }

    // Loader 用 `Type[]` 精确挑重载（`CoreBridge.EntrySignature`），所以"签名变了"这件事只有反射看得见。
    // 两条都要断言：旧签名必须消失（否则 Loader 会选中旧的、少传一个服务），参数个数与属性个数对齐。
    [Fact]
    public void TheLoaderEntrySignatureMatchesTheHostServiceCount()
    {
        // 加 `IKeyState` 之前的那 16 个类型，逐位照抄自 `CoreBridge.EntrySignature` 的历史形状。
        var legacySignature = new[]
        {
            typeof(IDalamudPluginInterface),
            typeof(ICommandManager),
            typeof(IFramework),
            typeof(IClientState),
            typeof(IPlayerState),
            typeof(IDataManager),
            typeof(ITextureProvider),
            typeof(IPluginLog),
            typeof(IObjectTable),
            typeof(IPartyList),
            typeof(ITargetManager),
            typeof(ICondition),
            typeof(IJobGauges),
            typeof(IChatGui),
            typeof(IToastGui),
            typeof(IBuddyList)
        };

        Assert.Null(typeof(CoreEntry).GetMethod("Initialize", legacySignature));

        var loaderOverload = typeof(CoreEntry)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method => method.Name == "Initialize"
                              && method.GetParameters()[0].ParameterType == typeof(IDalamudPluginInterface));
        var parameters = loaderOverload.GetParameters();

        // 参数比属性少一个：`IUiBuilder` 从 `IDalamudPluginInterface` 派生，不单独传。
        // （`IDalamudHost` 自己不是属性，所以这条对齐只由接口的属性集合决定。）
        Assert.Equal(typeof(IDalamudHost).GetProperties().Length - 1, parameters.Length);

        // 新服务只能加在末尾：Loader 的 `EntrySignature` 与 `_services` 是逐位对应的数组，
        // 中间插一项会让后面所有参数静默错位。
        Assert.Equal(typeof(IKeyState), parameters[^2].ParameterType);
        Assert.Equal(typeof(IGameInteropProvider), parameters[^1].ParameterType);
    }
}
