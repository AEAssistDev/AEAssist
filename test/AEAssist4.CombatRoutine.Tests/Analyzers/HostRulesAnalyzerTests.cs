using AEAssist4.Analyzers;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Analyzers;

/// <summary>
/// 验证 AEAS0001（中文与 UTF-8 字面量）、AEAS0006（抽象 IFrameworkUpdate 豁免）、AEAS0008（时钟 API）与 AEAS0009（ImGui 成对调用）。
/// </summary>
public sealed class HostRulesAnalyzerTests
{
    [Fact]
    public async Task Aeas0001_ReportsNormalInterpolatedAndUtf8ChineseLiterals_AllowsAsciiAndComments()
    {
        const string source = """
            using System;

            /// 中文文档注释允许
            public sealed class Sample
            {
                public void Run(int n)
                {
                    var ok1 = "ascii";
                    ReadOnlySpan<byte> ok2 = "ascii"u8;
                    var bad1 = "\u4E2D\u6587";
                    var bad2 = $"value=\u6587{n}";
                    ReadOnlySpan<byte> bad3 = "\u4F60\u597D"u8;
                    _ = (ok1, ok2.Length, bad1, bad2, bad3.Length);
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoChineseInStringLiteralsAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoChineseInStringLiteralsAnalyzer.DiagnosticId, d.Id));
    }

    [Fact]
    public async Task Aeas0006_SkipsAbstractBaseClass_ReportsConcreteWithoutService()
    {
        const string source = """
            using System;

            namespace AEAssist4.Framework.Lifecycle
            {
                public interface IFrameworkUpdate { }
            }

            namespace AEAssist4.Framework.Di
            {
                [AttributeUsage(AttributeTargets.Class)]
                public sealed class ServiceAttribute : Attribute { }
            }

            namespace SampleApp
            {
                using AEAssist4.Framework.Di;
                using AEAssist4.Framework.Lifecycle;

                public abstract class BaseUpdater : IFrameworkUpdate { }

                [Service]
                public sealed class GoodUpdater : BaseUpdater { }

                public sealed class BadUpdater : BaseUpdater { }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new FrameworkUpdateServiceAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        var diag = Assert.Single(diagnostics);
        Assert.Equal(FrameworkUpdateServiceAnalyzer.DiagnosticId, diag.Id);
    }

    [Fact]
    public async Task Aeas0008_ReportsNewStopwatchAndTimeProviderSystem_AllowsClockClass()
    {
        const string source = """
            using System;
            using System.Diagnostics;
            using static System.Environment;

            namespace AEAssist4.Framework.Services
            {
                public sealed class Clock
                {
                    private readonly Stopwatch _sw = new();
                    public long NowTicks() => Stopwatch.GetTimestamp() + _sw.ElapsedMilliseconds;
                }
            }

            namespace SampleApp
            {
                public sealed class FakeClock
                {
                    public static int Now => 1;
                    public static int System => 2;
                }

                public sealed class BadConsumer
                {
                    public object Run()
                    {
                        _ = FakeClock.Now + FakeClock.System;
                        var a = TickCount64;
                        var b = DateTime.UtcNow;
                        var c = TimeProvider.System;
                        var sw1 = new Stopwatch();
                        Stopwatch sw2 = new();
                        var sw3 = Stopwatch.StartNew();
                        return (a, b, c, sw1, sw2, sw3);
                    }
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoDirectClockAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        Assert.Equal(6, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoDirectClockAnalyzer.DiagnosticId, d.Id));
    }

    [Fact]
    public async Task Aeas0009_ReportsUsingStaticAndExpandedPairedCalls_ExemptsImGuiExOnly()
    {
        const string source = """
            namespace Dalamud.Bindings.ImGui
            {
                public static class ImGui
                {
                    public static void BeginDisabled() { }
                    public static void EndDisabled() { }
                    public static bool BeginListBox(string id) => true;
                    public static void EndListBox() { }
                    public static bool BeginPopupModal(string id) => true;
                    public static void EndPopup() { }
                    public static bool TreeNodeEx(string id) => true;
                    public static void TreePop() { }
                    public static void Indent() { }
                    public static void Unindent() { }
                    public static void SameLine() { }
                }
            }

            namespace AEAssist4.ImGuiEx.Primitives
            {
                using Dalamud.Bindings.ImGui;

                public static class AllowedWrapper
                {
                    public static void Draw()
                    {
                        ImGui.BeginDisabled();
                        ImGui.Indent();
                        ImGui.Unindent();
                        ImGui.EndDisabled();
                    }
                }
            }

            namespace AEAssist4.ImGuiExExtra
            {
                using static Dalamud.Bindings.ImGui.ImGui;

                public static class NotExemptByPrefixCollision
                {
                    public static void Draw()
                    {
                        SameLine();
                        BeginDisabled();
                        EndDisabled();
                        if (BeginListBox("a")) EndListBox();
                        if (BeginPopupModal("b")) EndPopup();
                        if (TreeNodeEx("c")) TreePop();
                        Indent();
                        Unindent();
                    }
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoManualImGuiPairingAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        Assert.Equal(10, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoManualImGuiPairingAnalyzer.DiagnosticId, d.Id));
    }
}
