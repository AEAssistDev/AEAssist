using Microsoft.CodeAnalysis;
using Xunit;

namespace AEAssist4.Analyzers.Tests;

/// <summary>
/// 三个源生成器的行为网。每条都**直接断言那个构造**（不断言整份快照）——
/// 快照一旦被 bless 就永远绿，比不出"这个分支从来没执行过"，而缺陷 #1 正是这样活了很久。
/// 每条测试的注释里写清"什么改动会让它变红"。
/// </summary>
public sealed class GeneratorTests
{
    // ================= ModuleStartupGenerator =================

    /// <summary>
    /// 缺陷 #1 的回归网：<c>[Module]</c> 标在 <c>IModuleStartup</c> 实现类上时，
    /// 生成器必须调它的 <c>ConfigureServices</c>。
    ///
    /// <para><b>什么改动会让它变红</b>：<c>ModuleStartupGenerator.cs:27</c> 的
    /// <c>IModuleStartupFqn</c> 一旦缺 <c>global::</c> 前缀，line 47 与
    /// <c>ToDisplayString(FullyQualifiedFormat)</c> 的比较恒 false，<c>IsDirectModule</c> 被误判成
    /// true，生成的就是 <c>AddSingleton&lt;IModule, ComplexModule&gt;</c>——两条断言同时红。
    /// 这是"文档描述的复杂模块路径从未执行过"的唯一判据。</para>
    /// </summary>
    [Fact]
    public void ModuleStartupGeneratorEmitsConfigureServicesForIModuleStartup()
    {
        const string Source = """
            namespace Sample
            {
                // 复杂模块：标了 [Module] 并且实现 IModuleStartup，要注册自己额外的服务
                [AEAssist4.Framework.Modules.Module]
                public sealed class ComplexModule : AEAssist4.Framework.Modules.IModuleStartup
                {
                    public void ConfigureServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services) { }
                }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ModuleStartupGenerator());

        var text = run.GeneratedText("GeneratedModuleStartups.g.cs");

        Assert.NotNull(text);
        Assert.Contains("new ComplexModule().ConfigureServices(services);", text, StringComparison.Ordinal);

        // 反向钉子：走错分支会生成这一行。没有它，"两种都生成"也能过。
        Assert.DoesNotContain("AddSingleton<IModule, ComplexModule>", text, StringComparison.Ordinal);

        Assert.Empty(run.OutputCompileErrors());
    }

    /// <summary>
    /// 简单模块（只实现 <c>IModule</c>）必须走 <c>AddSingleton&lt;IModule, T&gt;</c> 这条路。
    ///
    /// <para><b>什么改动会让它变红</b>：把 line 45 以前的判据反过来（例如 <c>IsDirectModule</c>
    /// 恒为 false），生成物会变成 <c>new SimpleModule().ConfigureServices(...)</c>——
    /// 而 <c>IModule</c> 上根本没有这个方法。这条与上一条互为反向钉子：
    /// 只留一条的话，"恒 true"或"恒 false"都能骗过它。</para>
    /// </summary>
    [Fact]
    public void ModuleStartupGeneratorRegistersDirectModuleAsSingleton()
    {
        const string Source = """
            namespace Sample
            {
                [AEAssist4.Framework.Modules.Module]
                public sealed class SimpleModule : AEAssist4.Framework.Modules.IModule
                {
                }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ModuleStartupGenerator());

        var text = run.GeneratedText("GeneratedModuleStartups.g.cs");

        Assert.NotNull(text);
        Assert.Contains("services.AddSingleton<IModule, SimpleModule>();", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfigureServices", text, StringComparison.Ordinal);

        Assert.Empty(run.OutputCompileErrors());
    }

    /// <summary>
    /// 两种模块同时存在时必须**各走各的分支**。这一条专抓"所有模块都走同一个分支"这类
    /// 整体性误判——上一对用例各只有一个模块，看不出混淆。
    /// </summary>
    [Fact]
    public void ModuleStartupGeneratorKeepsBothBranchesDistinct()
    {
        const string Source = """
            namespace Sample
            {
                [AEAssist4.Framework.Modules.Module]
                public sealed class SimpleModule : AEAssist4.Framework.Modules.IModule
                {
                }

                [AEAssist4.Framework.Modules.Module]
                public sealed class ComplexModule : AEAssist4.Framework.Modules.IModuleStartup
                {
                    public void ConfigureServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services) { }
                }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ModuleStartupGenerator());

        var text = run.GeneratedText("GeneratedModuleStartups.g.cs");

        Assert.NotNull(text);
        Assert.Contains("services.AddSingleton<IModule, SimpleModule>();", text, StringComparison.Ordinal);
        Assert.Contains("new ComplexModule().ConfigureServices(services);", text, StringComparison.Ordinal);
        Assert.Empty(run.OutputCompileErrors());
    }

    /// <summary>
    /// 嵌套的 <c>[Module]</c> 也必须生成能编译的名字。
    /// <c>ModuleStartupGenerator</c> 有它**自己**的一份 <c>TypeName.From</c>（与
    /// <c>ServiceRegistrationGenerator</c> 那份是两处独立实现），所以缺陷 #2 的形状在这里
    /// 也得单独钉一遍——只修一处的话，这个模块类型会生成 CS0246。
    /// </summary>
    [Fact]
    public void ModuleStartupGeneratorHandlesNestedModuleTypes()
    {
        const string Source = """
            namespace Sample
            {
                public sealed class Outer
                {
                    [AEAssist4.Framework.Modules.Module]
                    public sealed class InnerModule : AEAssist4.Framework.Modules.IModule
                    {
                    }
                }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ModuleStartupGenerator());

        var text = run.GeneratedText("GeneratedModuleStartups.g.cs");

        Assert.NotNull(text);
        Assert.Contains("services.AddSingleton<IModule, Outer.InnerModule>();", text, StringComparison.Ordinal);
        Assert.Empty(run.OutputCompileErrors());
    }

    // ================= ServiceRegistrationGenerator =================

    /// <summary>
    /// 缺陷 #2 的回归网：嵌套的 <c>[Service]</c> 类型必须生成能编译的代码（带 <c>ContainingType</c>）。
    ///
    /// <para><b>什么改动会让它变红</b>：<c>ServiceRegistrationGenerator.cs</c> 的
    /// <c>TypeName.DisplayNameOf</c> 一旦回到 <c>symbol.Name</c>（简单名）并且不看
    /// <c>ContainingType</c>，生成的就是 <c>AddSingleton&lt;Inner&gt;()</c>——两条断言同时红，
    /// 且 <c>OutputCompileErrors()</c> 报 CS0246。作者那边没有任何提示，这正是这条缺陷的形状。</para>
    /// </summary>
    [Fact]
    public void ServiceGeneratorHandlesNestedTypes()
    {
        const string Source = """
            namespace Sample
            {
                public sealed class Outer
                {
                    // 嵌套的 [Service]：合法 C#，没人告诉作者"你的服务类嵌套了"会坏
                    [AEAssist4.Framework.Di.Service]
                    public sealed class Inner { }
                }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ServiceRegistrationGenerator());

        var text = run.GeneratedText("GeneratedRegistrations.g.cs");

        Assert.NotNull(text);

        // 生成物是 `using Sample;` + `AddSingleton<Outer.Inner>()`。
        Assert.Contains("AddSingleton<Outer.Inner>()", text, StringComparison.Ordinal);

        // 反向钉子：裸简单名就是缺陷形态。
        Assert.DoesNotContain("AddSingleton<Inner>()", text, StringComparison.Ordinal);

        // CS0246 就是这条缺陷的原始症状。空数组 = 生成的代码编得过。
        var errors = run.OutputCompileErrors();
        Assert.True(
            errors.IsEmpty,
            $"生成的代码编不过：{string.Join(" | ", errors.Select(e => e.ToString()))}\n--- 生成物 ---\n{text}");
    }

    /// <summary>
    /// 三层嵌套也必须逐层带全（`Outer.Middle.Inner`），而不是只带一层。
    ///
    /// <para><b>什么改动会让它红</b>：<c>DisplayNameOf</c> 改成"只取直接包含类型"
    /// （`symbol.ContainingType.Name + "." + symbol.Name`）——那对一层嵌套恰好正确，
    /// 对三层就产出 <c>Middle.Inner</c>，在命名空间层不存在 → CS0246。
    /// 这条测试的存在就是为了让"看起来对的一层实现"过不去。</para>
    /// </summary>
    [Fact]
    public void ServiceGeneratorHandlesDeeplyNestedTypes()
    {
        const string Source = """
            namespace Sample.Deep
            {
                public sealed class Outer
                {
                    public sealed class Middle
                    {
                        [AEAssist4.Framework.Di.Service]
                        public sealed class Inner { }
                    }
                }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ServiceRegistrationGenerator());

        var text = run.GeneratedText("GeneratedRegistrations.g.cs");

        Assert.NotNull(text);
        Assert.Contains("AddSingleton<Outer.Middle.Inner>()", text, StringComparison.Ordinal);

        // 命名空间取的是最外层类型所在的命名空间（实测 symbol.ContainingNamespace 对嵌套类型
        // 本来就返回它），所以 `using` 是 Sample.Deep 而不是别的。
        Assert.Contains("using Sample.Deep;", text, StringComparison.Ordinal);

        var errors = run.OutputCompileErrors();
        Assert.True(
            errors.IsEmpty,
            $"生成的代码编不过：{string.Join(" | ", errors.Select(e => e.ToString()))}\n--- 生成物 ---\n{text}");
    }

    /// <summary><c>[Service]</c>（不带类型）→ 按自身类型注册。</summary>
    [Fact]
    public void ServiceGeneratorRegistersSelfWhenNoServiceTypeIsDeclared()
    {
        const string Source = """
            namespace Sample
            {
                [AEAssist4.Framework.Di.Service]
                public sealed class PlainService { }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ServiceRegistrationGenerator());

        var text = run.GeneratedText("GeneratedRegistrations.g.cs");

        Assert.NotNull(text);
        Assert.Contains("services.AddSingleton<PlainService>();", text, StringComparison.Ordinal);
        Assert.Empty(run.OutputCompileErrors());
    }

    /// <summary>
    /// <c>[Service(typeof(IX))]</c> → 接口映射。
    ///
    /// <para><b>什么改动会让它红</b>：<c>ExtractService</c> 不再读
    /// <c>attr.ConstructorArguments[0]</c>，映射那一行就退化成按自身注册。</para>
    /// </summary>
    [Fact]
    public void ServiceGeneratorRegistersDeclaredInterfaceMapping()
    {
        const string Source = """
            namespace Sample
            {
                public interface IAdapter { }

                [AEAssist4.Framework.Di.Service(typeof(IAdapter))]
                public sealed class Adapter : IAdapter { }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ServiceRegistrationGenerator());

        var text = run.GeneratedText("GeneratedRegistrations.g.cs");

        Assert.NotNull(text);
        Assert.Contains("services.AddSingleton<IAdapter, Adapter>();", text, StringComparison.Ordinal);
        Assert.DoesNotContain("services.AddSingleton<Adapter>();", text, StringComparison.Ordinal);
        Assert.Empty(run.OutputCompileErrors());
    }

    /// <summary>
    /// 实现了 <c>IFrameworkUpdate</c> 的 <c>[Service]</c> 类会被**额外**补一条
    /// <c>TryAddEnumerable</c>，且工厂解析的是已注册的那个单例（不是 <c>new</c>）。
    ///
    /// <para>这条钉的是本仓最容易静默失效的那一层：漏掉这条注册，服务照样能注入、能解析，
    /// 只是 <c>OnFrameworkUpdate</c> 一次都不跑。<b>什么改动会让它红</b>：删掉
    /// <c>EmitFrameworkUpdate</c> 的调用、或把工厂从 <c>GetRequiredService</c> 改成 <c>new</c>
    /// （后者会构造出第二个实例——那些类在构造里订阅事件，多一个实例就是多一次订阅）。</para>
    /// </summary>
    [Fact]
    public void ServiceGeneratorAddsFrameworkUpdateEnumerableRegistration()
    {
        const string Source = """
            namespace Sample
            {
                [AEAssist4.Framework.Di.Service]
                public sealed class UpdateService : AEAssist4.Framework.Lifecycle.IFrameworkUpdate
                {
                    public int Priority => 10;

                    public void OnFrameworkUpdate() { }
                }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ServiceRegistrationGenerator());

        var text = run.GeneratedText("GeneratedRegistrations.g.cs");

        Assert.NotNull(text);
        Assert.Contains("services.AddSingleton<UpdateService>();", text, StringComparison.Ordinal);
        Assert.Contains(
            "services.TryAddEnumerable(global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<global::AEAssist4.Framework.Lifecycle.IFrameworkUpdate, UpdateService>(static sp => sp.GetRequiredService<UpdateService>()));",
            text,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// 产出必须对**源文件顺序**不敏感（按 FQN 排序）。
    ///
    /// <para><b>什么改动会让它红</b>：把 <c>ServiceRegistrationGenerator.cs</c> 里那句
    /// <c>OrderBy(x =&gt; x.Impl.Fqn, StringComparer.Ordinal)</c> 删掉。没有这条排序，
    /// 同一批服务换个文件顺序就产出不同文本，"可做逐字节比较"就不成立。</para>
    /// </summary>
    [Fact]
    public void ServiceGeneratorOutputIsIndependentOfSourceOrder()
    {
        const string Alpha = """
            namespace Sample
            {
                [AEAssist4.Framework.Di.Service]
                public sealed class ZuluService { }
            }
            """;

        const string Zulu = """
            namespace Sample
            {
                [AEAssist4.Framework.Di.Service]
                public sealed class AlphaService { }
            }
            """;

        // 两条独立编译，源文件顺序互换，产出必须逐字相同。
        var forward = AnalyzerTestHarness.RunGenerators(Alpha + "\n" + Zulu, new ServiceRegistrationGenerator());
        var backward = AnalyzerTestHarness.CompileForGenerators(Zulu, Alpha);
        var reversed = AnalyzerTestHarness.RunGeneratorsOn(backward, new ServiceRegistrationGenerator());

        var forwardText = forward.GeneratedText("GeneratedRegistrations.g.cs");
        var reversedText = reversed.GeneratedText("GeneratedRegistrations.g.cs");

        Assert.NotNull(forwardText);
        Assert.NotNull(reversedText);
        Assert.Equal(forwardText, reversedText);

        // 顺带钉住排序本身的结果，而不只是"两次一致"（两次都乱序也会一致）。
        var alphaAt = forwardText.IndexOf("AlphaService", StringComparison.Ordinal);
        var zuluAt = forwardText.IndexOf("ZuluService", StringComparison.Ordinal);
        Assert.True(alphaAt >= 0 && zuluAt >= 0, $"两个服务都该出现在生成物里：\n{forwardText}");
        Assert.True(alphaAt < zuluAt, $"FQN 序应为 AlphaService 在前：\n{forwardText}");
    }

    // ================= DalamudHostServiceGenerator =================

    /// <summary>
    /// <c>IDalamudHost</c> 的每个可读实例属性各生成一条注册，且工厂从宿主袋里取。
    ///
    /// <para><b>什么改动会让它红</b>：<c>ExtractProperties</c> 的过滤条件变了
    /// （例如不再排静态属性、或不再要求无参 getter），生成的行数与内容就对不上。</para>
    /// </summary>
    [Fact]
    public void DalamudHostGeneratorEmitsOneRegistrationPerReadableProperty()
    {
        var run = AnalyzerTestHarness.RunGeneratorsOn(
            AnalyzerTestHarness.CompileForGenerators(AnalyzerTestHarness.DalamudHostStub),
            new DalamudHostServiceGenerator());

        var text = run.GeneratedText("GeneratedDalamudHostServices.g.cs");

        Assert.NotNull(text);

        // 两个可读实例属性各一条；只写属性与静态属性都不生成。
        Assert.Contains("sp.GetRequiredService<IDalamudHost>().Framework", text, StringComparison.Ordinal);
        Assert.Contains("sp.GetRequiredService<IDalamudHost>().ClientState", text, StringComparison.Ordinal);
        Assert.DoesNotContain("WriteOnly", text, StringComparison.Ordinal);
        Assert.DoesNotContain("NotAnInstanceMember", text, StringComparison.Ordinal);

        Assert.Empty(run.OutputCompileErrors());
    }

    /// <summary>
    /// 没有 <c>IDalamudHost</c> 时**不产出任何文件**（而不是产出空壳方法）。
    /// 这条与三条生成器的"扫不到就不产出"是同一个约定，见
    /// <c>src/AEAssist4.Analyzers/AGENTS.md</c> 与 Di/AGENTS.md 的验证注记。
    /// </summary>
    [Fact]
    public void DalamudHostGeneratorEmitsNothingWithoutTheHostType()
    {
        const string Source = """
            namespace Sample
            {
                public sealed class Unrelated { }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new DalamudHostServiceGenerator());

        Assert.Null(run.GeneratedText("GeneratedDalamudHostServices.g.cs"));
    }

    /// <summary>
    /// 冲突的简单名必须退化成全限定名。
    ///
    /// <para>三个生成器共用这套 <c>collisions</c> 逻辑（按简单名分组、组内 FQN 多于一个即冲突），
    /// 它保证同名类型不会互相顶掉。<b>什么改动会让它红</b>：<c>FormatType</c> 恒返回
    /// <c>type.Name</c>，两个 <c>Adapter</c> 就都写成裸名，生成物解析到其中一个。</para>
    /// </summary>
    [Fact]
    public void ServiceGeneratorFallsBackToFullyQualifiedNameOnSimpleNameCollision()
    {
        const string Source = """
            namespace Sample.One
            {
                [AEAssist4.Framework.Di.Service]
                public sealed class Adapter { }
            }

            namespace Sample.Two
            {
                [AEAssist4.Framework.Di.Service]
                public sealed class Adapter { }
            }
            """;

        var run = AnalyzerTestHarness.RunGenerators(Source, new ServiceRegistrationGenerator());

        var text = run.GeneratedText("GeneratedRegistrations.g.cs");

        Assert.NotNull(text);

        // 冲突时两条都用 FQN，且都在。
        Assert.Contains("global::Sample.One.Adapter", text, StringComparison.Ordinal);
        Assert.Contains("global::Sample.Two.Adapter", text, StringComparison.Ordinal);
        Assert.Empty(run.OutputCompileErrors());
    }
}
