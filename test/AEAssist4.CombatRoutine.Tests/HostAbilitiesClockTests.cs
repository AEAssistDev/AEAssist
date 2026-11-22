using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// ACR 日志通道（`IGameLogHost`）的限流是必填的：它依赖 `IClock`，缺钟的环境根本构造不出这个门面。
public sealed class HostAbilitiesClockTests
{
    // 这条钉的是"环境决定行为"不许再出现：拿不到钟就静默不限流的话，同一段 ACR 代码在两种环境下的
    // 日志行为不同，而真机上"日志被冲掉"的症状又完全不指向这里（主日志 async sink 满了是静默丢行）。
    // 缺钟必须在构造期当场抛 `InvalidOperationException`，让环境差异发出声音。
    [Fact]
    public void TheLogFacadeCannotBeBuiltInAnEnvironmentWithoutAClock()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        Assert.Throws<InvalidOperationException>(() => new CombatRoutineHostAbilitiesFacade(
            "clockless",
            new MockCommandManager(),
            new MockChatGui(),
            new MockToastGui(),
            new MockPluginInterface(new MockUiBuilder()),
            services));
    }
}
