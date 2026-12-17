using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Viper;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、热键与更新日志。</summary>
internal static class ViperSettings
{
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    public const string AutoTrueNorth = "auto-true-north";
    public const string DungeonSaveBurst = "dungeon-save-burst";
    public const string HotkeyFeint = ViperCommands.CommandMitPartyFeint;
    public const string HotkeyTrueNorth = ViperCommands.CommandUtilTrueNorth;
    public const string HotkeyArmsLength = ViperCommands.CommandUtilAntiKb;

    public const string MutAutoTrueNorthOn = "mut.auto_true_north.on";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";
    public const string MutPotionOff = "mut.potion.off";
    public const string MutCountdownPullOff = "mut.countdown_pull.off";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>蝰蛇剑士声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureStandardOverlayPanes("ai.vpr")
            .AddToggle(
                CountdownPull,
                "ai.vpr.countdown_pull", // 倒计时飞蛇之牙开怪
                "ai.vpr.short.countdown_pull", // 倒计时飞蛇
                defaultValue: false,
                sectionKey: "ai.vpr.section.pull", // 开怪控制
                descriptionKey: "ai.vpr.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.vpr.potion", // 双数分钟爆发使用灵巧爆发药
                "ai.vpr.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.vpr.section.combat", // 战斗控制
                descriptionKey: "ai.vpr.potion_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoTrueNorth,
                "ai.vpr.auto_true_north", // 自动使用真北补身位
                "ai.vpr.short.auto_true_north", // 自动真北
                defaultValue: true,
                sectionKey: "ai.vpr.section.combat", // 战斗控制
                descriptionKey: "ai.vpr.auto_true_north_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.vpr.dungeon_save_burst", // 副本道中保留爆发
                "ai.vpr.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.vpr.section.dungeon", // 副本与日随
                descriptionKey: "ai.vpr.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddOverlayHotkey(
                HotkeyFeint,
                "ai.vpr.hotkey.feint", // 牵制
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                ViperActions.Feint.CanonicalId)
            .AddOverlayHotkey(
                HotkeyTrueNorth,
                "ai.vpr.hotkey.true_north", // 手动真北
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                ViperActions.TrueNorth.CanonicalId)
            .AddOverlayHotkey(
                HotkeyArmsLength,
                "ai.vpr.hotkey.arms_length", // 亲疏自行
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                ViperActions.ArmsLength.CanonicalId)
            .AddMutation(MutAutoTrueNorthOn, AutoTrueNorth, SettingValue.FromBool(true), "Enable facing-aware automatic True North positional guard")
            .AddBoolMutations(
                MutDungeonSaveBurstOn,
                MutDungeonSaveBurstOff,
                DungeonSaveBurst,
                "Save Reawaken, Serpent's Ire, and Uncoiled Fury on dying dungeon trash",
                "Spend burst normally without dungeon trash hold")
            .AddMutation(MutPotionOff, Potion, SettingValue.FromBool(false), "Disable burst dexterity potion")
            .AddMutation(MutCountdownPullOff, CountdownPull, SettingValue.FromBool(false), "Disable countdown Writhing Snap pull")
            .AddPreset(
                PresetHighEnd,
                MutAutoTrueNorthOn,
                MutDungeonSaveBurstOff)
            .AddPreset(
                PresetDungeon,
                MutAutoTrueNorthOn,
                MutDungeonSaveBurstOn,
                MutPotionOff,
                MutCountdownPullOff)
            .AddChangelog(
                "4.2.0",
                "2026-12-15",
                "ai.vpr.changelog.4_2_0.title",
                "ai.vpr.changelog.4_2_0.followup",
                "ai.vpr.changelog.4_2_0.dungeon",
                "ai.vpr.changelog.4_2_0.ranged")
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.vpr.changelog.4_1_0.title",
                "ai.vpr.changelog.4_1_0.ui",
                "ai.vpr.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.vpr.changelog.4_0_0.title",
                "ai.vpr.changelog.4_0_0.priority",
                "ai.vpr.changelog.4_0_0.timeline")
            .Build();
}
