using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Paladin;

namespace AEAssist.ACR.PaladinAI;

/// <summary>骑士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、退避热键、更新日志与窗格。</summary>
internal static class PaladinSettings
{
    public const string AutoPull = "auto-pull";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    private const string ShirkOtherTank = "shirk-other-tank";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>骑士声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.pld.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.pld.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.pld.auto_pull", // 自动拉怪并维持一仇（迷宫）
                "ai.pld.short.auto_pull", // 自动拉怪
                defaultValue: false,
                sectionKey: "ai.pld.section.pull", // 开怪与拉怪
                descriptionKey: "ai.pld.auto_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                CountdownPull,
                "ai.pld.countdown_pull", // 倒计时远程开怪
                "ai.pld.short.countdown_pull", // 倒计时开怪
                defaultValue: false,
                sectionKey: "ai.pld.section.pull", // 开怪与拉怪
                descriptionKey: "ai.pld.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.pld.potion", // 双数分钟爆发使用力量药
                "ai.pld.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.pld.section.combat", // 战斗控制
                descriptionKey: "ai.pld.potion_hint",
                includeInOverlay: true)
            .AddHotkey(
                ShirkOtherTank,
                "ai.pld.hotkey.shirk_other_tank", // 退避给另一名坦克
                new HotkeyChord(VirtualKeys.VK_T, Control: true, Alt: true),
                new Binding(BindingKind.Command, nameof(PaladinCommands.ShirkOtherTank)),
                iconActionId: PaladinActions.Shirk.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.pld.changelog.4_1_0.title",
                "ai.pld.changelog.4_1_0.ui",
                "ai.pld.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-12-11",
                "ai.pld.changelog.4_0_0.title",
                "ai.pld.changelog.4_0_0.priority",
                "ai.pld.changelog.4_0_0.timeline")
            .Build();
}
