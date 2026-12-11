using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.BlueMage;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>青魔法师面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配治疗/爆发开关、减伤热键与更新日志。</summary>
internal static class BlueMageSettings
{
    public const string Heal = "heal";
    public const string Cleanse = "cleanse";
    public const string MoonFlute = "moon_flute";
    public const string FinalSting = "final_sting";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>青魔法师声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.blu.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.blu.overlay.hotkeys_title", defaultPerRow: 5)
            .AddToggle(
                Heal,
                "ai.blu.heal", // 自动治疗
                "ai.blu.short.heal", // 自动治疗
                defaultValue: true,
                sectionKey: "ai.blu.section.healing", // 治疗与驱散
                descriptionKey: "ai.blu.heal_hint",
                includeInOverlay: true)
            .AddToggle(
                Cleanse,
                "ai.blu.cleanse", // 自动蜕皮驱散
                "ai.blu.short.cleanse", // 蜕皮驱散
                defaultValue: true,
                sectionKey: "ai.blu.section.healing", // 治疗与驱散
                descriptionKey: "ai.blu.cleanse_hint",
                includeInOverlay: true)
            .AddToggle(
                MoonFlute,
                "ai.blu.moon_flute", // 自动月之笛爆发
                "ai.blu.short.moon_flute", // 月之笛
                defaultValue: true,
                sectionKey: "ai.blu.section.burst", // 爆发与输出
                descriptionKey: "ai.blu.moon_flute_hint",
                includeInOverlay: true)
            .AddToggle(
                FinalSting,
                "ai.blu.final_sting", // 终战终极针斩杀
                "ai.blu.short.final_sting", // 终极针
                defaultValue: false,
                sectionKey: "ai.blu.section.burst", // 爆发与输出
                descriptionKey: "ai.blu.final_sting_hint",
                includeInOverlay: true)
            .AddHotkey(
                BlueMageCommands.CommandAddle,
                "ai.blu.hotkey.addle", // 昏乱
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, BlueMageCommands.CommandAddle),
                iconActionId: BlueMageActions.Addle.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                BlueMageCommands.CommandGobskin,
                "ai.blu.hotkey.gobskin", // 哥布防御
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, BlueMageCommands.CommandGobskin),
                iconActionId: BlueMageActions.Gobskin.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                BlueMageCommands.CommandDiamondback,
                "ai.blu.hotkey.diamondback", // 超硬化
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, BlueMageCommands.CommandDiamondback),
                iconActionId: BlueMageActions.Diamondback.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                BlueMageCommands.CommandExuviation,
                "ai.blu.hotkey.exuviation", // 蜕皮
                new HotkeyChord(VirtualKeys.VK_4, Control: true, Alt: true),
                new Binding(BindingKind.Command, BlueMageCommands.CommandExuviation),
                iconActionId: BlueMageActions.Exuviation.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                BlueMageCommands.CommandSurecast,
                "ai.blu.hotkey.surecast", // 沉稳咏唱
                new HotkeyChord(VirtualKeys.VK_5, Control: true, Alt: true),
                new Binding(BindingKind.Command, BlueMageCommands.CommandSurecast),
                iconActionId: BlueMageActions.Surecast.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.blu.changelog.4_1_0.title",
                "ai.blu.changelog.4_1_0.burst",
                "ai.blu.changelog.4_1_0.ui")
            .Build();
}
