using System.Numerics;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Safety;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// ImGuiEx 里不碰 ImGui 状态的那一半：卡片标识、页签钳制、胶囊开关测量、状态栏映射、导航栏布局与指标格式化。
public sealed class ImGuiExTests
{
    [Fact]
    public void ACardKeepsTheSameIdentityOnEveryFrame()
    {
        var first = Card.MakeId("rotation", "Rotation");
        var second = Card.MakeId("rotation", "Rotation");

        Assert.Equal(first, second);
        Assert.NotEqual(first, Card.MakeId("timeline", "Rotation"));
        Assert.NotEqual(Card.MakeId("a", "Shared"), Card.MakeId("b", "Shared"));
    }

    [Fact]
    public void ACardWithoutAnyIdentityIsRejectedInsteadOfDriftingAgain()
    {
        Assert.Equal(Card.MakeId(null, "Rotation"), Card.MakeId("", "Rotation"));

        var error = Assert.Throws<InvalidOperationException>(() => Card.MakeId(null, null));
        Assert.Contains("Card.Id", error.Message);
        Assert.Contains("Card.Label", error.Message);
    }

    [Fact]
    public void TheSegmentedTabSelectionIsAnIndexClampedToTheAvailableSegments()
    {
        Assert.Equal(0, SegmentedTabs.ActiveIndex("never-seen", 4));
        Assert.Equal(0, SegmentedTabs.ActiveIndex("never-seen", 0));
        Assert.Equal(0, SegmentedTabs.ActiveIndex("never-seen", -1));
    }

    [Fact]
    public void PillTogglePureMeasurementComputesCapsuleRoundingAndPadding()
    {
        Assert.Equal(14f, PillToggle.ComputeRounding(28f));
        Assert.Equal(0.5f, PillToggle.ComputeRounding(0f));

        // 宽度至少等于高度，且包含左右内边距。
        Assert.Equal(new Vector2(28f, 28f), PillToggle.ComputePillSize(0f, 28f, 10f));
        Assert.Equal(new Vector2(74f, 28f), PillToggle.ComputePillSize(new Vector2(50f, 14f), 28f, 12f));

        // 无 ImGui 上下文的纯逻辑 Measure 会剥离 ##id 后缀并估算宽高。
        var measured = PillToggle.Measure("Burst##pill-burst", 28f, 12f);
        var plain = PillToggle.Measure("Burst", 28f, 12f);
        Assert.Equal(plain, measured);
        Assert.Equal(28f, measured.Y);
        Assert.True(measured.X > 28f);
    }

    [Fact]
    public void SegmentedStateBarMapsFlagsAndWidthsDeterministically()
    {
        Assert.Equal(CombatControlState.Running, SegmentedStateBar.MapState(isEnabled: true, isPaused: false, isStopped: false));
        Assert.Equal(CombatControlState.Paused, SegmentedStateBar.MapState(isEnabled: true, isPaused: true, isStopped: false));
        Assert.Equal(CombatControlState.Stopped, SegmentedStateBar.MapState(isEnabled: false, isPaused: false, isStopped: false));
        Assert.Equal(CombatControlState.Stopped, SegmentedStateBar.MapState(isEnabled: true, isPaused: false, isStopped: true));

        Assert.Equal(UiColors.StateRunning, SegmentedStateBar.StateAccentColor(CombatControlState.Running));
        Assert.Equal(UiColors.StatePaused, SegmentedStateBar.StateAccentColor(CombatControlState.Paused));
        Assert.Equal(UiColors.StateStopped, SegmentedStateBar.StateAccentColor(CombatControlState.Stopped));

        Assert.Equal(60f, SegmentedStateBar.ComputeSegmentWidth(20f, 60f, 10f));
        Assert.Equal(84f, SegmentedStateBar.ComputeSegmentWidth(60f, 60f, 12f));
    }

    [Fact]
    public void NavRailLayoutClampsPaneWidthsAndSelectedIndex()
    {
        var (rail, content) = NavRailLayout.ComputePaneWidths(availableWidth: 680f, railWidth: 165f, minContentWidth: 220f, spacing: 8f);
        Assert.Equal(165f, rail);
        Assert.Equal(680f - 165f - 8f, content);

        // 窄窗口下压缩导航栏，确保内容区至少保留最小宽度。
        var (tightRail, tightContent) = NavRailLayout.ComputePaneWidths(availableWidth: 340f, railWidth: 200f, minContentWidth: 220f, spacing: 8f);
        Assert.Equal(112f, tightRail);
        Assert.Equal(220f, tightContent);

        Assert.Equal(0, NavRailLayout.ClampSelectedIndex(3, 0));
        Assert.Equal(0, NavRailLayout.ClampSelectedIndex(-2, 4));
        Assert.Equal(3, NavRailLayout.ClampSelectedIndex(10, 4));
    }

    [Fact]
    public void MetricGridClampsAndFormatsProgressFractions()
    {
        Assert.Equal(0f, MetricGrid.ClampFraction(-0.5f));
        Assert.Equal(0f, MetricGrid.ClampFraction(float.NaN));
        Assert.Equal(0f, MetricGrid.ClampFraction(float.PositiveInfinity));
        Assert.Equal(1f, MetricGrid.ClampFraction(1.4f));
        Assert.Equal(0.42f, MetricGrid.ClampFraction(0.42f));

        Assert.Equal("0%", MetricGrid.FormatPercent(-1f));
        Assert.Equal("75%", MetricGrid.FormatPercent(0.75f));
        Assert.Equal("100%", MetricGrid.FormatPercent(1.5f));
    }
}
