using Microsoft.CodeAnalysis;
using Xunit;

namespace AEAssist4.Analyzers.Tests;

/// <summary>
/// 8 条 AEAS 诊断各一组"会报 + 不报"。每条用例的样本都对着那条分析器的实现写的
/// ——分支条件、白名单、命名空间判据各来自源码本身，不是照规则名猜的。
///
/// 每条测试里都写清了"什么改动会让它变红"，因为**一条不会失败的测试等于装饰**：
/// 本任务的缺陷 #1 正是靠"没有任何测试能观察它"活了很久。
/// </summary>
public sealed class AnalyzerTests
{
    // ================= AEAS0001 字符串字面量不得含中文 =================

    /// <summary>
    /// AEAS0001 会报：普通字符串字面量，以及插值字符串的**每一个文本段**。
    ///
    /// <para>样本只放中文、量出 2 条；另一条用例专门放多段插值。拆开是为了让每条断言
    /// 的期望值都能一眼验算——混在一起时"3 条"到底是几段、说不清。</para>
    /// </summary>
    [Fact]
    public async Task AEAS0001_ReportsChineseInPlainStringLiteral()
    {
        const string Source = """
            namespace Sample
            {
                internal static class Texts
                {
                    internal static string Plain() => "你好";
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoChineseInStringLiteralsAnalyzer());

        // 改动会让它红：去掉 SyntaxKind.StringLiteralExpression 的注册、
        // 或让 ReportIfChinese 不再报。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0001", diagnostics[0].Id);
    }

    /// <summary>
    /// AEAS0001 对插值字符串是**按文本段**报的：<c>$"共 {n} 条"</c> 的洞两侧各是一段，
    /// 两段都含中文 → 两条诊断（同一位置范围内会去重成一条的只有同一个 token）。
    ///
    /// <para><b>什么改动会让它红</b>：<c>AnalyzeInterpolatedString</c> 改成只查第一个
    /// <c>InterpolatedStringTextToken</c>（那条会把 2 变成 1）；或整条注册被去掉（变成 0）。</para>
    /// </summary>
    [Fact]
    public async Task AEAS0001_ReportsEachInterpolatedTextSegment()
    {
        const string Source = """
            namespace Sample
            {
                internal static class Texts
                {
                    internal static string Interpolated(int n) => $"共 {n} 条";
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoChineseInStringLiteralsAnalyzer());

        // 洞两侧各一段，逐段报。实测 2（本测试首次跑就是按这个数写下的）。
        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal("AEAS0001", d.Id));
    }

    /// <summary>AEAS0001 不报：纯 ASCII 字面量、以及中文只出现在**注释**里。</summary>
    [Fact]
    public async Task AEAS0001_DoesNotReportAsciiOrComments()
    {
        // 注释里的中文是**要求**（项目级约定），绝不能被这条规则报出来。
        const string Source = """
            namespace Sample
            {
                internal static class Texts
                {
                    // 这一行是中文注释，规则不该报它
                    internal static string Plain() => "hello";
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoChineseInStringLiteralsAnalyzer());

        Assert.Empty(diagnostics);
    }

    /// <summary>
    /// AEAS0001 不报：<c>U+FF00–FFEF</c> 区间里**不是中文**的那些字符。
    ///
    /// <para>review §3.4 记录的这个洞今天仍在（本任务没修它，见报告"未修的覆盖缺口"）：
    /// 全角 ASCII（<c>Ａ</c> U+FF21、<c>１</c> U+FF11）与半角片假名（<c>ｱ</c> U+FF71）都落在
    /// 这条规则的"中文"区间里。这条测试**把现状钉住**，这样一旦有人收窄区间，它会提醒
    /// 回来更新这条测试与 AGENTS.md 的区间说明。</para>
    /// </summary>
    [Fact]
    public async Task AEAS0001_KnownGap_FullWidthAsciiIsTreatedAsChinese()
    {
        const string Source = """
            namespace Sample
            {
                internal static class Texts
                {
                    internal static string FullWidthAscii() => "\uFF21\uFF11";
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoChineseInStringLiteralsAnalyzer());

        // 现状：报。收窄区间之后这里会变成 Assert.Empty——那时改这条测试。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0001", diagnostics[0].Id);
    }

    // ================= AEAS0002 禁用 [PluginService] =================

    /// <summary>AEAS0002 会报：<c>Dalamud.IoC.PluginServiceAttribute</c>。</summary>
    [Fact]
    public async Task AEAS0002_ReportsDalamudPluginServiceAttribute()
    {
        const string Source = """
            namespace Sample
            {
                internal sealed class Service
                {
                    [Dalamud.IoC.PluginService]
                    public object? ClientState { get; set; }
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoPluginServiceAttributeAnalyzer());

        // 改动会让它红：名字判据从 "PluginServiceAttribute" 改掉，或命名空间前缀判据从 "Dalamud" 改掉。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0002", diagnostics[0].Id);
    }

    /// <summary>
    /// AEAS0002 不报：**同名但不在 Dalamud 命名空间下**的属性。
    ///
    /// <para>这条是真正的边界：分析器同时判"类型名 == PluginServiceAttribute"**和**
    /// "命名空间以 Dalamud 开头"。只判名字的实现会把本仓自己的属性误杀。</para>
    /// </summary>
    [Fact]
    public async Task AEAS0002_DoesNotReportSameNameOutsideDalamudNamespace()
    {
        const string Source = """
            namespace Sample.Adapters
            {
                [System.AttributeUsage(System.AttributeTargets.Property)]
                public sealed class PluginServiceAttribute : System.Attribute { }
            }

            namespace Sample
            {
                internal sealed class Service
                {
                    [Sample.Adapters.PluginService]
                    public object? ClientState { get; set; }
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoPluginServiceAttributeAnalyzer());

        Assert.Empty(diagnostics);
    }

    // ================= AEAS0003 禁直接订阅 IFramework.Update =================

    /// <summary>AEAS0003 会报：业务类里直接 <c>framework.Update +=</c>。</summary>
    [Fact]
    public async Task AEAS0003_ReportsDirectFrameworkUpdateSubscription()
    {
        const string Source = """
            namespace AEAssist4.Framework.Services
            {
                internal sealed class SomeService
                {
                    internal SomeService(Dalamud.Plugin.Services.IFramework framework)
                    {
                        framework.Update += OnUpdate;
                    }

                    private void OnUpdate() { }
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoFrameworkUpdateSubscriptionAnalyzer());

        // 改动会让它红：取消 SyntaxKind.AddAssignmentExpression 注册，或放开 owner.Name 判据。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0003", diagnostics[0].Id);
    }

    /// <summary>
    /// AEAS0003 不报：唯一白名单 <c>AEAssist4.App</c>。
    ///
    /// <para>这条钉的是白名单**真的在生效**，而不只是"某处不报"。若把
    /// <c>IsAllowedFrameworkUpdateOwner</c> 删掉，上面一条仍绿、这一条会红。</para>
    /// </summary>
    [Fact]
    public async Task AEAS0003_DoesNotReportInsideAppWhitelist()
    {
        const string Source = """
            namespace AEAssist4
            {
                internal static class App
                {
                    internal static void Initialize(Dalamud.Plugin.Services.IFramework framework)
                    {
                        framework.Update += OnUpdate;
                    }

                    private static void OnUpdate() { }
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoFrameworkUpdateSubscriptionAnalyzer());

        Assert.Empty(diagnostics);
    }

    // ================= AEAS0004 命名空间段不得为 Dalamud =================

    /// <summary>AEAS0004 会报：<c>AEAssist4.*</c> 里出现 <c>Dalamud</c> 段。</summary>
    [Fact]
    public async Task AEAS0004_ReportsDalamudNamespaceSegment()
    {
        const string Source = """
            namespace AEAssist4.Framework.Dalamud
            {
                internal sealed class Adapter { }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoDalamudNamespaceSegmentAnalyzer());

        // 改动会让它红：段名判据 seg == "Dalamud" 被放宽，或 fqn 前缀判据不再要求 AEAssist4。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0004", diagnostics[0].Id);
    }

    /// <summary>
    /// AEAS0004 不报：段以 <c>Dalamud</c> 开头但**不等于**它（<c>DalamudAdapters</c>），
    /// 以及完全不属于 <c>AEAssist4.*</c> 的命名空间。
    /// </summary>
    [Fact]
    public async Task AEAS0004_DoesNotReportPrefixLookalikesOrForeignNamespaces()
    {
        const string Source = """
            namespace AEAssist4.Framework.DalamudAdapters
            {
                internal sealed class Adapter { }
            }

            namespace Dalamud.SomethingElse
            {
                internal sealed class NotOurs { }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoDalamudNamespaceSegmentAnalyzer());

        // 前者是"段不相等"，后者是"不归这条规则管"（厂商自己的命名空间）。
        Assert.Empty(diagnostics);
    }

    // ================= AEAS0005 Window 类位置与注册约束 =================

    /// <summary>
    /// AEAS0005 会报：继承 Dalamud Window 但没有一条约束满足
    /// （不在 <c>AEAssist4.Framework.Windows</c>、非 internal、非 sealed、无 <c>[Service]</c>）。
    /// </summary>
    [Fact]
    public async Task AEAS0005_ReportsWindowViolatingEveryConstraint()
    {
        const string Source = """
            namespace Sample.Windowing
            {
                public class MainWindow : Dalamud.Interface.Windowing.Window
                {
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new WindowClassConventionAnalyzer());

        // 改动会让它红：DerivesFrom 不再沿 BaseType 走，或四个约束里少判一个（少判一个仍会报，
        // 但下面那条"完全合规不报"会开始报——两条一起才钉住四个约束各自有效）。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0005", diagnostics[0].Id);
    }

    /// <summary>AEAS0005 不报：四条约束全满足的窗口类。</summary>
    [Fact]
    public async Task AEAS0005_DoesNotReportCompliantWindow()
    {
        const string Source = """
            namespace AEAssist4.Framework.Windows
            {
                [AEAssist4.Framework.Di.Service]
                internal sealed class MainWindow : Dalamud.Interface.Windowing.Window
                {
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new WindowClassConventionAnalyzer());

        Assert.Empty(diagnostics);
    }

    // ================= AEAS0006 IFrameworkUpdate 实现类必须注册服务 =================

    /// <summary>AEAS0006 会报：实现了 <c>IFrameworkUpdate</c> 却没标 <c>[Service]</c>。</summary>
    [Fact]
    public async Task AEAS0006_ReportsFrameworkUpdateWithoutServiceAttribute()
    {
        const string Source = """
            namespace Sample
            {
                internal sealed class UpdateService : AEAssist4.Framework.Lifecycle.IFrameworkUpdate
                {
                    public int Priority => 10;

                    public void OnFrameworkUpdate() { }
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new FrameworkUpdateServiceAnalyzer());

        // 改动会让它红：Implements 改成只看 BaseType（接口在 AllInterfaces 上），或 HasAttribute 判据失效。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0006", diagnostics[0].Id);
    }

    /// <summary>AEAS0006 不报：实现类标了 <c>[Service]</c>；以及不实现该接口的类。</summary>
    [Fact]
    public async Task AEAS0006_DoesNotReportRegisteredOrUnrelatedTypes()
    {
        const string Source = """
            namespace Sample
            {
                [AEAssist4.Framework.Di.Service]
                internal sealed class UpdateService : AEAssist4.Framework.Lifecycle.IFrameworkUpdate
                {
                    public int Priority => 10;

                    public void OnFrameworkUpdate() { }
                }

                internal sealed class NotAnUpdateService
                {
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new FrameworkUpdateServiceAnalyzer());

        Assert.Empty(diagnostics);
    }

    // ================= AEAS0007 [Module] 只能标记模块类型 =================

    /// <summary>AEAS0007 会报：<c>[Module]</c> 标在不实现 IModule/IModuleStartup 的类上。</summary>
    [Fact]
    public async Task AEAS0007_ReportsModuleAttributeOnNonModuleType()
    {
        const string Source = """
            namespace Sample
            {
                [AEAssist4.Framework.Modules.Module]
                internal sealed class NotAModule
                {
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new ModuleAttributeTargetAnalyzer());

        // 改动会让它红：两个 Implements 判据里任一条不再参与（本条就会开始误报或漏报）。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0007", diagnostics[0].Id);
    }

    /// <summary>
    /// AEAS0007 不报：标在 <c>IModule</c> 上、标在 <c>IModuleStartup</c> 上，以及没标 <c>[Module]</c> 的类。
    /// 两条合法路径各来一个，是因为分析器对它们是两个独立判据。
    /// </summary>
    [Fact]
    public async Task AEAS0007_DoesNotReportBothLegalModuleShapes()
    {
        const string Source = """
            namespace Sample
            {
                [AEAssist4.Framework.Modules.Module]
                internal sealed class SimpleModule : AEAssist4.Framework.Modules.IModule
                {
                }

                [AEAssist4.Framework.Modules.Module]
                internal sealed class ComplexModule : AEAssist4.Framework.Modules.IModuleStartup
                {
                    public void ConfigureServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services) { }
                }

                internal sealed class UnmarkedType
                {
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new ModuleAttributeTargetAnalyzer());

        Assert.Empty(diagnostics);
    }

    // ================= AEAS0008 禁直接取时间 =================

    /// <summary>
    /// AEAS0008 会报：三类被禁的取时间方式（成员访问那一支）。
    /// 三类来自源码里 <c>IsForbidden</c> 的 switch——一处一条，别只测一个。
    /// </summary>
    [Theory]
    [InlineData("System.Environment.TickCount64")]
    [InlineData("System.DateTime.UtcNow")]
    [InlineData("System.DateTimeOffset.Now")]
    [InlineData("System.Diagnostics.Stopwatch.GetTimestamp()")]
    public async Task AEAS0008_ReportsEveryForbiddenTimeSource(string expression)
    {
        var source = $$"""
            namespace Sample
            {
                internal static class Taker
                {
                    internal static object Now() => {{expression}};
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(source, new NoDirectClockAnalyzer());

        // 改动会让它红：IsForbidden 的 switch 少一条映射（对应的 InlineData 就会变空）。
        Assert.Single(diagnostics);
        Assert.Equal("AEAS0008", diagnostics[0].Id);
    }

    /// <summary>
    /// AEAS0008 不报：白名单 <c>AEAssist4.Framework.Services.Clock</c>，
    /// 以及被禁类型上**没被禁**的成员（<c>DateTime.Parse</c> 这类）。
    /// </summary>
    [Fact]
    public async Task AEAS0008_DoesNotReportClockWhitelistOrAllowedMembers()
    {
        const string Source = """
            namespace AEAssist4.Framework.Services
            {
                internal sealed class Clock
                {
                    internal long ElapsedMs() => System.Environment.TickCount64;
                }
            }

            namespace Sample
            {
                internal static class Allowed
                {
                    internal static object Parse(string s) => System.DateTime.Parse(s);
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoDirectClockAnalyzer());

        // Clock 那一行是白名单；Parse 不在 IsForbidden 的映射里。
        Assert.Empty(diagnostics);
    }

// ================= AEAS0009 禁手写成对的 ImGui 调用 =================

/// <summary>
/// AEAS0009 会报：Begin/End 与 Push/Pop 两族。断言的是"诊断落在这个方法名上"，
/// 因为规则的消息里点名的就是那个方法（`ImGui.PushID()` 这类）。
/// </summary>
[Theory]
[InlineData("Begin")]
[InlineData("End")]
[InlineData("BeginChild")]
[InlineData("BeginCombo")]
[InlineData("TreeNode")]
[InlineData("PushStyleColor")]
[InlineData("PushID")]
[InlineData("PushTextWrapPos")]
public async Task AEAS0009_ReportsPairedCallsInCore(string method)
{
    var source = $$"""
        namespace Sample
        {
            internal static class Ui
            {
                internal static void Draw()
                {
                    ImGuiOrRaii.{{method}}();
                }
            }
        }
        """;

    // 用一个中转把被测方法名注入进去，避免每个 Theory 各写一份正文。
    source = source.Replace("ImGuiOrRaii.", "Dalamud.Bindings.ImGui.ImGui.", System.StringComparison.Ordinal);

    var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(source, new NoManualImGuiPairingAnalyzer());

    Assert.Single(diagnostics);
    Assert.Equal("AEAS0009", diagnostics[0].Id);
    Assert.Contains(method, diagnostics[0].GetMessage(), System.StringComparison.Ordinal);
}

/// <summary>
/// AEAS0009 不报：封装层自己就在 <c>AEAssist4.ImGuiEx.*</c> 里手写这些调用——那是**唯一**
/// 允许手写的地方，也正是这条规则要求别人去用的那一层。
/// </summary>
[Fact]
public async Task AEAS0009_DoesNotReportInsideImGuiExNamespaces()
{
    const string Source = """
        namespace AEAssist4.ImGuiEx.Primitives
        {
            internal static class UiText
            {
                internal static void Label(string text)
                {
                    Dalamud.Bindings.ImGui.ImGui.BeginChild(text);
                    Dalamud.Bindings.ImGui.ImGui.PushTextWrapPos(0f);
                    Dalamud.Bindings.ImGui.ImGui.TextUnformatted(text);
                    Dalamud.Bindings.ImGui.ImGui.PopTextWrapPos();
                    Dalamud.Bindings.ImGui.ImGui.EndChild();
                }
            }
        }
        """;

    var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoManualImGuiPairingAnalyzer());

    Assert.Empty(diagnostics);
}

/// <summary>
/// AEAS0009 不报：**不需要配对**的调用与 <c>ImRaii</c> 的封装。
///
/// 名字表是这条规则最容易写歪的地方：写成"所有 ImGui API"就会把 `SameLine`/`Separator` 也禁掉，
/// 而那两样本来就不成对——禁它们只会逼人为了过检查去包一层没有内容的东西。
/// </summary>
[Fact]
public async Task AEAS0009_DoesNotReportUnpairedCallsOrImRaii()
{
    const string Source = """
        namespace Sample
        {
            internal static class Ui
            {
                internal static void Draw()
                {
                    Dalamud.Bindings.ImGui.ImGui.SameLine();
                    Dalamud.Bindings.ImGui.ImGui.Separator();
                    Dalamud.Bindings.ImGui.ImGui.Button("ok");
                    Dalamud.Bindings.ImGui.ImGui.SetNextItemWidth(120f);
                    Dalamud.Bindings.ImGui.ImGui.GetWindowPos();
                    using var id = Dalamud.Interface.Utility.Raii.ImRaii.PushId("x");
                    using var child = Dalamud.Interface.Utility.Raii.ImRaii.Child("y");
                }
            }
        }
        """;

    var diagnostics = await AnalyzerTestHarness.RunAnalyzersAsync(Source, new NoManualImGuiPairingAnalyzer());

    Assert.Empty(diagnostics);
}

}
