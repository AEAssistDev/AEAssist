using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、热键、设置、更新日志与窗格。</summary>
internal static class MachinistSettings
{
    public const string WildfireBossOnly = "wildfire-boss-only";
    public const string RobotBattery = "robot-battery";
    public const string DungeonSaveBurst = "dungeon-save-burst";
    public const string AutoInterrupt = "auto-interrupt";
    public const string AutomaticRobotBattery = "auto";

    public const string MutAutoInterruptOn = "mut.auto_interrupt.on";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";
    public const string MutWildfireBossOnlyOn = "mut.wildfire_boss_only.on";
    public const string MutWildfireBossOnlyOff = "mut.wildfire_boss_only.off";
    public const string MutRobotBatteryAuto = "mut.robot_battery.auto";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    public const string HotkeyTactician = "mit.party.tactician";
    public const string HotkeyDismantle = "mit.party.dismantle";
    public const string HotkeyArmsLength = "util.anti_kb";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    private static readonly IReadOnlyList<UiOption> RobotBatteryOptions =
    [
        new(AutomaticRobotBattery, "ai.mch.robot_battery_auto"),
        new("50", "ai.mch.robot_battery_50"),
        new("60", "ai.mch.robot_battery_60"),
        new("70", "ai.mch.robot_battery_70"),
        new("80", "ai.mch.robot_battery_80"),
        new("90", "ai.mch.robot_battery_90"),
        new("100", "ai.mch.robot_battery_100"),
    ];

    /// <summary>机工士声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.mch.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.mch.overlay.hotkeys_title", defaultPerRow: 4)
            .AddSelectSetting(
                RobotBattery,
                "ai.mch.robot_battery", // 召唤电能
                AutomaticRobotBattery,
                RobotBatteryOptions,
                sectionKey: "ai.mch.section.combat", // 战斗控制
                descriptionKey: "ai.mch.robot_battery_hint",
                isControl: true)
            .AddToggleSetting(
                WildfireBossOnly,
                "ai.mch.wildfire_boss_only", // 野火仅用于 Boss
                defaultValue: false,
                sectionKey: "ai.mch.section.burst", // 爆发对齐
                descriptionKey: "ai.mch.wildfire_boss_only_hint")
            .AddToggle(
                DungeonSaveBurst,
                "ai.mch.dungeon_save_burst", // 副本道中保留爆发
                "ai.mch.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.mch.section.combat", // 战斗控制
                descriptionKey: "ai.mch.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoInterrupt,
                "ai.mch.auto_interrupt", // 自动打断可打断读条（伤头）
                "ai.mch.short.auto_interrupt", // 自动打断
                defaultValue: true,
                sectionKey: "ai.mch.section.combat", // 战斗控制
                descriptionKey: "ai.mch.auto_interrupt_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyTactician,
                "ai.mch.hotkey.tactician", // 策动
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyTactician),
                iconActionId: MachinistActions.Tactician.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyDismantle,
                "ai.mch.hotkey.dismantle", // 武装解除
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyDismantle),
                iconActionId: MachinistActions.Dismantle.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyArmsLength,
                "ai.mch.hotkey.arms_length", // 亲疏自行
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyArmsLength),
                iconActionId: MachinistActions.ArmsLength.CanonicalId,
                includeInOverlay: true)
            .AddMutation(MutAutoInterruptOn, AutoInterrupt, SettingValue.FromBool(true), "Enable automatic Head Graze on interruptible casts")
            .AddMutation(MutDungeonSaveBurstOn, DungeonSaveBurst, SettingValue.FromBool(true), "Save burst on dying dungeon packs and reserve 1 Drill/Reassemble charge for bosses")
            .AddMutation(MutDungeonSaveBurstOff, DungeonSaveBurst, SettingValue.FromBool(false), "Spend burst normally without dungeon trash hold")
            .AddMutation(MutWildfireBossOnlyOn, WildfireBossOnly, SettingValue.FromBool(true), "Restrict automatic Wildfire to bosses and striking dummies")
            .AddMutation(MutWildfireBossOnlyOff, WildfireBossOnly, SettingValue.FromBool(false), "Allow automatic Wildfire on any valid target")
            .AddMutation(MutRobotBatteryAuto, RobotBattery, SettingValue.FromOptionKey(AutomaticRobotBattery), "Automatically summon Automaton Queen on burst or overcap")
            .AddPreset(
                PresetHighEnd,
                MutDungeonSaveBurstOff,
                MutWildfireBossOnlyOff,
                MutRobotBatteryAuto,
                MutAutoInterruptOn)
            .AddPreset(
                PresetDungeon,
                MutDungeonSaveBurstOn,
                MutWildfireBossOnlyOn,
                MutRobotBatteryAuto,
                MutAutoInterruptOn)
            .AddChangelog(
                "4.2.0",
                "2026-12-15",
                "ai.mch.changelog.4_2_0.title",
                "ai.mch.changelog.4_2_0.channel",
                "ai.mch.changelog.4_2_0.dungeon",
                "ai.mch.changelog.4_2_0.presets")
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.mch.changelog.4_1_0.title",
                "ai.mch.changelog.4_1_0.ui",
                "ai.mch.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.mch.changelog.4_0_0.title",
                "ai.mch.changelog.4_0_0.priority",
                "ai.mch.changelog.4_0_0.timeline")
            .Build();
}
