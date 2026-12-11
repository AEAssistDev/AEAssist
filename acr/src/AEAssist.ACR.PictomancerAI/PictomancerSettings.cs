using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>绘灵法师面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配倒计时开怪开关、更新日志与浮层窗格。</summary>
internal static class PictomancerSettings
{
    public const string AutoPull = PictomancerOpener.AutoPull;
    public const string OverlayPaneControls = "controls";

    /// <summary>绘灵法师声明的完整 UI、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.pct.overlay.controls_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.pct.countdown_pull", // 倒计时预读彩虹点滴
                "ai.pct.short.countdown_pull", // 倒计时开怪
                defaultValue: true,
                sectionKey: "ai.pct.section.opener", // 开怪与起手
                descriptionKey: "ai.pct.countdown_pull_hint",
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.pct.changelog.4_1_0.title",
                "ai.pct.changelog.4_1_0.ui",
                "ai.pct.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.pct.changelog.4_0_0.title",
                "ai.pct.changelog.4_0_0.priority",
                "ai.pct.changelog.4_0_0.timeline")
            .Build();
}
