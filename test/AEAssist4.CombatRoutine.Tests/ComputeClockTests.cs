using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// **R3.2 的核心判据：虚拟时间静止时，搜索预算仍然必须能到期。**
//
// 这一条补的是"静止虚拟时钟仍能截止"——边界文档里那一行，缺口原文是
// "生产入口 `BardPolicyOptions.Clock` 仍为 null"。它当时为 null 不是遗漏：
// 第 84 轮把生产入口接到 `ICombatRoutineClock` 上实测出 `--ai-run` 墙钟 13.3s → 20.4s，
// 而决策读数逐位不变。根因是 provider 转发的是 `IClock`，而模拟环境把 `IClock` 整体换成
// 只随 `world.Advance()` 前进的虚拟时钟 ⇒ 一次 `Run` 内部读数恒定 ⇒
// `PlanDeadline.IsExpired` 恒假 ⇒ `Deadline` 这一档**结构上不可达**。
//
// 所以判据不能是"有没有方案"（那在两种情形下都成立），只能是**时钟在一次搜索内部会不会走**。
// 这套测试用真容器（`ServiceRegistrar.Register` + `SimulatorEnvironment.Apply`）而不是手拼服务，
// 因为"哪个服务类型被环境替换"正是容器的结构，手拼会把要测的那件事绕过去。
public sealed class ComputeClockTests
{
    /// <summary>
    /// **静止的虚拟世界里，`PlanDeadline` 仍会到期。**
    ///
    /// <para>
    /// 构造方式刻意贴着真实链路：容器里 `IClock` 是世界的虚拟时钟（世界不推进 ⇒ 读数不动），
    /// `ICombatRoutineClock` 是生产 provider 转发的计算时钟。判据是**在完全不碰世界的前提下**，
    /// 用一个极小的预算反复问 `IsExpired`，它必须翻成真。
    /// </para>
    /// </summary>
    [Fact]
    public void ABudgetBuiltOnTheProductionClockExpiresWhileTheWorldIsStill()
    {
        using var provider = BuildSimulatorServices(out var world);
        var routineClock = provider.GetRequiredService<ICombatRoutineClock>();

        var virtualBefore = provider.GetRequiredService<IClock>().ElapsedMicroseconds;

        // 预算 1 微秒：第一次读就已经过期，或者最多再等一次读。
        var deadline = PlanDeadline.After(new HostMicrosecondClock(() => routineClock.ElapsedMicroseconds), 1);
        var expired = deadline.IsExpired;
        for (var spin = 0; !expired && spin < 10_000_000; spin++)
            expired = deadline.IsExpired;

        Assert.True(
            expired,
            "a 1us budget never expired; the clock behind `ICombatRoutineClock` does not advance "
            + "within one search, so `Deadline` is unreachable and the search runs to exhaustion");

        // **世界一步都没动**：这正是"静止虚拟时钟"的样子，而预算照样到期了。
        world.Advance(0);
        Assert.Equal(virtualBefore, provider.GetRequiredService<IClock>().ElapsedMicroseconds);
    }

    /// <summary>
    /// **同一份预算如果建在被替换的 `IClock` 上，就永远不会到期**——这是缺陷的形状，留作对照。
    ///
    /// <para>
    /// 没有这一条，上面那条只能证明"某个时钟会走"，不能证明"我们换了正确的那一个"。
    /// 两条并排读，才看得出为什么必须有两个服务而不是一个。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSameBudgetBuiltOnTheEnvironmentClockNeverExpiresHere()
    {
        using var provider = BuildSimulatorServices(out _);
        var environmentClock = provider.GetRequiredService<IClock>();

        var deadline = PlanDeadline.After(new HostMicrosecondClock(() => environmentClock.ElapsedMicroseconds), 1);
        for (var spin = 0; spin < 100_000; spin++)
        {
            Assert.False(
                deadline.IsExpired,
                "the virtual environment clock advanced without the world advancing; "
                + "that would mean the simulator is no longer the still-time fixture this test needs");
        }
    }

    /// <summary>
    /// **生产装配把回路接上了，而接的是计算时钟。**
    ///
    /// <para>
    /// 判据三层：① `CreatePolicy` 真的从宿主拿到时钟（`PlannerLoopEnabled`）；
    /// ② 宿主没有时钟时回路**整条不开**（那是"不能假装能截止"的既有纪律）；
    /// ③ 反过来，只要给了，读数消费者就在策略上——`PlanAttempts` 会涨。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProductionEntryWiresThePlannerLoopToTheHostClock()
    {
        var withClock = CreatePolicy(new FakeHost(new FakeRoutineClock()));
        Assert.True(withClock.PlannerLoopEnabled, "the production entry must wire the loop when a clock is available");

        var withoutClock = CreatePolicy(new FakeHost(null));
        Assert.False(withoutClock.PlannerLoopEnabled, "without a clock the loop must stay off, not run unbounded");
        Assert.Equal(0, withoutClock.PlanAttempts);
        Assert.Equal(0, withoutClock.DeadlineStops);
    }

    private static BardPolicy CreatePolicy(ICombatRoutineHostAbilities host)
    {
        var entry = new BardAiRotationEntry();
        var create = typeof(BardAiRotationEntry).GetMethod(
            "CreatePolicy", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(create);
        // 第三个实参是值模型、第四个是候选级先验。本用例只问"宿主时钟有没有被接进规划回路"，
        // 所以都显式传 null——null 就是"不装模型 / 不装先验、走闭式估值"这条正常配置
        // （见 `BardPolicyOptions.ValueModel` / `CandidatePrior`），而不是某种降级。
        // 反射调用必须给满实参个数，`Invoke` 不会替你补可选参数。
        return Assert.IsType<BardPolicy>(create.Invoke(entry, [new BardControl(), host, null, null]));
    }

    private static ServiceProvider BuildSimulatorServices(out SimulatedCombatWorld world)
    {
        var combatWorld = new SimulatedCombatWorld();
        world = combatWorld;

        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(combatWorld));
        ServiceRegistrar.Register(services);
        services.AddSingleton(combatWorld);
        SimulatorEnvironment.Apply(services, combatWorld);
        return services.BuildServiceProvider();
    }

    /// <summary>每次读前进一微秒的假钟：形状与真实计算时钟相同（读出即走）。</summary>
    private sealed class FakeRoutineClock : ICombatRoutineClock
    {
        private long _value;

        public long ElapsedMicroseconds => _value++;
    }

    private sealed class FakeHost(ICombatRoutineClock? clock) : ICombatRoutineHostAbilities
    {
        public ICombatRoutineHostServices Services { get; } = new FakeServices(clock);
        public IChatCommandHost Commands => throw new NotSupportedException();
        public IInterPluginHost Ipc => throw new NotSupportedException();
        public IGameChatHost Chat => throw new NotSupportedException();
        public IGameLogHost Log { get; } = new SilentLog();
    }

    private sealed class FakeServices(ICombatRoutineClock? clock) : ICombatRoutineHostServices
    {
        public T? Get<T>() where T : class =>
            typeof(T) == typeof(ICombatRoutineClock) ? (T?)(object?)clock : null;

        public object? Get(Type serviceType) =>
            serviceType == typeof(ICombatRoutineClock) ? clock : null;
    }

    private sealed class SilentLog : IGameLogHost
    {
        public void Debug(string message)
        {
        }

        public void Info(string message)
        {
        }

        public void Warning(string message)
        {
        }

        public void Error(string message)
        {
        }
    }
}
