using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Automation;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// ImGui 自动化探针与纯托管布局审计逻辑单元测试（无需 ImGui 上下文与 OpenGL）。
public sealed class UiAutomationTests
{
    [Fact]
    public void StripLabelRemovesTripleAndDoubleHashSuffixesWithoutTouchingVisibleText()
    {
        Assert.Equal(string.Empty, UiAutomationProbe.StripLabel(null));
        Assert.Equal(string.Empty, UiAutomationProbe.StripLabel(string.Empty));
        Assert.Equal("Settings", UiAutomationProbe.StripLabel("Settings"));
        Assert.Equal("Settings", UiAutomationProbe.StripLabel("Settings##home-open-settings"));
        Assert.Equal("AEAssist4", UiAutomationProbe.StripLabel("AEAssist4##MainWindow"));
        Assert.Equal("ACR 总览 - Bard", UiAutomationProbe.StripLabel("ACR 总览 - Bard###acr-hub-ai.bard"));
        Assert.Equal(string.Empty, UiAutomationProbe.StripLabel("##SearchInput"));
    }

    [Fact]
    public void LooksLikeUnresolvedLocKeyFlagsRawKeysAndIgnoresFilesOrKnownTokens()
    {
        Assert.True(UiLayoutAuditor.LooksLikeUnresolvedLocKey("combat.tab_overview"));
        Assert.True(UiLayoutAuditor.LooksLikeUnresolvedLocKey("[ai.bard.opener]"));
        Assert.True(UiLayoutAuditor.LooksLikeUnresolvedLocKey("actions.queue_manual"));

        Assert.False(UiLayoutAuditor.LooksLikeUnresolvedLocKey("Settings"));
        Assert.False(UiLayoutAuditor.LooksLikeUnresolvedLocKey("校验是否正常"));
        Assert.False(UiLayoutAuditor.LooksLikeUnresolvedLocKey("BardAI.dll"));
        Assert.False(UiLayoutAuditor.LooksLikeUnresolvedLocKey("timeline-api.json"));
        Assert.False(UiLayoutAuditor.LooksLikeUnresolvedLocKey("bard.cut_song"));
        Assert.False(UiLayoutAuditor.LooksLikeUnresolvedLocKey("bard.active_song"));
        Assert.False(UiLayoutAuditor.LooksLikeUnresolvedLocKey("v0.0.0.1"));
        Assert.False(UiLayoutAuditor.LooksLikeUnresolvedLocKey("Lv.100 | Brd"));
    }

    [Fact]
    public void AuditDetectsOutOfViewportZeroSizeOverflowOverlapAndLocKeyLeak()
    {
        var win = new UiWindowAuditInfo(
            "AEAssist4##MainWindow",
            new Vector2(20f, 20f),
            new Vector2(500f, 400f),
            new Vector2(28f, 48f),
            new Vector2(512f, 412f),
            new Vector2(0f, 120f),
            Visible: true,
            IsChild: false,
            IsPopup: false);

        var offscreenWin = new UiWindowAuditInfo(
            "Offscreen###off",
            new Vector2(1200f, 100f),
            new Vector2(400f, 200f),
            new Vector2(1208f, 128f),
            new Vector2(1592f, 292f),
            Vector2.Zero,
            Visible: true,
            IsChild: false,
            IsPopup: false);

        var nodes = new[]
        {
            MakeNode(0, win.Name, UiWidgetRole.Button, "tiny##1", new Vector2(40f, 60f), new Vector2(41f, 61f)),
            MakeNode(1, win.Name, UiWidgetRole.Button, "overflow##2", new Vector2(450f, 90f), new Vector2(560f, 114f)),
            MakeNode(2, win.Name, UiWidgetRole.Checkbox, "left##3", new Vector2(40f, 140f), new Vector2(140f, 164f)),
            MakeNode(3, win.Name, UiWidgetRole.Checkbox, "overlap##4", new Vector2(45f, 142f), new Vector2(145f, 166f)),
            MakeNode(4, win.Name, UiWidgetRole.Text, "combat.missing_key", new Vector2(40f, 200f), new Vector2(200f, 218f)),
            // Card 与 Text 为非交互/容器角色，不参与重叠告警
            MakeNode(5, win.Name, UiWidgetRole.Card, "card##c1", new Vector2(36f, 136f), new Vector2(200f, 230f)),
        };

        var findings = UiLayoutAuditor.Audit([win, offscreenWin], nodes, 1440, 900);

        Assert.Contains(findings, f => f.Rule == "WindowOutOfViewport" && f.WindowName == "Offscreen###off");
        Assert.Contains(findings, f => f.Rule == "ZeroSizeWidget" && f.Message.Contains("tiny##1"));
        Assert.Contains(findings, f => f.Rule == "HorizontalOverflow" && f.Message.Contains("overflow##2"));
        Assert.Contains(findings, f => f.Rule == "SiblingOverlap" && f.Message.Contains("left##3") && f.Message.Contains("overlap##4"));
        Assert.Contains(findings, f => f.Rule == "UnresolvedLocKey" && f.Message.Contains("combat.missing_key"));
    }

    private static UiWidgetNode MakeNode(int idx, string win, UiWidgetRole role, string rawId, Vector2 min, Vector2 max)
        => new(
            idx,
            win,
            win,
            role,
            rawId,
            UiAutomationProbe.StripLabel(rawId),
            (uint)(idx + 100),
            min,
            max,
            new Vector2(28f, 48f),
            new Vector2(512f, 412f),
            Hovered: false,
            Active: false,
            Visible: true,
            Enabled: true,
            Checked: null,
            ValueText: null,
            IsPopup: false);

    [Fact]
    public async Task HostCommandServiceRegistersSlashAeAndDispatchesSubcommandsAndUnregistersOnDispose()
    {
        var world = new SimulatedCombatWorld();
        var host = new MockDalamudHost(world);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        ServiceRegistrar.Register(services);

        using var provider = services.BuildServiceProvider();
        var commands = (MockCommandManager)provider.GetRequiredService<ICommandManager>();
        var mainWindow = provider.GetRequiredService<MainWindow>();
        var combat = provider.GetRequiredService<ICombatRoutineService>();
        var uiService = provider.GetRequiredService<IRotationUiService>();
        var hostCommands = provider.GetRequiredService<HostCommandService>();

        hostCommands.Register();
        Assert.True(commands.Commands.ContainsKey(HostCommandService.MainCommand));

        // /ae -> toggle MainWindow
        mainWindow.IsOpen = true;
        Assert.True(commands.ProcessCommand("/ae"));
        Assert.False(mainWindow.IsOpen);
        Assert.True(commands.ProcessCommand("/ae"));
        Assert.True(mainWindow.IsOpen);

        // /ae config -> 主窗口切到宿主设置页，再来一次退回模块页（主窗口本来就开着，所以不关）
        Assert.True(commands.ProcessCommand("/ae config"));
        Assert.True(mainWindow.SettingsShowing);
        Assert.True(commands.ProcessCommand("/ae config"));
        Assert.False(mainWindow.SettingsShowing);
        Assert.True(mainWindow.IsOpen);

        // 主窗口关着时 /ae config 顺带打开它；再来一次连窗口一起关上
        mainWindow.IsOpen = false;
        Assert.True(commands.ProcessCommand("/ae config"));
        Assert.True(mainWindow.SettingsShowing);
        Assert.True(commands.ProcessCommand("/ae config"));
        Assert.False(mainWindow.IsOpen);
        mainWindow.IsOpen = true;

        // /ae pause -> toggle pause, /ae stop -> stop
        combat.IsStopped = false;
        combat.IsPaused = false;
        combat.IsEnabled = true;
        Assert.True(commands.ProcessCommand("/ae pause"));
        Assert.True(combat.IsEnabled && combat.IsPaused && !combat.IsStopped);
        Assert.True(commands.ProcessCommand("/ae pause"));
        Assert.True(combat.IsEnabled && !combat.IsPaused && !combat.IsStopped);
        Assert.True(commands.ProcessCommand("/ae stop"));
        Assert.True(!combat.IsEnabled && combat.IsStopped);

        // /ae hub -> toggle AcrHubWindow on active IRotationUiSession
        var identity = new RotationIdentity(new("demo"), new("rot"));
        var uiDef = new RotationUi([], [], []);
        await using var uiSession = uiService.CreateSession(
            identity,
            PackageSessionKey.Create("demo"),
            Path.Combine(Path.GetTempPath(), "ae4-cmd-test-" + Guid.NewGuid().ToString("N")),
            uiDef,
            new HashSet<string>());
        uiService.SetCurrent(uiSession);
        try
        {
            Assert.False(uiSession.OverlayLayout.HubOpen);
            Assert.True(commands.ProcessCommand("/ae hub"));
            Assert.True(uiSession.OverlayLayout.HubOpen);
            Assert.True(commands.ProcessCommand("/ae hub"));
            Assert.False(uiSession.OverlayLayout.HubOpen);
        }
        finally
        {
            uiService.SetCurrent(null);
        }

        hostCommands.Dispose();
        Assert.False(commands.Commands.ContainsKey(HostCommandService.MainCommand));
    }
}
