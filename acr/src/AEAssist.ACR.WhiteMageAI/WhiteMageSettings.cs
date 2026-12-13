using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.WhiteMage;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>白魔法师面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配治疗开关、减伤热键、更新日志与窗格。</summary>
internal static class WhiteMageSettings
{
    public const string Heal = "heal";
    public const string Esuna = "esuna";
    public const string MovingLily = "moving_lily";
    public const string DelayCaress = "delay_caress";

    public const string HotkeyTemperance = "mit.party.temperance";
    public const string HotkeyLiturgy = "mit.party.liturgy";
    public const string HotkeyBenison = "mit.ally.benison";
    public const string HotkeySurecast = "util.anti_kb";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>白魔法师声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.whm.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.whm.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                Heal,
                "ai.whm.heal", // 自动治疗
                "ai.whm.short.heal", // 自动治疗
                defaultValue: true,
                sectionKey: "ai.whm.section.healing", // 治疗与驱散
                descriptionKey: "ai.whm.heal_hint",
                includeInOverlay: true)
            .AddToggle(
                Esuna,
                "ai.whm.esuna", // 自动康复
                "ai.whm.short.esuna", // 自动康复
                defaultValue: true,
                sectionKey: "ai.whm.section.healing", // 治疗与驱散
                descriptionKey: "ai.whm.esuna_hint",
                includeInOverlay: true)
            .AddToggle(
                MovingLily,
                "ai.whm.moving_lily", // 移动蓝花
                "ai.whm.short.moving_lily", // 移动蓝花
                defaultValue: true,
                sectionKey: "ai.whm.section.healing", // 治疗与驱散
                descriptionKey: "ai.whm.moving_lily_hint",
                includeInOverlay: true)
            .AddToggle(
                DelayCaress,
                "ai.whm.delay_caress", // 神爱延迟
                "ai.whm.short.delay_caress", // 神爱延迟
                defaultValue: false,
                sectionKey: "ai.whm.section.healing", // 治疗与驱散
                descriptionKey: "ai.whm.delay_caress_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyTemperance,
                "ai.whm.hotkey.temperance", // 节制
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyTemperance),
                iconActionId: WhiteMageActions.Temperance.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyLiturgy,
                "ai.whm.hotkey.liturgy", // 礼仪之铃
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyLiturgy),
                iconActionId: WhiteMageActions.Bell.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBenison,
                "ai.whm.hotkey.benison", // 神祝祷
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyBenison),
                iconActionId: WhiteMageActions.Benison.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeySurecast,
                "ai.whm.hotkey.surecast", // 沉稳咏唱
                new HotkeyChord(VirtualKeys.VK_4, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeySurecast),
                iconActionId: WhiteMageActions.Surecast.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.whm.changelog.4_1_0.title",
                "ai.whm.changelog.4_1_0.ui",
                "ai.whm.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.whm.changelog.4_0_0.title",
                "ai.whm.changelog.4_0_0.priority",
                "ai.whm.changelog.4_0_0.timeline")
            .Build();
}
