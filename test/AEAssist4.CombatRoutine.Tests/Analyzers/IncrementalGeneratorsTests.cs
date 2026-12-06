using System.Linq;
using AEAssist4.Analyzers;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Analyzers;

/// <summary>
/// 验证 3 个增量源生成器的代码产出准确性、边界安全性与增量缓存命中（IncrementalStepRunReason.Cached）。
/// </summary>
public sealed class IncrementalGeneratorsTests
{
    [Fact]
    public void DalamudHostServiceGenerator_SkipsNonNamedPropertyTypesAndCachesOnUnrelatedEdit()
    {
        const string source = """
            namespace Sample.Services
            {
                public interface IChat { }
            }

            namespace AEAssist4
            {
                public interface IDalamudHost
                {
                    Sample.Services.IChat Chat { get; }
                    string[] IgnoredArray { get; }
                }
            }
            """;

        var compilation = AnalyzerTestHarness.CreateCompilation(source);
        var (_, _, result) = AnalyzerTestHarness.RunGenerator(new DalamudHostServiceGenerator(), compilation);

        Assert.Empty(result.Diagnostics);
        var generated = Assert.Single(result.GeneratedTrees).GetText(TestContext.Current.CancellationToken).ToString();
        Assert.Contains("services.AddSingleton<IChat>(sp => sp.GetRequiredService<IDalamudHost>().Chat);", generated);
        Assert.DoesNotContain("IgnoredArray", generated);

        AnalyzerTestHarness.AssertOutputCachedOnUnrelatedEdit(
            new DalamudHostServiceGenerator(),
            source,
            "namespace Unrelated { public sealed class Dummy { } }");
    }

    [Fact]
    public void ServiceRegistrationGenerator_EmitsNestedAndFrameworkUpdateServicesAndCaches()
    {
        const string source = """
            using System;

            namespace AEAssist4.Framework.Di
            {
                [AttributeUsage(AttributeTargets.Class)]
                public sealed class ServiceAttribute : Attribute
                {
                    public ServiceAttribute() { }
                    public ServiceAttribute(Type serviceType) { }
                }
            }

            namespace AEAssist4.Framework.Lifecycle
            {
                public interface IFrameworkUpdate { }
            }

            namespace Sample.App
            {
                using AEAssist4.Framework.Di;
                using AEAssist4.Framework.Lifecycle;

                public interface IFoo { }

                public static class Outer
                {
                    [Service(typeof(IFoo))]
                    public sealed class NestedUpdater : IFoo, IFrameworkUpdate { }
                }
            }
            """;

        var compilation = AnalyzerTestHarness.CreateCompilation(source);
        var (_, _, result) = AnalyzerTestHarness.RunGenerator(new ServiceRegistrationGenerator(), compilation);

        Assert.Empty(result.Diagnostics);
        var generated = Assert.Single(result.GeneratedTrees).GetText(TestContext.Current.CancellationToken).ToString();
        Assert.Contains("services.AddSingleton<Outer.NestedUpdater>();", generated);
        Assert.Contains("services.AddSingleton<IFoo>(static sp => sp.GetRequiredService<Outer.NestedUpdater>());", generated);
        Assert.Contains("TryAddEnumerable", generated);

        AnalyzerTestHarness.AssertOutputCachedOnUnrelatedEdit(
            new ServiceRegistrationGenerator(),
            source,
            "namespace Unrelated { public sealed class Dummy { } }");
    }

    [Fact]
    public void ModuleStartupGenerator_DistinguishesDirectModuleAndStartupAndCaches()
    {
        const string source = """
            using System;

            namespace AEAssist4.Framework.Modules
            {
                [AttributeUsage(AttributeTargets.Class)]
                public sealed class ModuleAttribute : Attribute { }

                public interface IModule { }

                public interface IModuleStartup { }
            }

            namespace Sample.Modules
            {
                using AEAssist4.Framework.Modules;

                [Module]
                public sealed class SimpleModule : IModule { }

                [Module]
                public sealed class ComplexStartup : IModuleStartup { }
            }
            """;

        var compilation = AnalyzerTestHarness.CreateCompilation(source);
        var (_, _, result) = AnalyzerTestHarness.RunGenerator(new ModuleStartupGenerator(), compilation);

        Assert.Empty(result.Diagnostics);
        var generated = Assert.Single(result.GeneratedTrees).GetText(TestContext.Current.CancellationToken).ToString();
        Assert.Contains("services.AddSingleton<IModule, SimpleModule>();", generated);
        Assert.Contains("new ComplexStartup().ConfigureServices(services);", generated);

        AnalyzerTestHarness.AssertOutputCachedOnUnrelatedEdit(
            new ModuleStartupGenerator(),
            source,
            "namespace Unrelated { public sealed class Dummy { } }");
    }
}
