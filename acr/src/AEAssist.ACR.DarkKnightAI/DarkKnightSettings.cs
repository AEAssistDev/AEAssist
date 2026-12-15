using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.DarkKnight;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>暗黑骑士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、退避热键、更新日志与窗格。</summary>
internal static class DarkKnightSettings
{
    public const string AutoPull = "auto-pull";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    public const string AutoInterrupt = "auto-interrupt";
    public const string DungeonSaveBurst = "dungeon-save-burst";
    public const string EmergencyAllyTbn = "emergency-ally-tbn";
    private const string ShirkOtherTank = "shirk-other-tank";

    public const string MutAutoPullOn = "mut.auto_pull.on";
    public const string MutAutoPullOff = "mut.auto_pull.off";
    public const string MutEmergencyAllyTbnOff = "mut.emergency_ally_tbn.off";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";
    public const string MutAutoInterruptOn = "mut.auto_interrupt.on";
    public const string MutPotionOff = "mut.potion.off";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>暗黑骑士声明的完整 UI、热键、变更、预设、更新日志与浮层窗格。</summary>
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
            .AddToggle(
                AutoInterrupt,
                "ai.drk.auto_interrupt", // 自动打断可打断读条（插言）
                "ai.drk.short.auto_interrupt", // 自动打断
                defaultValue: true,
                sectionKey: "ai.drk.section.combat", // 战斗控制
                descriptionKey: "ai.drk.auto_interrupt_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.drk.dungeon_save_burst", // 四人本残血波次保留爆发
                "ai.drk.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.drk.section.combat", // 战斗控制
                descriptionKey: "ai.drk.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddToggleSetting(
                EmergencyAllyTbn,
                "ai.drk.emergency_ally_tbn", // 紧急破低保队友至黑之夜
                defaultValue: false,
                sectionKey: "ai.drk.section.combat", // 战斗控制
                descriptionKey: "ai.drk.emergency_ally_tbn_hint")
            .AddHotkey(
                ShirkOtherTank,
                "ai.drk.hotkey.shirk_other_tank", // 退避给另一名坦克
                new HotkeyChord(VirtualKeys.VK_T, Control: true, Alt: true),
                new Binding(BindingKind.Command, nameof(DarkKnightCommands.ShirkOtherTank)),
                iconActionId: DarkKnightActions.Shirk.CanonicalId,
                includeInOverlay: true)
            .AddMutation(MutAutoPullOn, AutoPull, SettingValue.FromBool(true), "Enable dungeon trash auto-pull")
            .AddMutation(MutAutoPullOff, AutoPull, SettingValue.FromBool(false), "Disable dungeon trash auto-pull")
            .AddMutation(MutEmergencyAllyTbnOff, EmergencyAllyTbn, SettingValue.FromBool(false), "Disable emergency ally The Blackest Night MP-reserve override")
            .AddMutation(MutDungeonSaveBurstOn, DungeonSaveBurst, SettingValue.FromBool(true), "Save burst on dying dungeon packs")
            .AddMutation(MutDungeonSaveBurstOff, DungeonSaveBurst, SettingValue.FromBool(false), "Spend burst normally without dungeon trash hold")
            .AddMutation(MutAutoInterruptOn, AutoInterrupt, SettingValue.FromBool(true), "Enable automatic Interject on interruptible casts")
            .AddMutation(MutPotionOff, Potion, SettingValue.FromBool(false), "Disable burst strength potion")
            .AddPreset(
                PresetHighEnd,
                MutAutoPullOff,
                MutEmergencyAllyTbnOff,
                MutDungeonSaveBurstOff,
                MutAutoInterruptOn)
            .AddPreset(
                PresetDungeon,
                MutAutoPullOn,
                MutDungeonSaveBurstOn,
                MutAutoInterruptOn,
                MutPotionOff)
            .AddChangelog(
                "4.1.0",
                "2026-12-15",
                "ai.drk.changelog.4_1_0.title",
                "ai.drk.changelog.4_1_0.dungeon",
                "ai.drk.changelog.4_1_0.safety",
                "ai.drk.changelog.4_1_0.fixes")
            .AddChangelog(
                "4.0.0",
                "2026-12-11",
                "ai.drk.changelog.4_0_0.title",
                "ai.drk.changelog.4_0_0.priority",
                "ai.drk.changelog.4_0_0.timeline",
                "ai.drk.changelog.4_0_0.debug")
            .Build();
}
