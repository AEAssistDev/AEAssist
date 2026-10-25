using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// ACR 日志通道（`IGameLogHost`）的限流是**必填**的：它依赖 `IClock`，缺钟的环境根本构造不出这个门面。
public sealed class HostAbilitiesClockTests
{
    // 这条钉的是一次"环境决定行为"的收口。以前是 `services.GetService<IClock>()` + `if (_clock is { } clock)`：
    // 没钟就不限流。那条分支只在测试/异常环境里生效，于是**同一段 ACR 代码在两种环境下的日志行为不同**，
    // 而真机上"日志被冲掉"的症状又完全不指向这里（主日志 async sink 满了是静默丢行）。
    // 现在缺钟当场抛 `InvalidOperationException`，环境差异在构造期发出声音。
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
