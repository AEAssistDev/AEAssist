using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Gunbreaker;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>绝枪战士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、退避热键、更新日志与窗格。</summary>
internal static class GunbreakerSettings
{
    public const string AutoPull = "auto-pull";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    private const string ShirkOtherTank = "shirk-other-tank";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>绝枪战士声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.gnb.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.gnb.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.gnb.auto_pull", // 自动拉怪并维持一仇（迷宫）
                "ai.gnb.short.auto_pull", // 自动拉怪
                defaultValue: false,
                sectionKey: "ai.gnb.section.pull", // 开怪与拉怪
                descriptionKey: "ai.gnb.auto_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                CountdownPull,
                "ai.gnb.countdown_pull", // 倒计时闪雷弹开怪
                "ai.gnb.short.countdown_pull", // 倒计时闪雷弹
                defaultValue: false,
                sectionKey: "ai.gnb.section.pull", // 开怪与拉怪
                descriptionKey: "ai.gnb.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.gnb.potion", // 双数分钟爆发使用力量药
                "ai.gnb.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.gnb.section.combat", // 战斗控制
                descriptionKey: "ai.gnb.potion_hint",
                includeInOverlay: true)
            .AddHotkey(
                ShirkOtherTank,
                "ai.gnb.hotkey.shirk_other_tank", // 退避给另一名坦克
                new HotkeyChord(VirtualKeys.VK_T, Control: true, Alt: true),
                new Binding(BindingKind.Command, nameof(GunbreakerCommands.ShirkOtherTank)),
                iconActionId: GunbreakerActions.Shirk.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.gnb.changelog.4_1_0.title",
                "ai.gnb.changelog.4_1_0.ui",
                "ai.gnb.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.gnb.changelog.4_0_0.title",
                "ai.gnb.changelog.4_0_0.priority",
                "ai.gnb.changelog.4_0_0.timeline")
            .Build();
}
