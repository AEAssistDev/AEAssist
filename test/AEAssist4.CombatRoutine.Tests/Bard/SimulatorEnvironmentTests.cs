using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 环境面清单、逐适配器归属表与窄口子绑定表的机械核对。
//
// 这套核对要挡的是同一个毛病：**"模拟器里跑的是生产代码"这句话对不同的适配器成立程度不同，
// 而这件事只存在于口口相传里**。以前那张替换清单是个内联的调用列表——加一项或不去加都没有判据。
// 现在清单与账目都是一份可读的表（`SimulatorEnvironment`），这一组用例把它钉住：
//   1. 环境面就是那五项（多一项少一项都红）；
//   2. 实际注册进容器的项与三张表声明的项一一对应（绕过表手工注册也红）；
//   3. 每个 `IMemApiXxx` 适配器都有一行归属（新加一个适配器而没记账就红）；
//   4. 表里说"跑真代码"的，注册表里不许出现；说"整体替换"的，必须真的换掉了；
//   5. 每帧服务的排除声明命中的是真实注册的每帧服务（写错类型名不会有任何效果，所以要有这条）；
//   6. 模拟器的每帧链含 ACR 帧协调/模块/覆盖层、不含被排除的那个槽。
// 手工验过"多注册一项会红"：在 `SimulatorEnvironment.Apply` 里临时加一条
// `Register(services, typeof(IMemApiCountdown), new object())`，第 2 条随即失败。
//
// 第 2 条的过滤条件**不要**改回按 `IMemApi` 前缀筛：那一版把 `ITargetFacts`——某一轮唯一新加的
// 接口——挡在视野外整整一轮，"表里有、注册项里没有"这件事没人发现。清单比对就该是全量的。
public sealed class SimulatorEnvironmentTests
{
    // 环境面的四项（`IMemApiAura` 与 `IMemApiClient` 算同一项"帧外标量"里的两个接口）。
    // 这不是"照着数组再抄一遍"——它是 spec 里那条"清单 SHALL 包含且仅包含"的落点。
    private static readonly Type[] ExpectedFace =
    [
        typeof(ICombatFrameSnapshotSource),
        typeof(IMemApiAction),
        typeof(IClock),
        typeof(IMemApiAura),
        typeof(IMemApiClient)
    ];

    [Fact]
    public void EnvironmentFaceIsExactlyTheFourKindsOfProvision()
    {
        Assert.Equal(ExpectedFace.OrderBy(t => t.FullName), SimulatorEnvironment.Face.Select(m => m.Service).OrderBy(t => t.FullName));
        // 每项都要说清为什么它在环境面里——判据是"这个读数会不会随战斗变化"，不是"它看起来像不像环境"。
        Assert.All(SimulatorEnvironment.Face, member => Assert.False(string.IsNullOrWhiteSpace(member.Why)));
    }

    // 环境面里没被替换的，必须跑真实实现；否则就是"清单里的东西没有被替换也没有跑真代码"。
    [Fact]
    public void EveryFaceMemberEitherIsReplacedOrRunsTheRealAdapter()
    {
        foreach (var member in SimulatorEnvironment.Face.Where(m => m.Provider is null))
        {
            var entry = Assert.Single(SimulatorEnvironment.Ledger, e => e.Service == member.Service);
            Assert.Equal(AdapterVerdict.RunsRealImplementation, entry.Verdict);
        }
    }

    // 每个注册进容器的适配器都要有一行归属；每个被整体替换的适配器都要真的换掉。
    [Fact]
    public void RegisteredServicesMatchTheDeclaredTablesExactly()
    {
        var registered = RegisteredServiceTypes();

        var declared = SimulatorEnvironment.DeclaredServices.ToHashSet();

        Assert.Equal(declared.OrderBy(t => t.FullName), registered.OrderBy(t => t.FullName));
    }

    // 归属表的判据：跑真代码的不能有替身，整体替换的必须有替身。
    [Fact]
    public void LedgerVerdictsAgreeWithTheirOwnSubstitutes()
    {
        foreach (var entry in SimulatorEnvironment.Ledger)
        {
            var runsReal = entry.Verdict is AdapterVerdict.RunsRealImplementation or AdapterVerdict.RunsRealAfterNarrowPort;

            // 说"跑真代码"的：不许同时给一个替身（两边都说得出话就是两套实现）。
            Assert.True(!runsReal || entry.Substitute is null,
                $"{entry.Service.Name} 的归属是 {entry.Verdict}，不该有替身");
            // 说"整体替换"的：必须给得出替身，否则它其实什么都没替换。
            // （`RealImplementationStillLive` 是第三类：撞墙但今天没有替身——那是缺陷记录，不是替换。）
            Assert.True(entry.Verdict != AdapterVerdict.SubstitutedForSimulator || entry.Substitute is not null,
                $"{entry.Service.Name} 的归属是 {entry.Verdict}，必须有替身");
            // 今天没有任何替身的真实实现要写清"为什么它还在跑"。
            Assert.True(entry.Verdict != AdapterVerdict.RealImplementationStillLive
                        || !string.IsNullOrWhiteSpace(entry.Basis),
                $"{entry.Service.Name} 判定为仍在跑真实实现，必须写出依据");
        }
    }

    // 新加一个 `IMemApiXxx` 适配器而没在归属表里记账 → 这里红。
    [Fact]
    public void EveryMemApiAdapterHasALedgerEntry()
    {
        var adapters = typeof(IMemApiAction).Assembly.GetTypes()
            .Where(type => type.IsInterface && type.IsPublic && type.Name.StartsWith("IMemApi", StringComparison.Ordinal))
            .Select(type => type.FullName!)
            .OrderBy(name => name)
            .ToArray();

        // 数量本身不是判据，但它变了通常意味着有人加了接口——这里顺便把"12 个"这个事实钉在测试里。
        // 2026-10-18（S15）从 14 降到 12：`IMemApiChat` 与 `IMemApiParty` 整体删除了。
        Assert.Equal(12, adapters.Length);
        Assert.Equal(adapters, SimulatorEnvironment.Ledger.Select(e => e.Service.FullName).OrderBy(name => name));
    }

    // 归属表里说"跑真代码"的，模拟器就不许替换它——这是"归属表与替换清单不分歧"那条。
    [Fact]
    public void AdaptersDeclaredToRunRealCodeAreNotSubstituted()
    {
        var substituted = RegisteredServiceTypes();

        foreach (var entry in SimulatorEnvironment.Ledger.Where(e =>
                     e.Verdict is AdapterVerdict.RunsRealImplementation or AdapterVerdict.RunsRealAfterNarrowPort))
        {
            Assert.DoesNotContain(entry.Service, substituted);
        }
    }

    // 替换清单不只是文档：把表应用到一个真容器上，解析出来的必须就是表里说的那一个。
    // 这一条同时钉住"清单里的东西没有被替换也没有跑真代码"——环境面上的每一项都解析得到一个实现，
    // 而且该跑真实适配器的那个解析出来的就是真实适配器（不是某份平行的替身）。
    [Fact]
    public void ApplyingTheTableResolvesTheRealAdaptersWhereTheTableSaysSo()
    {
        // 先把虚拟时钟推离零：容器刚建好时 `IClock` 读数是 0，那时"转发"与"恒返回零"
        // 给出同样的答案，断言分不出两者（变异实测：把 provider 改成 `=> 0L` 仍然全绿）。
        var world = new SimulatedCombatWorld();
        world.Advance(1_234);
        using var provider = BuildSimulatorServices(world);

        // 环境面：读世界与动作机制都是那一个世界实例，时钟是它的虚拟时钟。
        Assert.IsType<SimulatedCombatWorld>(provider.GetRequiredService<ICombatFrameSnapshotSource>());
        Assert.Same(provider.GetRequiredService<SimulatedCombatWorld>(), provider.GetRequiredService<IMemApiAction>());
        Assert.Same(provider.GetRequiredService<SimulatedCombatWorld>().Clock, provider.GetRequiredService<IClock>());
        // P1：ACR 的只读时间轴门面必须能从生产容器解析到，且默认没有轴。
        var timeline = provider.GetRequiredService<ICombatTimeline>();
        Assert.IsType<CombatTimelineProvider>(timeline);
        Assert.Null(timeline.Current);

        // 亚帧时钟：它必须是那个把**计算时钟**转一道手的生产 provider——这一条钉的是
        // "契约接口 → Core 适配器"的映射，只有走过 `ServiceRegistrar.Register` + `SimulatorEnvironment.Apply`
        // 的容器才看得见它。
        //
        // **这里曾经断言它等于 `IClock.ElapsedMicroseconds`，而那正是缺陷本身。**
        // 环境表把 `IClock` 换成模拟世界的虚拟时钟（只在 `world.Advance()` 时前进），
        // 于是"搜索还能花多久"这个问题永远得到同一个答案 ⇒ `PlanDeadline.IsExpired` 恒假 ⇒
        // `Deadline` 这一档结构上不可达，搜索把前沿吃穿才回来，读数却与"问题很小"同形。
        // 现在两者是**两个不同的服务**：环境时基可换，计算预算不换。
        var routineClock = provider.GetRequiredService<ICombatRoutineClock>();
        Assert.IsType<CombatRoutineClockProvider>(routineClock);
        var computeClock = provider.GetRequiredService<IComputeClock>();

        // **要钉的性质是"世界不推进时它仍然会走"，不是"两个读数现在相等"。**
        // 两次微秒读数之间必然隔着一点时间，断言相等会变成一条随机器快慢偶发红的测试；
        // 而"包能用的那个时钟会不会动"才是预算能不能生效的判据。
        // 虚拟时钟（`IClock`）在世界停住时读数恒定——那是它的本意，也正是缺陷的来源。
        var virtualBefore = provider.GetRequiredService<IClock>().ElapsedMicroseconds;
        var computeBefore = computeClock.ElapsedMicroseconds;
        while (computeClock.ElapsedMicroseconds == computeBefore)
        {
        }

        Assert.True(
            computeClock.ElapsedMicroseconds > computeBefore,
            "the compute clock must advance without the world advancing; otherwise a search's "
            + "budget never expires and `Deadline` is unreachable");
        Assert.Equal(virtualBefore, provider.GetRequiredService<IClock>().ElapsedMicroseconds);
        Assert.NotSame(provider.GetRequiredService<IClock>(), computeClock);
        Assert.True(
            routineClock.ElapsedMicroseconds > computeBefore,
            "the ACR-facing clock must be wired to the compute clock, not to the virtual one");

        // 归属表说"跑真代码"的两个：解析结果必须是真实适配器的具体类型。
        Assert.Equal("MemApiClient", provider.GetRequiredService<IMemApiClient>().GetType().Name);
        Assert.Equal("MemApiAura", provider.GetRequiredService<IMemApiAura>().GetType().Name);
        Assert.Equal("MemApiTarget", provider.GetRequiredService<IMemApiTarget>().GetType().Name);
        Assert.Equal("MemApiTextures", provider.GetRequiredService<IMemApiTextures>().GetType().Name);

        // 窄口子的模拟侧必须是**模拟**实现：`MemApiTarget` 跑真代码之后，那三处读取由它回答。
        // 漏掉这条时解析到的是生产实现 `MemApiTargetFacts`——真代码配假数据源，
        // 报出来的是 `MockDataManager` 的 NotImplementedException 而不是"场景没声明"。
        Assert.Equal("MockTargetFacts", provider.GetRequiredService<ITargetFacts>().GetType().Name);
    }

    // 撞墙的适配器解析出来的必须是替身，不是真实实现——"整体替换"这条要有牙。
    [Fact]
    public void ApplyingTheTableSubstitutesTheAdaptersThatHitAWall()
    {
        using var provider = BuildSimulatorServices(new SimulatedCombatWorld());

        Assert.Equal("MockMemApiData", provider.GetRequiredService<IMemApiData>().GetType().Name);
        Assert.Equal("MockMemApiIcon", provider.GetRequiredService<IMemApiIcon>().GetType().Name);
        Assert.Equal("MockMemApiJobGauge", provider.GetRequiredService<IMemApiJobGauge>().GetType().Name);
        Assert.Equal("MockMemApiDuty", provider.GetRequiredService<IMemApiDuty>().GetType().Name);
    }

    /// <summary>按模拟器的口径建一个容器：宿主服务袋 + Core 注册 + 环境表。</summary>
    private static ServiceProvider BuildSimulatorServices(SimulatedCombatWorld world)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(world));
        ServiceRegistrar.Register(services);
        services.AddSingleton(world);
        SimulatorEnvironment.Apply(services, world);
        return services.BuildServiceProvider();
    }

    // 排除声明写错类型名不会有任何效果、也不会以别的方式报错，所以要有这条。
    [Fact]
    public void SuppressionsTargetRegisteredFrameworkUpdates()
    {
        using var provider = BuildSimulatorServices(new SimulatedCombatWorld());
        var chain = provider.GetServices<IFrameworkUpdate>().Select(update => update.GetType()).ToHashSet();
        var declared = SimulatorEnvironment.Ledger.Where(entry => entry.Suppress is not null).ToArray();

        Assert.NotEmpty(declared);
        foreach (var entry in declared)
        {
            var suppression = entry.Suppress!;
            Assert.True(typeof(IFrameworkUpdate).IsAssignableFrom(suppression.ServiceType),
                $"{suppression.ServiceType.Name} 不是 IFrameworkUpdate，排除不了");
            Assert.Contains(suppression.ServiceType, chain);
            Assert.False(string.IsNullOrWhiteSpace(suppression.Why));
        }
    }

    // 反向钉住"这条排除为什么存在"：那个每帧槽在本环境里**确实会抛**。
    // 没有它的话，"排除是对的"只是文档里的一句话；有了它，谁要是真把该槽做成不抛的
    // （比如让它的 OnFrameworkUpdate 自己兜住异常），这条会当场红——那时该回头看排除还要不要留。
    // 仓库里已有这类反向钉子（`UpdatePipelineTests` 钉着"生成器确实把它注册成了 IFrameworkUpdate"）。
    [Fact]
    public void TheSuppressedFrameworkUpdateWouldOtherwiseThrowInThisEnvironment()
    {
        using var provider = BuildSimulatorServices(new SimulatedCombatWorld());
        var suppressed = SimulatorEnvironment.Ledger.Single(entry => entry.Suppress is not null).Suppress!.ServiceType;
        var update = provider.GetServices<IFrameworkUpdate>().Single(candidate => candidate.GetType() == suppressed);

        Assert.ThrowsAny<Exception>(() => update.OnFrameworkUpdate());
    }

    // 本次改动的主要验收：模拟器里每帧链**含**驱动 ACR 帧协调、模块与框架服务的那些服务，
    // 且撞内存的适配器每帧槽被挡在链外。没有这条，"链在优先级 3 被掐断"只体现在日志里。
    //
    // 断言的是**今天真实存在**的生产每帧服务（那条 web 覆盖层链的每帧服务已经不存在了——覆盖层随
    // WebView2/CefSharp 那条链一起拆掉，留着它只会让这条网对"框架服务整体消失"这种真回归失明；
    // 浮层的 `RotationOverlayRenderer` 是另一件事，它活着、优先级 7，这里不钉它是因为本环境里它被排除）。
    // `FrameworkDispatcher` 与 `TimerManager` 特意在列：它们各自有过"注册漏了、于是投递队列永不排空 /
    // 定时器永不触发"的真实历史（见 src/AEAssist4/Framework/AGENTS.md 与 src/AEAssist4/AGENTS.md）。
    [Fact]
    public void SimulatorFrameChainKeepsTheProductionServicesAndDropsTheSuppressedOne()
    {
        using var provider = BuildSimulatorServices(new SimulatedCombatWorld());

        var chain = App.CollectUpdates(
            provider.GetServices<IFrameworkUpdate>(),
            provider.GetServices<IFrameworkUpdateSuppression>());
        var types = chain.Select(update => update.GetType().Name).ToHashSet();

        Assert.Contains("CombatRoutineFrameCoordinator", types);
        Assert.Contains("ModuleManager", types);
        Assert.Contains("FrameworkDispatcher", types);
        Assert.Contains("TimerManager", types);
        Assert.DoesNotContain("MemApiAction", types);
        // 剔除不该打乱优先级顺序。
        Assert.Equal(chain.OrderBy(update => update.Priority), chain);
    }

    /// <summary>把表应用到一个空容器上，读回它实际注册了哪些服务类型。</summary>
    private static HashSet<Type> RegisteredServiceTypes()
    {
        var services = new ServiceCollection();
        SimulatorEnvironment.Apply(services, new SimulatedCombatWorld());

        // **全部**描述符，不做前缀过滤：这个集合是空的 + 一次 Apply，所以里面每一条都出自三张表，
        // 过滤本来就是多余的。曾经这里按 `IMemApi` 前缀筛，于是 `ITargetFacts`——那一轮唯一新加的
        // 接口——掉在视野外，它没被注册了整整一轮都没人发现。
        return services.Select(descriptor => descriptor.ServiceType).ToHashSet();
    }
}
