using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace AEAssist4.Analyzers.Tests;

/// <summary>
/// 分析器/生成器测试的公共夹具：在内存里搭一份编译，把**真实的**分析器与生成器实例装进去跑。
///
/// 三条设计决定，都是为了"测试真的会红"：
///
/// 1. **不按程序集路径加载被测对象，直接 new 出真实类型。** 把
///    <c>new ModuleStartupGenerator()</c> 这类实例交给 <c>GeneratorDriver</c> /
///    <c>CompilationWithAnalyzers</c>。这样"测的是不是刚改的那份代码"是构造上成立的，
///    不依赖 bin 目录里 DLL 的新旧（本仓踩过"读到上一份 DLL、红绿都不是当前代码"）。
///
/// 2. **诊断一律走 xunit 自己的 <c>Assert</c>。** 不用 <c>AnalyzerTest&lt;TVerifier&gt;</c> 那套
///    <c>VerifyDiagnosticResults</c>：框架的 verifier 只有在被正确接线时才断言，接线错了会
///    "看着在验证、其实什么都没验"。断言写在测试里，红就是红。
///
/// 3. **被测源码用 stub 而不是真实的 Dalamud/Core DLL。** 分析器只认元数据名（字符串 FQN），
///    所以 stub 只要有正确的全限定名就够；而真 DLL 会把测试绑到本机 Dalamud dev 目录，
///    让一个只做源码分析的工程平白多一个环境依赖。
///
/// <para><b>为什么没有引 <c>Microsoft.CodeAnalysis.CSharp.Analyzer.Testing</c> 那一族</b>：
/// 试过，编不过。那两个包按 Roslyn <b>3.8.0</b> 编，只提供到 netcoreapp3.1；net10.0 工程消费时
/// NuGet 会同时带进 Roslyn 的 <c>netstandard2.0</c> 与 <c>net7.0</c> 两份拷贝，编译器的引用表里
/// 于是出现两个同名的 <c>Microsoft.CodeAnalysis.CSharp</c>，解析到的那份没有
/// <c>Create(IIncrementalGenerator[])</c>，`dotnet build` 直接 CS1503（实测原文见 task-3.2 报告）。
/// 与分析器工程钉死 4.8.0 这件事冲突的是那些包，不是测试本身，所以这里不用它们——
/// 框架引用清单改从运行时的 TPA 取（见 <see cref="References"/>）。</para>
/// </summary>
internal static class AnalyzerTestHarness
{
    /// <summary>本工程关心的诊断前缀。诊断断言只认这个前缀，编译错误另有 <see cref="CompileErrors"/> 管。</summary>
    internal const string DiagnosticIdPrefix = "AEAS";

    /// <summary>
    /// 内存编译要引的框架程序集。取运行时自己那份 TPA（Trusted Platform Assemblies）清单——
    /// 它是宿主启动时就填好的、**本进程真正在跑**的那套框架程序集，不读磁盘上别处的副本，
    /// 也不依赖任何测试包。
    /// </summary>
    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    {
        var tpa = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string)
                  ?? throw new InvalidOperationException(
                      "拿不到 TRUSTED_PLATFORM_ASSEMBLIES：内存编译没有框架引用就没法建。");

        return tpa.Split(Path.PathSeparator)
            .Where(static p => p.Length > 0 && p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToImmutableArray();
    });

    private static CSharpParseOptions ParseOptions { get; } =
        new CSharpParseOptions(LanguageVersion.CSharp12);

    /// <summary>
    /// 被测框架面的 stub。**全限定名必须与生产代码里的元数据名逐字一致**，
    /// 否则分析器/生成器根本认不出这些类型（它们不引用 Core，全靠名字匹配）：
    /// <list type="bullet">
    /// <item><c>AEAssist4.Framework.Di.ServiceAttribute</c>（ServiceRegistrationGenerator.cs:16、WindowClassConventionAnalyzer.cs:19）</item>
    /// <item><c>AEAssist4.Framework.Lifecycle.IFrameworkUpdate</c>（ServiceRegistrationGenerator.cs:19、FrameworkUpdateServiceAnalyzer.cs:18）</item>
    /// <item><c>AEAssist4.Framework.Modules.*</c>（ModuleStartupGenerator.cs:19-21、ModuleAttributeTargetAnalyzer.cs:18-20）</item>
    /// </list>
    /// 生成物的宿主（<c>ServiceRegistrar</c> 那几个 partial）也在这里，否则生成出来的代码
    /// 会因为"没有对应的 partial 声明"而报 CS0759，看不出我们真正要找的那种错。
    ///
    /// <para><b><c>IDalamudHost</c> 刻意不在这里</b>：只有 <c>DalamudHostServiceGenerator</c> 需要它，
    /// 而那条生成器的用例必须自己声明宿主（它要控制属性集合），两边都声明就是 CS0101。
    /// 那条用例用 <see cref="DalamudHostStub"/>。</para>
    /// </summary>
    internal const string FrameworkStubs = """
        namespace Microsoft.Extensions.DependencyInjection
        {
            public interface IServiceCollection { }
            public static class ServiceCollectionServiceExtensions
            {
                public static IServiceCollection AddSingleton<TService>(this IServiceCollection services) => services;
                public static IServiceCollection AddSingleton<TService, TImpl>(this IServiceCollection services)
                    where TImpl : class, TService => services;
                // DalamudHostServiceGenerator 产的是工厂式注册（sp => sp.GetRequiredService<IDalamudHost>().X）。
                public static IServiceCollection AddSingleton<TService>(
                    this IServiceCollection services,
                    System.Func<System.IServiceProvider, TService> factory) => services;
                public static TService GetRequiredService<TService>(this System.IServiceProvider provider) => default!;
            }
        }

        namespace Microsoft.Extensions.DependencyInjection.Extensions
        {
            // 生成器为每帧服务产出 TryAddEnumerable(...ServiceDescriptor.Singleton<IFrameworkUpdate, Impl>(...))，
            // 所以这两个形状也得在——缺了它们，生成物的编译错误会盖住我们真正要找的那一种。
            public static class ServiceCollectionDescriptorExtensions
            {
                public static Microsoft.Extensions.DependencyInjection.IServiceCollection TryAddEnumerable(
                    this Microsoft.Extensions.DependencyInjection.IServiceCollection services,
                    object descriptor) => services;
            }
        }

        namespace Microsoft.Extensions.DependencyInjection
        {
            public static class ServiceDescriptor
            {
                public static object Singleton<TService, TImpl>(System.Func<System.IServiceProvider, TImpl> factory) => new object();
            }
        }

        namespace AEAssist4.Framework.Di
        {
            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class ServiceAttribute : System.Attribute
            {
                public ServiceAttribute() { }
                public ServiceAttribute(System.Type serviceType) { ServiceType = serviceType; }
                public System.Type? ServiceType { get; }
            }

            internal static partial class ServiceRegistrar
            {
                // 与生产逐字同形：Core 里这三条是**只声明不实现**的 partial 钩子
                // （src/AEAssist4/Framework/Di/ServiceRegistrar.cs:59-63），实现由生成器补。
                // 这里若写成带方法体的"定义声明"，生成器再补实现就成了 CS0757/CS0111
                // ——那是 stub 的错，不是生成器的错。
                static partial void AddGeneratedServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services);

                static partial void AddGeneratedModules(Microsoft.Extensions.DependencyInjection.IServiceCollection services);

                static partial void AddGeneratedDalamudServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services);
            }
        }

        namespace AEAssist4.Framework.Lifecycle
        {
            public interface IFrameworkUpdate { int Priority { get; } }
        }

        namespace AEAssist4.Framework.Modules
        {
            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class ModuleAttribute : System.Attribute { }

            public interface IModule { }

            public interface IModuleStartup : IModule
            {
                void ConfigureServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services);
            }
        }
        """;

    /// <summary>Dalamud 面的 stub。只有四条规则读的那几个类型。</summary>
    internal const string DalamudStubs = """
        namespace Dalamud.IoC
        {
            [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Field)]
            public sealed class PluginServiceAttribute : System.Attribute { }
        }

        namespace Dalamud.Bindings.ImGui
        {
            public static class ImGui
            {
                public static bool Begin(string id) => true;
                public static void End() { }
                public static bool BeginChild(string id) => true;
                public static void EndChild() { }
                public static bool BeginCombo(string id, string preview) => true;
                public static void EndCombo() { }
                public static bool TreeNode(string label) => true;
                public static void TreePop() { }
                public static void PushStyleColor(int index, float[] color) { }
                public static void PopStyleColor() { }
                public static void PushID(string id) { }
                public static void PopID() { }
                public static void PushTextWrapPos(float pos) { }
                public static void PopTextWrapPos() { }
                public static void SameLine() { }
                public static void TextUnformatted(string text) { }
                public static void Separator() { }
                public static void Button(string label) { }
                public static void SetNextItemWidth(float width) { }
                public static void GetWindowPos() { }

                // 无参重载：`AEAS0009` 的用例按方法名生成调用（`ImGui.<方法名>()`），这样一条 Theory 就能
                // 覆盖整族方法，不必为每个方法各写一份参数表。真绑定的参数表与"要不要配对"无关。
                public static bool Begin() => true;
                public static bool BeginChild() => true;
                public static bool BeginCombo() => true;
                public static bool TreeNode() => true;
                public static void PushStyleColor() { }
                public static void PushID() { }
                public static void PushTextWrapPos() { }
            }
        }

        namespace Dalamud.Interface.Utility.Raii
        {
            public static class ImRaii
            {
                public static System.IDisposable PushId(string id) => new Noop();
                public static System.IDisposable PushColor(int index, float[] color) => new Noop();
                public static System.IDisposable Child(string id) => new Noop();

                private sealed class Noop : System.IDisposable
                {
                    public void Dispose() { }
                }
            }
        }

        namespace Dalamud.Interface.Windowing
        {
            public class Window
            {
                public Window() { }
            }
        }

        namespace Dalamud.Plugin.Services
        {
            public interface IFramework
            {
                event System.Action Update;
            }
        }
        """;

    /// <summary>
    /// 只有 <c>DalamudHostServiceGenerator</c> 的用例用的宿主声明。
    /// 它被要求"扫 <c>IDalamudHost</c> 的每个可读实例属性"，所以宿主必须由**用例**给出
    /// （属性集合就是被测输入），不能放进 <see cref="FrameworkStubs"/> 否则两边重复声明。
    /// </summary>
    internal const string DalamudHostStub = """
        namespace AEAssist4
        {
            public interface IDalamudHost
            {
                Dalamud.Plugin.Services.IFramework Framework { get; }
                object ClientState { get; }
                object WriteOnly { set; }
                static object NotAnInstanceMember => new object();
            }
        }
        """;

    /// <summary>默认的测试源码：两份 stub + 调用方给的片段。</summary>
    internal static string WithStubs(params string[] sources) =>
        string.Join("\n", new[] { FrameworkStubs, DalamudStubs }.Concat(sources));
    /// <summary>把源码编成一份编译。生成器用例要把 stub 与"被测源码"分开传。</summary>
    internal static CSharpCompilation Compile(IEnumerable<string> sources)
    {
        var trees = sources.Select(static s => CSharpSyntaxTree.ParseText(SourceText.From(s), ParseOptions));

        return CSharpCompilation.Create(
            assemblyName: "AnalyzerTestSubject",
            syntaxTrees: trees,
            references: References.Value,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
    }

    /// <summary>
    /// 跑分析器，返回**只有** <c>AEAS</c> 前缀的诊断。
    /// 编译错误（CS****）由 <see cref="CompileErrors"/> 单独取——混在一起会让"规则没报"
    /// 与"源码本身编不过"看起来一样。
    /// </summary>
    internal static Task<ImmutableArray<Diagnostic>> RunAnalyzersAsync(
        string testSource, params DiagnosticAnalyzer[] analyzers)
    {
        var compilation = Compile(new[] { WithStubs(testSource) });
        return RunAnalyzersOnAsync(compilation, analyzers);
    }

    /// <summary>在既有编译上跑分析器（生成器用例要拿"生成后的编译"再跑一遍时用）。</summary>
    internal static async Task<ImmutableArray<Diagnostic>> RunAnalyzersOnAsync(
        Compilation compilation, params DiagnosticAnalyzer[] analyzers)
    {
        var withAnalyzers = compilation.WithAnalyzers(ImmutableArray.Create(analyzers));
        var all = await withAnalyzers.GetAllDiagnosticsAsync().ConfigureAwait(false);
        return all.Where(static d => d.Id.StartsWith(DiagnosticIdPrefix, StringComparison.Ordinal)).ToImmutableArray();
    }

    /// <summary>取编译错误（严重性 Error 且不是 AEAS 诊断）。断言"生成的代码能不能编译"用。</summary>
    internal static ImmutableArray<Diagnostic> CompileErrors(Compilation compilation) =>
        compilation.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error
                               && !d.Id.StartsWith(DiagnosticIdPrefix, StringComparison.Ordinal))
            .ToImmutableArray();

    /// <summary>
    /// 跑生成器：返回生成物文本 + 生成后的编译。
    ///
    /// 走真实的 <c>IIncrementalGenerator</c>（进程里这两个实例本身），不是把生成器的输出文本
    /// 当基准比——快照比不出"这个分支从来没执行过"（缺陷 #1 正是这样活了很久）。
    /// </summary>
    internal static GeneratorRun RunGenerators(string testSource, params IIncrementalGenerator[] generators) =>
        RunGeneratorsOn(CompileForGenerators(testSource), generators);

    /// <summary>
    /// 建一份"生成器用"的编译：stub + 被测源码。
    /// 与 <see cref="CompileForGenerators(string, string)"/> 的区别只是源码段的个数——
    /// 需要**控制源文件顺序**的用例（生成物的顺序无关性）走那个重载。
    /// </summary>
    internal static CSharpCompilation CompileForGenerators(string testSource) =>
        Compile(new[] { FrameworkStubs, DalamudStubs, testSource });

    /// <summary>
    /// 同上，但把被测源码拆成**多个独立的语法树**，顺序即传入顺序。
    /// 每个树各带一份 stub 会重复定义，所以 stub 只加一次。
    /// </summary>
    internal static CSharpCompilation CompileForGenerators(params string[] testSources)
    {
        var all = new List<string> { FrameworkStubs, DalamudStubs };
        all.AddRange(testSources);
        return Compile(all);
    }

    /// <summary>在既有编译上跑生成器（要控制源文件顺序时用）。</summary>
    internal static GeneratorRun RunGeneratorsOn(
        Compilation compilation, params IIncrementalGenerator[] generators)
    {
        // IIncrementalGenerator **不**实现 ISourceGenerator（实测 `is ISourceGenerator` 为 false），
        // 把实例直接喂给 Create 那条 ISourceGenerator 重载会 InvalidCastException。
        // 桥是 Roslyn 自己的 `AsSourceGenerator()` 扩展——它是 IIncrementalGenerator 唯一受支持的
        // 适配点，比 `Create(IIncrementalGenerator[])`（4.8.0 的 netstandard2.0 引用程序集里没有，
        // 只有运行时那份有）更稳。装进去的仍是进程里这两个真实实例。
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators.Select(static g => g.AsSourceGenerator()),
            parseOptions: ParseOptions);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        return new GeneratorRun(driver.GetRunResult(), output, diagnostics);
    }

    /// <summary>生成器的产物：文本 + 生成后的编译 + 生成阶段的诊断。</summary>
    internal sealed class GeneratorRun
    {
        internal GeneratorRun(
            GeneratorDriverRunResult runResult,
            Compilation outputCompilation,
            ImmutableArray<Diagnostic> driverDiagnostics)
        {
            RunResult = runResult;
            OutputCompilation = outputCompilation;
            DriverDiagnostics = driverDiagnostics;
        }

        internal GeneratorDriverRunResult RunResult { get; }

        internal Compilation OutputCompilation { get; }

        /// <summary>生成器驱动自身的诊断（生成器抛异常会落在这里）。</summary>
        internal ImmutableArray<Diagnostic> DriverDiagnostics { get; }

        /// <summary>某个生成器产出的源码文本，按 hint name 找；找不到返回 null。</summary>
        internal string? GeneratedText(string hintName)
        {
            foreach (var result in RunResult.Results)
            {
                foreach (var source in result.GeneratedSources)
                {
                    if (source.HintName == hintName)
                        return source.SourceText.ToString();
                }
            }

            return null;
        }

        /// <summary>全部产出的 (hintName, text)，按 hint name 排序（顺序无关）。</summary>
        internal ImmutableArray<(string HintName, string Text)> GeneratedSources()
        {
            var list = new List<(string, string)>();
            foreach (var result in RunResult.Results)
            {
                foreach (var source in result.GeneratedSources)
                    list.Add((source.HintName, source.SourceText.ToString()));
            }

            list.Sort(static (a, b) => string.CompareOrdinal(a.Item1, b.Item1));
            return list.ToImmutableArray();
        }

        /// <summary>"生成的代码本身也能编译"——这是嵌套类型那条缺陷（CS0246）的判据。</summary>
        internal ImmutableArray<Diagnostic> OutputCompileErrors() => CompileErrors(OutputCompilation);
    }
}
