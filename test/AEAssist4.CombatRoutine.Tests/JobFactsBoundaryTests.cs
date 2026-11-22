using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.JobPack;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 职业包在冷启动的 Core 上下文里解析宿主 ABI：Core 可能整包装在可回收 ALC（不在 Default），
/// 入口包必须回到 Core 的上下文取同一份 <c>IJobPack</c> 类型身份，否则进程里会出现两份。
/// </summary>
public sealed class JobFactsBoundaryTests
{
    // 冷启动：Core 可能整个装在一个可回收 ALC 里（不在 Default）。此时入口包的依赖必须回到
    // Core 的上下文解析同一份，否则进程里会出现两份 `IJobPack`/职业包类型身份。
    [Fact]
    public void PackageResolvesTheJobPackAbiFromItsOwnColdCoreContext()
    {
        var abi = typeof(IJobPack).Assembly;
        using var directory = new TemporaryDirectory();
        var entryPath = Path.Combine(directory.Path, "TestPackage.dll");
        File.Copy(typeof(JobFactsBoundaryTests).Assembly.Location, entryPath);

        var coreContext = new IsolatedCoreContext(abi.Location);
        try
        {
            using var stream = File.OpenRead(typeof(PackageAssemblyLoadContext).Assembly.Location);
            var core = coreContext.LoadFromStream(stream);
            var sessionType = core.GetType(typeof(PackageSessionKey).FullName!, throwOnError: true)!;
            var session = sessionType.GetMethod(nameof(PackageSessionKey.Create))!.Invoke(null, ["test"]);
            var packageType = core.GetType(typeof(PackageAssemblyLoadContext).FullName!, throwOnError: true)!;
            var package = (AssemblyLoadContext)Activator.CreateInstance(packageType, entryPath, session)!;
            try
            {
                var abiName = abi.GetName();
                Assert.DoesNotContain(coreContext.Assemblies, assembly => assembly.GetName().Name == abiName.Name);
                var resolved = package.LoadFromAssemblyName(abiName);
                Assert.Same(coreContext, AssemblyLoadContext.GetLoadContext(resolved));
            }
            finally { package.Unload(); }
        }
        finally { coreContext.Unload(); }
    }

    // 模拟独立的 Core 加载上下文，让测试进程里那份 ABI 副本不能替代 Core 的依赖。
    private sealed class IsolatedCoreContext(string abiPath) : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name != Path.GetFileNameWithoutExtension(abiPath))
                return null;

            using var stream = File.OpenRead(abiPath);
            return LoadFromStream(stream);
        }
    }
}
