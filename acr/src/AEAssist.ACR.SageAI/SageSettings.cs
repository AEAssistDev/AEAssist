using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Sage;

namespace AEAssist.ACR.SageAI;

/// <summary>贤者面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配治疗/心关/驱散开关、减伤热键与更新日志。</summary>
internal static class SageSettings
{
    public const string Heal = "heal";
    public const string Esuna = "esuna";
    public const string AutoKardia = "auto_kardia";

    public const string HotkeyKerachole = "mit.party.kerachole";
    public const string HotkeyHolos = "mit.party.holos";
    public const string HotkeyPanhaima = "mit.party.panhaima";
    public const string HotkeySurecast = "util.anti_kb";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>贤者声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.sge.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.sge.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                Heal,
                "ai.sge.heal", // 自动治疗
                "ai.sge.short.heal", // 自动治疗
                defaultValue: true,
                sectionKey: "ai.sge.section.healing", // 治疗、心关与驱散
                descriptionKey: "ai.sge.heal_hint",
                includeInOverlay: true)
            .AddToggle(
                Esuna,
                "ai.sge.esuna", // 自动康复
                "ai.sge.short.esuna", // 自动康复
                defaultValue: true,
                sectionKey: "ai.sge.section.healing", // 治疗、心关与驱散
                descriptionKey: "ai.sge.esuna_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoKardia,
                "ai.sge.auto_kardia", // 自动心关
                "ai.sge.short.auto_kardia", // 自动心关
                defaultValue: true,
                sectionKey: "ai.sge.section.healing", // 治疗、心关与驱散
                descriptionKey: "ai.sge.auto_kardia_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyKerachole,
                "ai.sge.hotkey.kerachole", // 坚角清汁
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyKerachole),
                iconActionId: SageActions.Kerachole.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyHolos,
                "ai.sge.hotkey.holos", // 整体论
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyHolos),
                iconActionId: SageActions.Holos.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyPanhaima,
                "ai.sge.hotkey.panhaima", // 泛输血
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyPanhaima),
                iconActionId: SageActions.Panhaima.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeySurecast,
                "ai.sge.hotkey.surecast", // 沉稳咏唱
                new HotkeyChord(VirtualKeys.VK_4, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeySurecast),
                iconActionId: SageActions.Surecast.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.sge.changelog.4_1_0.title",
                "ai.sge.changelog.4_1_0.ui",
                "ai.sge.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-12-11",
                "ai.sge.changelog.4_0_0.title",
                "ai.sge.changelog.4_0_0.priority",
                "ai.sge.changelog.4_0_0.timeline")
            .Build();
}
