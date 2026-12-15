using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Warrior;

namespace AEAssist.ACR.WarriorAI;

/// <summary>战士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、退避热键、更新日志与窗格。</summary>
internal static class WarriorSettings
{
    public const string AutoPull = "auto-pull";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    public const string AutoInterrupt = "auto-interrupt";
    public const string DungeonSaveBurst = "dungeon-save-burst";
    public const string HoldOnslaughtWhileMoving = "hold-onslaught-moving";
    private const string ShirkOtherTank = "shirk-other-tank";

    public const string MutAutoPullOn = "mut.auto_pull.on";
    public const string MutAutoPullOff = "mut.auto_pull.off";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";
    public const string MutAutoInterruptOn = "mut.auto_interrupt.on";
    public const string MutHoldOnslaughtMovingOn = "mut.hold_onslaught_moving.on";
    public const string MutPotionOff = "mut.potion.off";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>战士声明的完整 UI、热键、变更、预设、更新日志与浮层窗格。</summary>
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
            .AddToggle(
                AutoInterrupt,
                "ai.war.auto_interrupt", // 自动打断可打断读条（插言）
                "ai.war.short.auto_interrupt", // 自动打断
                defaultValue: true,
                sectionKey: "ai.war.section.combat", // 战斗控制
                descriptionKey: "ai.war.auto_interrupt_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.war.dungeon_save_burst", // 四人本残血波次保留爆发
                "ai.war.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.war.section.combat", // 战斗控制
                descriptionKey: "ai.war.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddToggleSetting(
                HoldOnslaughtWhileMoving,
                "ai.war.hold_onslaught_moving", // 移动时暂缓猛攻突进
                defaultValue: true,
                sectionKey: "ai.war.section.combat", // 战斗控制
                descriptionKey: "ai.war.hold_onslaught_moving_hint")
            .AddHotkey(
                ShirkOtherTank,
                "ai.war.hotkey.shirk_other_tank", // 退避给另一名坦克
                new HotkeyChord(VirtualKeys.VK_T, Control: true, Alt: true),
                new Binding(BindingKind.Command, nameof(WarriorCommands.ShirkOtherTank)),
                iconActionId: WarriorActions.Shirk.CanonicalId,
                includeInOverlay: true)
            .AddMutation(MutAutoPullOn, AutoPull, SettingValue.FromBool(true), "Enable dungeon trash auto-pull")
            .AddMutation(MutAutoPullOff, AutoPull, SettingValue.FromBool(false), "Disable dungeon trash auto-pull")
            .AddMutation(MutDungeonSaveBurstOn, DungeonSaveBurst, SettingValue.FromBool(true), "Save burst on dying dungeon packs")
            .AddMutation(MutDungeonSaveBurstOff, DungeonSaveBurst, SettingValue.FromBool(false), "Spend burst normally without dungeon trash hold")
            .AddMutation(MutAutoInterruptOn, AutoInterrupt, SettingValue.FromBool(true), "Enable automatic Interject on interruptible casts")
            .AddMutation(MutHoldOnslaughtMovingOn, HoldOnslaughtWhileMoving, SettingValue.FromBool(true), "Hold Onslaught and non-expiring Primal Rend while moving")
            .AddMutation(MutPotionOff, Potion, SettingValue.FromBool(false), "Disable burst strength potion")
            .AddPreset(
                PresetHighEnd,
                MutAutoPullOff,
                MutDungeonSaveBurstOff,
                MutAutoInterruptOn,
                MutHoldOnslaughtMovingOn)
            .AddPreset(
                PresetDungeon,
                MutAutoPullOn,
                MutDungeonSaveBurstOn,
                MutAutoInterruptOn,
                MutPotionOff)
            .AddChangelog(
                "4.2.0",
                "2026-12-15",
                "ai.war.changelog.4_2_0.title",
                "ai.war.changelog.4_2_0.dungeon",
                "ai.war.changelog.4_2_0.safety",
                "ai.war.changelog.4_2_0.fixes")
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
