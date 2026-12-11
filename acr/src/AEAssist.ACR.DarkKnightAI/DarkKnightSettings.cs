using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.DarkKnight;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>暗黑骑士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、退避热键、更新日志与窗格。</summary>
internal static class DarkKnightSettings
{
    public const string AutoPull = "auto-pull";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    private const string ShirkOtherTank = "shirk-other-tank";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>暗黑骑士声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.drk.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.drk.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.drk.auto_pull", // 自动拉怪并维持一仇（迷宫）
                "ai.drk.short.auto_pull", // 自动拉怪
                defaultValue: false,
                sectionKey: "ai.drk.section.pull", // 开怪与拉怪
                descriptionKey: "ai.drk.auto_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                CountdownPull,
                "ai.drk.countdown_pull", // 倒计时伤残开怪
                "ai.drk.short.countdown_pull", // 倒计时伤残
                defaultValue: false,
                sectionKey: "ai.drk.section.pull", // 开怪与拉怪
                descriptionKey: "ai.drk.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.drk.potion", // 双数分钟爆发使用力量药
                "ai.drk.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.drk.section.combat", // 战斗控制
                descriptionKey: "ai.drk.potion_hint",
                includeInOverlay: true)
            .AddHotkey(
                ShirkOtherTank,
                "ai.drk.hotkey.shirk_other_tank", // 退避给另一名坦克
                new HotkeyChord(VirtualKeys.VK_T, Control: true, Alt: true),
                new Binding(BindingKind.Command, nameof(DarkKnightCommands.ShirkOtherTank)),
                iconActionId: DarkKnightActions.Shirk.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.0.0",
                "2026-12-11",
                "ai.drk.changelog.4_0_0.title",
                "ai.drk.changelog.4_0_0.priority",
                "ai.drk.changelog.4_0_0.timeline",
                "ai.drk.changelog.4_0_0.debug")
            .Build();
}
