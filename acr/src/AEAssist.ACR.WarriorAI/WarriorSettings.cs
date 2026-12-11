using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Warrior;

namespace AEAssist.ACR.WarriorAI;

/// <summary>战士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、退避热键、更新日志与窗格。</summary>
internal static class WarriorSettings
{
    public const string AutoPull = "auto-pull";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    private const string ShirkOtherTank = "shirk-other-tank";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>战士声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.war.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.war.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.war.auto_pull", // 自动拉怪并维持一仇（迷宫）
                "ai.war.short.auto_pull", // 自动拉怪
                defaultValue: false,
                sectionKey: "ai.war.section.pull", // 开怪与拉怪
                descriptionKey: "ai.war.auto_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                CountdownPull,
                "ai.war.countdown_pull", // 倒计时飞斧开怪
                "ai.war.short.countdown_pull", // 倒计时飞斧
                defaultValue: false,
                sectionKey: "ai.war.section.pull", // 开怪与拉怪
                descriptionKey: "ai.war.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.war.potion", // 双数分钟爆发使用力量药
                "ai.war.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.war.section.combat", // 战斗控制
                descriptionKey: "ai.war.potion_hint",
                includeInOverlay: true)
            .AddHotkey(
                ShirkOtherTank,
                "ai.war.hotkey.shirk_other_tank", // 退避给另一名坦克
                new HotkeyChord(VirtualKeys.VK_T, Control: true, Alt: true),
                new Binding(BindingKind.Command, nameof(WarriorCommands.ShirkOtherTank)),
                iconActionId: WarriorActions.Shirk.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.war.changelog.4_1_0.title",
                "ai.war.changelog.4_1_0.ui",
                "ai.war.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.war.changelog.4_0_0.title",
                "ai.war.changelog.4_0_0.priority",
                "ai.war.changelog.4_0_0.timeline")
            .Build();
}
