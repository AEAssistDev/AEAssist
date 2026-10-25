using AEAssist4.CombatRoutine.Contracts;


namespace AEAssist4.CombatRoutine.Tests;

// 测试专用的"作者生命周期回调会抛"的 ACR 包入口。
//
// 为什么它住在测试程序集里：这一层要的断言（selection 失败、不持久化、日志里看得见）只有在真
// `RotationManager` + 真 `PackageAssemblyLoadContext` 下才给得出，而全仓唯一的真包（`AEAssist.ACR.BardAI`）
// 也不声明会抛的 `OnEnter`。宿主对入口程序集只有
// 一个要求：一个 DLL 里**恰好**一个 `IRoutinePackage` 实现（`RotationManager.TryCreateCandidate`）。
// 所以测试把**测试程序集自己**改名铺成 `<目录名>.dll`（`TestPackage.InstallEntryAssemblyOnlyInto`）。
//
// 两条约束因此必须守住：
// 1) **本程序集里只能有这一个 `IRoutinePackage` 实现**——多一个就是 `entryTypes.Length != 1`，
//    整个目录这轮缺席（`RotationManager.cs:282-285` 的 `InvalidEntry` 分支），失败信息只说"入口不是恰好一个"，
//    跟"谁多了一个假包"毫无关系。所以这条约束**有断言**，但不在这里：那条判据在碰任何包代码之前就抛，
//    包内部再写也没机会执行。断言在 `LifecycleFaultPackageConstraint`，由
//    `RotationManagerFixture.InstallLifecycleFaultPackage` 在铺包之前调一次，当场报出类型与个数。
// 2) 这里跑的是**包 ALC 里的另一份程序集拷贝**，测试那一份的静态字段它看不见。所以模式经环境变量进、
//    观测经文件出——两者都是进程级的，跨 ALC 有效。机制与实测原文见
//    `ProductionAcceptanceTests.TheLifecycleFaultPackageRunsInACollectiblePackageAlcCopy`：入口程序集走
//    `LoadFromStream`，而**流加载出来的程序集属于发起它的那个 ALC**，所以包 ALC 里的是新建的一份
//    （`sameAsTest=False`），不是 `PackageAssemblyLoadContext.Load` 解析进来的。
//
// 这个类**不是产品代码**，也不该被当成"最小 ACR 示例"。
public sealed class LifecycleFaultPackage : IRoutinePackage
{
    /// <summary>`OnEnter` 的模式：等于 <see cref="ThrowMode"/> 时抛异常，其余（含未设置）正常返回。</summary>
    public const string EnterModeVariable = "AEASSIST_TEST_LIFECYCLE_ENTER_MODE";
    /// <summary>`OnExit` 的模式：等于 <see cref="ThrowMode"/> 时抛异常，其余（含未设置）正常返回。</summary>
    public const string ExitModeVariable = "AEASSIST_TEST_LIFECYCLE_EXIT_MODE";
    /// <summary>标记文件路径：每个被投递的时机往它追加一行（`enter` / `exit`），用来数"投了几次"。</summary>
    public const string MarkerVariable = "AEASSIST_TEST_LIFECYCLE_MARKER";
    /// <summary>`OnEnter` 的 fault 种类：等于 <see cref="SettingFaultMode"/> 时抛 <see cref="SettingAccessException"/>，否则抛 <see cref="EnterFaultException"/>。</summary>
    public const string EnterFaultVariable = "AEASSIST_TEST_LIFECYCLE_ENTER_FAULT";
    /// <summary>模式值：抛异常（两个时机各一个异常类型）。</summary>
    public const string ThrowMode = "throw";
    /// <summary>模式值：`OnEnter` 抛 <see cref="SettingAccessException"/>——作者 fault 的唯一真实形状（读设置写错）。</summary>
    public const string SettingFaultMode = "setting";
    /// <summary>读到但没声明过的设置 key（`SettingAccessException` 的原文里会带上它）。</summary>
    public const string UndeclaredSettingKey = "lifecycle.undeclared";
    /// <summary>本包唯一 rotation 的 id。</summary>
    public const string RotationIdValue = "fault.lifecycle";

    public PackageId PackageId => new("AEAssist4.Tests.LifecycleFaultPackage");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        // 职业写诗人：夹具的 `CurrentJob` 默认未知（不过滤），显式设成诗人时也不该被职业闸拒掉——
        // 这条测试要看的失败原因只能是作者回调抛异常。
        new(new RotationId(RotationIdValue), "Lifecycle Fault", "Tests", [JobId.Bard])
    ];

    public Rotation CreateRotation(RotationId rotationId)
    {
        // 铺包之前先验约束：多一个实现时，报出来的必须是"谁多了"（`LifecycleFaultPackageConstraint`），
        // 不是宿主的 `InvalidEntry`——那条判据在碰任何包代码之前就抛，包内部再断言也没机会执行。
        LifecycleFaultPackageConstraint.EnsureSingleImplementation();
        return rotationId.Value switch
        {
            // 返回的是**未冻结**的 builder：冻结是宿主的事（`RotationManager.TryCreateCandidate` 里
            // 调 `rotation.Freeze()`），作者的 `CreateRotation` 只负责把链条接好。
            RotationIdValue => Rotation.Create()
                // 宿主不要求 catalog 非空，但要求至少一条 resolver（`ValidateRegistrations`），
                // 所以这里声明一条永远不决策的守卫，让这个包在"回调不抛"时是一个合法可运行的 rotation。
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .OnEnter(_ => { Mark("enter"); Fail(EnterModeVariable, EnterFaultVariable, static () => new EnterFaultException()); })
                .OnExit(_ => { Mark("exit"); Fail(ExitModeVariable, null, static () => new ExitFaultException()); }),
            _ => throw new ArgumentOutOfRangeException(nameof(rotationId))
        };
    }

    // 类头第 1 条约束的可执行版本在 `LifecycleFaultPackageConstraint`（铺包前由夹具调用）：
    // 放在包内没有意义——宿主的 `entryTypes.Length != 1` 判据在 `CreateRotation` 之前就抛了。

    // 先记标记再抛：这样"投递发生了但回调炸了"与"投递根本没发生"在文件里是两种不同的读法。
    private static void Mark(string step)
    {
        var path = Environment.GetEnvironmentVariable(MarkerVariable);
        if (!string.IsNullOrEmpty(path))
            File.AppendAllText(path, step + Environment.NewLine);
    }

    private static void Fail(string variable, string? kindVariable, Func<Exception> fault)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(variable), ThrowMode, StringComparison.Ordinal))
            return;
        // 两种 fault：`setting` 走 `SettingAccessException`（作者读设置写错，宿主据此停用该 rotation），
        // 其余一律普通异常。这条区分是必需的——`Observe` 只对前者置 `Faulted`，而"停用之后
        // 那次补偿 Exit 还投不投"正是两条测试的分界。
        if (string.Equals(Environment.GetEnvironmentVariable(kindVariable ?? string.Empty), SettingFaultMode, StringComparison.Ordinal))
            throw new SettingAccessException(UndeclaredSettingKey, SettingValueKind.Bool, null);
        throw fault();
    }

    // 两个时机各一个异常类型：日志断言要能分辨"哪一次投递炸了"，
    // 用一个类型 + 消息的话，两条 Warning 长得一样，测不出"原始 fault 没被清理 fault 顶掉"。
    /// <summary>`OnEnter` 抛出的异常（类型名会被断言）。</summary>
    public sealed class EnterFaultException : Exception
    {
        public EnterFaultException() : base("the author OnEnter callback faulted on purpose") { }
    }

    /// <summary>`OnExit` 抛出的异常（类型名会被断言）。</summary>
    public sealed class ExitFaultException : Exception
    {
        public ExitFaultException() : base("the author OnExit callback faulted on purpose") { }
    }
}
