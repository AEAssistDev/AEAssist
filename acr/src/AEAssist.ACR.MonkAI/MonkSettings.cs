using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Monk.MonkActions;

namespace AEAssist.ACR.MonkAI;

/// <summary>武僧面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配开怪准备、爆发药、热键与浮层窗格。</summary>
internal static class MonkSettings
{
    public const string AutoMeditation = "auto-meditation";
    public const string AutoFormShift = "auto-form-shift";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    public const string AutoTrueNorth = "auto-true-north";
    public const string DungeonSaveBurst = "dungeon-save-burst";

    public const string HotkeyFeint = "mit.party.feint";
    public const string HotkeyMantra = "mit.party.mantra";
    public const string HotkeyRiddleOfEarth = "mit.self.riddle_of_earth";
    public const string HotkeyTrueNorth = "util.true_north";
    public const string HotkeyArmsLength = "util.anti_kb";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>武僧声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.mnk.overlay.controls_title", defaultPerRow: 5)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.mnk.overlay.hotkeys_title", defaultPerRow: 5)
            .AddToggle(
                AutoMeditation,
                "ai.mnk.auto_meditation", // 战前与停手自动积蓄斗气
                "ai.mnk.short.auto_meditation", // 自动斗气
                defaultValue: true,
                sectionKey: "ai.mnk.section.opener", // 开怪与准备
                descriptionKey: "ai.mnk.auto_meditation_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoFormShift,
                "ai.mnk.auto_form_shift", // 倒计时与停手自动演武
                "ai.mnk.short.auto_form_shift", // 自动演武
                defaultValue: true,
                sectionKey: "ai.mnk.section.opener", // 开怪与准备
                descriptionKey: "ai.mnk.auto_form_shift_hint",
                includeInOverlay: true)
            .AddToggle(
                CountdownPull,
                "ai.mnk.countdown_pull", // 倒计时结束自动开怪
                "ai.mnk.short.countdown_pull", // 倒计时开怪
                defaultValue: false,
                sectionKey: "ai.mnk.section.opener", // 开怪与准备
                descriptionKey: "ai.mnk.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.mnk.potion", // 偶数分钟爆发使用力量药
                "ai.mnk.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.mnk.section.combat", // 战斗控制
                descriptionKey: "ai.mnk.potion_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoTrueNorth,
                "ai.mnk.auto_true_north", // 自动使用真北补身位
                "ai.mnk.short.auto_true_north", // 自动真北
                defaultValue: false,
                sectionKey: "ai.mnk.section.combat", // 战斗控制
                descriptionKey: "ai.mnk.auto_true_north_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.mnk.dungeon_save_burst", // 副本道中保留爆发
                "ai.mnk.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.mnk.section.dungeon", // 副本与日随
                descriptionKey: "ai.mnk.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyFeint,
                "ai.mnk.hotkey.feint", // 牵制（目标减伤）
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyFeint),
                iconActionId: Feint.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyMantra,
                "ai.mnk.hotkey.mantra", // 真言（团队受疗提高）
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyMantra),
                iconActionId: Mantra.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyRiddleOfEarth,
                "ai.mnk.hotkey.riddle_of_earth", // 金刚极意 / 金刚周天
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyRiddleOfEarth),
                iconActionId: RiddleOfEarth.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyTrueNorth,
                "ai.mnk.hotkey.true_north", // 真北（无视身位）
                new HotkeyChord(VirtualKeys.VK_4, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyTrueNorth),
                iconActionId: TrueNorth.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyArmsLength,
                "ai.mnk.hotkey.arms_length", // 亲疏自行（防击退）
                new HotkeyChord(VirtualKeys.VK_5, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyArmsLength),
                iconActionId: ArmsLength.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.mnk.changelog.4_1_0.title",
                "ai.mnk.changelog.4_1_0.ui",
                "ai.mnk.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.mnk.changelog.4_0_0.title",
                "ai.mnk.changelog.4_0_0.priority",
                "ai.mnk.changelog.4_0_0.timeline")
            .Build();
}
