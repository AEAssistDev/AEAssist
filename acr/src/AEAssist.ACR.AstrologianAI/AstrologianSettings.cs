using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Astrologian;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>占星术士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配开关、热键、更新日志与浮层窗格。</summary>
internal static class AstrologianSettings
{
    public const string Heal = "heal";
    public const string Esuna = "esuna";

    public const string DivinationStar = "divination_star";
    public const string HotkeyDetonateStar = "ast.detonate_star";
    public const string HotkeyCollectiveUnconscious = "mit.party.collective_unconscious";
    public const string HotkeyNeutralSect = "mit.party.neutral_sect";
    public const string HotkeyExaltation = "mit.ally.exaltation";
    public const string HotkeySurecast = "util.anti_kb";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>占星术士声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.ast.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.ast.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                Heal,
                "ai.ast.heal", // 自动治疗
                "ai.ast.short.heal", // 自动治疗
                defaultValue: true,
                sectionKey: "ai.ast.section.healing", // 治疗与驱散
                descriptionKey: "ai.ast.heal_hint",
                includeInOverlay: true)
            .AddToggle(
                Esuna,
                "ai.ast.esuna", // 自动康复
                "ai.ast.short.esuna", // 自动康复
                defaultValue: true,
                sectionKey: "ai.ast.section.healing", // 治疗与驱散
                descriptionKey: "ai.ast.esuna_hint",
                includeInOverlay: true)
            .AddToggle(
                DivinationStar,
                "ai.ast.divination_star", // 占卜地星
                "ai.ast.short.divination_star", // 占卜地星
                defaultValue: false,
                sectionKey: "ai.ast.section.healing", // 治疗与驱散
                descriptionKey: "ai.ast.divination_star_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyCollectiveUnconscious,
                "ai.ast.hotkey.collective_unconscious", // 命运之轮
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyCollectiveUnconscious),
                iconActionId: AstrologianActions.CollectiveUnconscious.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyNeutralSect,
                "ai.ast.hotkey.neutral_sect", // 中间学派
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyNeutralSect),
                iconActionId: AstrologianActions.NeutralSect.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyExaltation,
                "ai.ast.hotkey.exaltation", // 擢升
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyExaltation),
                iconActionId: AstrologianActions.Exaltation.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeySurecast,
                "ai.ast.hotkey.surecast", // 沉稳咏唱
                new HotkeyChord(VirtualKeys.VK_4, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeySurecast),
                iconActionId: AstrologianActions.Surecast.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyDetonateStar,
                "ai.ast.hotkey.detonate_star", // 引爆地星
                new HotkeyChord(VirtualKeys.VK_5, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyDetonateStar),
                iconActionId: AstrologianActions.StellarDetonation.CanonicalId,
                combatOnly: false, // 倒计时预放后也允许主动引爆；命令自身校验两阶段状态。
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.ast.changelog.4_1_0.title",
                "ai.ast.changelog.4_1_0.ui",
                "ai.ast.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-12-11",
                "ai.ast.changelog.4_0_0.title",
                "ai.ast.changelog.4_0_0.priority",
                "ai.ast.changelog.4_0_0.timeline")
            .Build();
}
