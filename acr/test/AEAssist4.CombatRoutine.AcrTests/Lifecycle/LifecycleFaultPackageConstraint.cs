using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Tests;

// `TestPackage` 按 `<目录名>.dll` 把整个测试程序集铺成入口，宿主判据是 `entryTypes.Length == 1`
// （见 `RotationManager`）。不满足时宿主在触碰包代码前直接报 `InvalidEntry`，
// 因此由夹具在铺包前校验并点名多余类型。扫描口径与宿主一致：非抽象、非接口且实现 `IRoutinePackage`。
public static class LifecycleFaultPackageConstraint
{
    /// <summary>断言测试程序集里恰好一个 `IRoutinePackage` 实现；不满足时抛出点名类型的异常。</summary>
    public static void EnsureSingleImplementation()
    {
        // 用测试运行器加载的这一份（Default ALC）：它与被铺进 ACR 目录的那份是同一文件的两次读入，类型集合一致。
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
