using System.Reflection;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// ContractsAbiPhaseOne相关测试。
public sealed class ContractsAbiPhaseOneTests
{

    // 帧的大小上界。2026-09-27 把 20 个职业的量谱加进载荷之后实测 1232 字节（不含量谱时 832），
    // 载荷本身 440 字节（不含量谱时 40）——那不是免费的：每次发布、每次回调视图刷新都要多拷这些字节。
    // 换来的是"载荷是闭合联合，读不出别的职业的值"，而手工重叠的联合体会把这个保证换掉。
    // 抬这个预算需要一次明确的决定，别让"顺手加个字段"悄悄把它推上去。
    //
    // 2026-11-08 → 1288：目标选择把两份借用分区挂上帧，共 40 字节——敌对列表快照
    // （Availability 1 + ReadOnlyMemory 16，按 8 字节对齐占 24）给"列表成员"这条规则提供事实，
    // 视线拒绝快照（ReadOnlyMemory 16）给"刚被 562 挡过的目标"提供事实。两者都是**借用**内存，
    // 不拷列表本身（最多 32 项 × 12 字节留在发布器的轮换缓冲里）。
    [Fact]
    public void CombatFrameStaysWithinItsSizeBudget()
    {
        Assert.True(System.Runtime.CompilerServices.Unsafe.SizeOf<CombatFrame>() <= 1344,
            $"CombatFrame 已经涨到 {System.Runtime.CompilerServices.Unsafe.SizeOf<CombatFrame>()} 字节；要抬预算先说明为什么必须付这个字节数");
    }

    [Fact]
    public void PublicSurfaceIsPureValueAndContainsExactCallbacks()
    {
        Assert.DoesNotContain(typeof(IRoutinePackage).Assembly.GetExportedTypes(), type => type.Name.Contains("PackageRotation", StringComparison.Ordinal));
        Assert.True(typeof(Rotation).IsSealed);
        Assert.Equal(typeof(ResolverResult), typeof(ResolverCallback).GetMethod("Invoke")!.ReturnType);
        Assert.Equal(typeof(PlanStepResult), typeof(PlanStepCallback).GetMethod("Invoke")!.ReturnType);
        Assert.Equal(typeof(NamedCommandResult), typeof(NamedCommandCallback).GetMethod("Invoke")!.ReturnType);
        // v12：生命周期拆成两个按时机的 delegate。这里连参数表一起钉住——只断言返回类型的话，
        // "通知收帧、更新不收帧"这个拆分本身没有网。
        Assert.Equal(typeof(void), typeof(LifecycleNoticeCallback).GetMethod("Invoke")!.ReturnType);
        Assert.Equal(typeof(void), typeof(LifecycleUpdateCallback).GetMethod("Invoke")!.ReturnType);
        var noticeParameters = typeof(LifecycleNoticeCallback).GetMethod("Invoke")!.GetParameters();
        Assert.Single(noticeParameters);
        Assert.Equal(typeof(ILifecycleContext), noticeParameters[0].ParameterType);
        var updateParameters = typeof(LifecycleUpdateCallback).GetMethod("Invoke")!.GetParameters();
        Assert.Equal(2, updateParameters.Length);
        Assert.Equal(typeof(ICombatFrame), updateParameters[0].ParameterType);
        Assert.Equal(typeof(ILifecycleContext), updateParameters[1].ParameterType);
        Assert.Equal(typeof(void), typeof(ExecutionEventCallback).GetMethod("Invoke")!.ReturnType);
        Assert.DoesNotContain(typeof(IRoutinePackage).Assembly.GetReferencedAssemblies(), name => name.Name!.Contains("ImGui", StringComparison.OrdinalIgnoreCase));
        Assert.Null(typeof(IRoutinePackage).Assembly.GetType("AEAssist4.CombatRoutine.Contracts." + "IAcr" + "UiContext"));
        Assert.Null(typeof(IRoutinePackage).Assembly.GetType("AEAssist4.CombatRoutine.Contracts.AcrUiMode"));
        // v12 删掉的旧表面必须彻底消失：留着会让作者以为还能用枚举 + 单回调派发。
        Assert.Null(typeof(IRoutinePackage).Assembly.GetType("AEAssist4.CombatRoutine.Contracts.LifecycleEvent"));
        Assert.Null(typeof(IRoutinePackage).Assembly.GetType("AEAssist4.CombatRoutine.Contracts.LifecycleEventKind"));
        Assert.Null(typeof(IRoutinePackage).Assembly.GetType("AEAssist4.CombatRoutine.Contracts.LifecycleCallback"));
    }

    [Fact]
    public void CustomUiTabContextExposesTextResolutionOnly()
    {
        // custom tab 能拿到的宿主能力是故意封死的：只有"按文本 id 取显示文案"两条重载。
        // 这条是那条边界的网——往它上面挂 renderer、宿主服务、帧或动作提交，这里就红。
        var contract = typeof(ICustomUiTabContext);
        Assert.True(contract.IsInterface);
        var members = contract.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.Equal(2, members.Length);
        Assert.All(members, member => Assert.Equal("Resolve", member.Name));
        Assert.All(members.OfType<MethodInfo>(), method => Assert.Equal(typeof(string), method.ReturnType));

        // tab 入口只收这个 context，不额外传别的东西进来、也不返回值。
        var draw = typeof(ICustomUiTab).GetMethod(nameof(ICustomUiTab.Draw))!;
        Assert.Equal(typeof(void), draw.ReturnType);
        Assert.Equal([typeof(ICustomUiTabContext)], draw.GetParameters().Select(parameter => parameter.ParameterType));
    }

    [Fact]
    public void CallbackContextCarriesInvocationSnapshot()
    {
        var context = new ResolverContext(1, new(new(new("package"), new("rotation")), InvocationKind.Resolver, "resolver"));
        Assert.Equal(InvocationKind.Resolver, context.Invocation.Kind);
        Assert.Equal(1, context.ExecutionEpoch);
    }

    [Fact]
    public void ContractsSurfaceHasNoMemberNamedSessionId()
    {
        // 「哪一次加载」这个概念已经从 Contracts 里删掉了；只有 RuntimeSessionId（游戏运行期会话）还在。
        var names = typeof(IRoutinePackage).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Select(member => member.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // 先证明这次反射真的扫到了成员、也真的撞上了白名单里的名字，否则下面的断言等于没写。
        Assert.Contains("RuntimeSessionId", names);
        Assert.DoesNotContain(names, name => name.Contains("SessionId", StringComparison.Ordinal) && !name.Contains("RuntimeSessionId", StringComparison.Ordinal));
    }

    [Fact]
    public void AttemptStateMachineHasSubmittedAndExactlyFourTerminals()
    {
        var terminals = Enum.GetValues<ActionAttemptState>().Where(value => value != ActionAttemptState.Submitted).ToArray();
        Assert.Equal([ActionAttemptState.Confirmed, ActionAttemptState.Rejected, ActionAttemptState.TimedOut, ActionAttemptState.Cancelled], terminals);
    }

    [Fact]
    public void V4SurfaceUsesExplicitUnitsAvailabilityAndStableIdentities()
    {
        Assert.Equal(new Version(4, 0, 0, 0), typeof(IRoutinePackage).Assembly.GetName().Version);
        Assert.Contains(typeof(CombatFrameHeader).GetProperties(), property => property.Name == "SampledAtMs" && property.PropertyType == typeof(long));
        Assert.All(typeof(ExecutionWindow).GetProperties().Where(property => property.Name.EndsWith("Ms", StringComparison.Ordinal)), property => Assert.True(property.PropertyType == typeof(long?) || property.PropertyType == typeof(long)));
        Assert.Contains(typeof(CallbackContext).GetProperties(), property => property.Name == "Invocation" && property.PropertyType == typeof(InvocationIdentity));
        Assert.Contains(typeof(ActionIntent).GetProperties(), property => property.Name == "ActionKey" && property.PropertyType == typeof(ActionCatalogKey));
        Assert.Contains(typeof(AEAssist4.CombatRoutine.Contracts.CombatFrame).GetProperties(), property => property.Name == "JobGauge" && Nullable.GetUnderlyingType(property.PropertyType) == typeof(JobGaugePayload));
        Assert.Contains(typeof(AEAssist4.CombatRoutine.Contracts.CombatFrame).GetProperties(), property => property.Name == "ExecutionHistory" && property.PropertyType == typeof(ExecutionHistory));
        Assert.Equal([PlanStepOutcome.Wait, PlanStepOutcome.Execute, PlanStepOutcome.Complete, PlanStepOutcome.Skip, PlanStepOutcome.Abort], Enum.GetValues<PlanStepOutcome>());
        Assert.Null(typeof(IRoutinePackage).Assembly.GetType("AEAssist4.CombatRoutine.Contracts.PlanStep"));
        Assert.Null(typeof(IRoutinePackage).Assembly.GetType("AEAssist4.CombatRoutine.Contracts.ActionIdentityKind"));
        Assert.Contains(typeof(PriorityRequestHistory).GetProperties(), property => property.Name == "Entries");
    }

    [Fact]
    public void EveryAppDeclarationKindHasAStableRotationScopedIdentity()
    {
        var rotation = new RotationIdentity(new("package"), new("rotation"));
        var kinds = new[] { InvocationKind.Resolver, InvocationKind.NamedCommand, InvocationKind.Plan, InvocationKind.PlanStep, InvocationKind.PriorityRequestSource, InvocationKind.Hotkey, InvocationKind.Timeline, InvocationKind.Lifecycle, InvocationKind.Update, InvocationKind.ExecutionEvent };
        var identities = kinds.Select(kind => new InvocationIdentity(rotation, kind, "stable-key")).ToArray();

        Assert.Equal(kinds.Length, identities.Distinct().Count());
        Assert.All(identities, identity => Assert.Equal(rotation, identity.Rotation));
        Assert.Equal(typeof(InvocationIdentity), typeof(LifecycleContext).GetProperty(nameof(CallbackContext.Invocation))!.PropertyType);
        Assert.Equal(typeof(InvocationIdentity), typeof(ExecutionEventContext).GetProperty(nameof(CallbackContext.Invocation))!.PropertyType);
        Assert.Equal(typeof(RequestId), typeof(PriorityRequestResult).GetProperty(nameof(PriorityRequestResult.RequestId))!.PropertyType.GetGenericArguments().Single());
    }
}
