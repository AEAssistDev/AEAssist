using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.Jobs;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 验证职业事实哈希与 ACR 在可回收 Core 上下文中的职业类型身份。
public sealed class JobFactsBoundaryTests
{
    [Fact]
    public void JobFactsHasherProducesDeterministicSha256Hex()
    {
        var catalog = new AEAssist4.CombatRoutine.Contracts.ActionCatalog([
            new(new("sample-gcd"), AEAssist4.CombatRoutine.Contracts.ActionKind.Gcd, 100, AEAssist4.CombatRoutine.Contracts.ActionTargetCompatibility.Hostile, false),
        ]);
        var modifiers = new[]
        {
            new SimulatedDamageModifier(200, SimulatedDamageSide.Player, 1.1f),
        };
        var timing = new JobWorldTiming { HasteStatusId = 300, HasteMultiplier = 0.8f };
        IReadOnlyList<SimulatedActionSpec> ForLevel(byte level) =>
        [
            SimulatedActionSpec.Gcd(100) with
            {
                Level = level,
                Potency = 300,
                Preconditions = [SimulatedActionCondition.OwnsStatus(200)],
                AppliedStatuses = [new SimulatedAppliedStatus(201, 15_000)],
                ConsumedStatuses = [200],
            },
        ];

        var first = JobFactsHasher.ComputeHash(typeof(SampleFacts), catalog, modifiers, timing, ForLevel);
        var second = JobFactsHasher.ComputeHash(typeof(SampleFacts), catalog, modifiers, timing, ForLevel);

        Assert.Equal(64, first.Length);
        Assert.Equal(first, second);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    private static class SampleFacts
    {
        public const string FactsHash = "ignored";
        public const int SampleConstant = 42;
    }

    [Fact]
    public void PackageResolvesTheJobDefinitionAbiFromItsOwnColdCoreContext()
    {
        var abi = typeof(IJobDefinition).Assembly;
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
