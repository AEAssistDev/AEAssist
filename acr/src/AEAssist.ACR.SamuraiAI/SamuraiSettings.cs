using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>武士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、更新日志与窗格。</summary>
internal static class SamuraiSettings
{
    public const string AutoTrueNorth = "auto-true-north";
    public const string Potion = "potion";
    public const string CountdownPull = "countdown-pull";
    public const string DungeonSaveBurst = "dungeon-save-burst";

    public const string OverlayPaneControls = "controls";

    /// <summary>武士声明的完整 UI、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.sam.overlay.controls_title", defaultPerRow: 4)
            .AddToggle(
                AutoTrueNorth,
                "ai.sam.auto_true_north", // 自动真北覆盖月光/花车身位
                "ai.sam.short.auto_true_north", // 自动真北
                defaultValue: true,
                sectionKey: "ai.sam.section.combat", // 战斗控制
                descriptionKey: "ai.sam.auto_true_north_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.sam.potion", // 双数分钟爆发使用刚力药
                "ai.sam.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.sam.section.combat", // 战斗控制
                descriptionKey: "ai.sam.potion_hint",
                includeInOverlay: true)
            .AddToggle(
                CountdownPull,
                "ai.sam.countdown_pull", // 倒计时燕飞开怪
                "ai.sam.short.countdown_pull", // 倒计时燕飞
                defaultValue: false,
                sectionKey: "ai.sam.section.combat", // 战斗控制
                descriptionKey: "ai.sam.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.sam.dungeon_save_burst", // 副本道中保留爆发
                "ai.sam.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.sam.section.dungeon", // 副本与日随
                descriptionKey: "ai.sam.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.sam.changelog.4_1_0.title",
                "ai.sam.changelog.4_1_0.rotation",
                "ai.sam.changelog.4_1_0.timeline")
            .Build();
}
