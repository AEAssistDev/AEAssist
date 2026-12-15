using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Gunbreaker;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>绝枪战士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、退避热键、更新日志与窗格。</summary>
internal static class GunbreakerSettings
{
    public const string AutoPull = "auto-pull";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    public const string AutoInterrupt = "auto-interrupt";
    public const string DungeonSaveBurst = "dungeon-save-burst";
    private const string ShirkOtherTank = "shirk-other-tank";

    public const string MutAutoPullOn = "mut.auto_pull.on";
    public const string MutAutoPullOff = "mut.auto_pull.off";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";
    public const string MutAutoInterruptOn = "mut.auto_interrupt.on";
    public const string MutPotionOff = "mut.potion.off";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>绝枪战士声明的完整 UI、热键、变更、预设、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.gnb.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.gnb.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.gnb.auto_pull", // 自动拉怪并维持一仇（迷宫）
                "ai.gnb.short.auto_pull", // 自动拉怪
                defaultValue: false,
                sectionKey: "ai.gnb.section.pull", // 开怪与拉怪
                descriptionKey: "ai.gnb.auto_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                CountdownPull,
                "ai.gnb.countdown_pull", // 倒计时闪雷弹开怪
                "ai.gnb.short.countdown_pull", // 倒计时闪雷弹
                defaultValue: false,
                sectionKey: "ai.gnb.section.pull", // 开怪与拉怪
                descriptionKey: "ai.gnb.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.gnb.potion", // 双数分钟爆发使用力量药
                "ai.gnb.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.gnb.section.combat", // 战斗控制
                descriptionKey: "ai.gnb.potion_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoInterrupt,
                "ai.gnb.auto_interrupt", // 自动打断可打断读条（插言）
                "ai.gnb.short.auto_interrupt", // 自动打断
                defaultValue: true,
                sectionKey: "ai.gnb.section.combat", // 战斗控制
                descriptionKey: "ai.gnb.auto_interrupt_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.gnb.dungeon_save_burst", // 四人本残血波次保留爆发
                "ai.gnb.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.gnb.section.combat", // 战斗控制
                descriptionKey: "ai.gnb.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddHotkey(
                ShirkOtherTank,
                "ai.gnb.hotkey.shirk_other_tank", // 退避给另一名坦克
                new HotkeyChord(VirtualKeys.VK_T, Control: true, Alt: true),
                new Binding(BindingKind.Command, nameof(GunbreakerCommands.ShirkOtherTank)),
                iconActionId: GunbreakerActions.Shirk.CanonicalId,
                includeInOverlay: true)
            .AddMutation(MutAutoPullOn, AutoPull, SettingValue.FromBool(true), "Enable dungeon trash auto-pull")
            .AddMutation(MutAutoPullOff, AutoPull, SettingValue.FromBool(false), "Disable dungeon trash auto-pull")
            .AddMutation(MutDungeonSaveBurstOn, DungeonSaveBurst, SettingValue.FromBool(true), "Save burst on dying dungeon packs")
            .AddMutation(MutDungeonSaveBurstOff, DungeonSaveBurst, SettingValue.FromBool(false), "Spend burst normally without dungeon trash hold")
            .AddMutation(MutAutoInterruptOn, AutoInterrupt, SettingValue.FromBool(true), "Enable automatic Interject on interruptible casts")
            .AddMutation(MutPotionOff, Potion, SettingValue.FromBool(false), "Disable burst strength potion")
            .AddPreset(
                PresetHighEnd,
                MutAutoPullOff,
                MutDungeonSaveBurstOff,
                MutAutoInterruptOn)
            .AddPreset(
                PresetDungeon,
                MutAutoPullOn,
                MutDungeonSaveBurstOn,
                MutAutoInterruptOn,
                MutPotionOff)
            .AddChangelog(
                "4.2.0",
                "2026-12-15",
                "ai.gnb.changelog.4_2_0.title",
                "ai.gnb.changelog.4_2_0.dungeon",
                "ai.gnb.changelog.4_2_0.safety",
                "ai.gnb.changelog.4_2_0.fixes")
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.gnb.changelog.4_1_0.title",
                "ai.gnb.changelog.4_1_0.ui",
                "ai.gnb.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.gnb.changelog.4_0_0.title",
                "ai.gnb.changelog.4_0_0.priority",
                "ai.gnb.changelog.4_0_0.timeline")
            .Build();
}
