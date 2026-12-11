using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>赤魔法师面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配倒计时开怪开关、更新日志与浮层窗格。</summary>
internal static class RedMageSettings
{
    public const string AutoPull = RedMageOpener.AutoPull;
    public const string OverlayPaneControls = "controls";

    /// <summary>赤魔法师声明的完整 UI、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.rdm.overlay.controls_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.rdm.countdown_pull", // 倒计时预读赤暴风/赤疾风
                "ai.rdm.short.countdown_pull", // 倒计时开怪
                defaultValue: true,
                sectionKey: "ai.rdm.section.opener", // 开怪与起手
                descriptionKey: "ai.rdm.countdown_pull_hint",
                includeInOverlay: true)
            .AddChangelog(
                "7.58.0",
                "2026-12-11",
                "ai.rdm.changelog.7_58_0.title",
                "ai.rdm.changelog.7_58_0.rotation",
                "ai.rdm.changelog.7_58_0.timeline")
            .Build();
}
