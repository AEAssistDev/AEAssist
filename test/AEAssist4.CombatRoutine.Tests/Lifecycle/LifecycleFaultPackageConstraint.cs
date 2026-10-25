using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Tests;

// `LifecycleFaultPackage` 类头第 1 条约束的可执行版本：**本程序集里恰好一个 `IRoutinePackage` 实现**。
//
// 为什么需要它：`TestPackage` 把**整个测试程序集**改名铺成 ACR 目录里的 `<目录名>.dll`，于是"程序集里
// 有几个 `IRoutinePackage` 实现"直接决定这个包能不能被加载起来。而宿主那条判据是 `entryTypes.Length == 1`
// （`RotationManager.cs:282-285`），不满足时只报 `InvalidEntry`——那句话既不说"多了哪几个类型"，也不说
// "有人往测试程序集里加了个假包"，而它会在**碰任何包代码之前**就抛出，所以包内部再断言也没有机会执行。
//
// 所以这条检查必须由测试侧在对的地方喊出来：`ProductionAcceptanceTests.RotationManagerFixture.InstallLifecycleFaultPackage`
// 在铺包之前调一次。这样"多了一个实现"当场变成一条点名类型与个数的失败，而不是一个指向宿主的 `InvalidEntry`。
//
// 扫描口径照抄宿主：非抽象、非接口、可赋值给 `IRoutinePackage` 的具体类型。
public static class LifecycleFaultPackageConstraint
{
    /// <summary>断言测试程序集里恰好一个 `IRoutinePackage` 实现；不满足时抛出点名类型的异常。</summary>
    public static void EnsureSingleImplementation()
    {
        // `typeof(...).Assembly` 是**测试运行器加载的那一份**（Default ALC）——它与被铺进 ACR 目录的那份
        // 是同一个文件的两次读入，类型集合因此完全一致；用测试这一份只是因为它此刻一定已经加载好了。
        var assembly = typeof(LifecycleFaultPackage).Assembly;
        var implementations = assembly.GetTypes()
            .Where(type => !type.IsAbstract && !type.IsInterface && typeof(IRoutinePackage).IsAssignableFrom(type))
            .Select(type => type.FullName ?? type.Name)
            .ToArray();
        if (implementations.Length == 1)
            return;

        // 消息用英文：它是技术诊断，可能出现在日志或测试输出里。
        throw new InvalidOperationException(
            $"The test assembly {assembly.GetName().Name} must contain exactly one IRoutinePackage implementation, "
            + $"because this same assembly is copied into the ACR folder as the package entry assembly and the host "
            + $"requires exactly one (RotationManager.cs:282-285). Found {implementations.Length}: "
            + $"{string.Join(", ", implementations)}. Remove the extra implementation instead of debugging the "
            + $"InvalidEntry load failure it causes.");
    }
}
