using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Reaper.ReaperActions;

namespace AEAssist.ACR.ReaperAI;

/// <summary>钐镰客面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配开关、热键、更新日志与浮层窗格。</summary>
internal static class ReaperSettings
{
    public const string CountdownPull = "countdown-pull";
    public const string AutoSoulsow = "auto-soulsow";
    public const string Potion = "potion";
    public const string AutoTrueNorth = "auto-true-north";
    public const string DungeonSaveBurst = "dungeon-save-burst";

    public const string HotkeyFeint = ReaperCommands.CommandMitPartyFeint;
    public const string HotkeyArcaneCrest = ReaperCommands.CommandMitSelfArcaneCrest;
    public const string HotkeyTrueNorth = ReaperCommands.CommandUtilTrueNorth;
    public const string HotkeyArmsLength = ReaperCommands.CommandUtilAntiKb;

    public const string MutCountdownPullOn = "mut.countdown_pull.on";
    public const string MutCountdownPullOff = "mut.countdown_pull.off";
    public const string MutAutoSoulsowOn = "mut.auto_soulsow.on";
    public const string MutAutoTrueNorthOn = "mut.auto_true_north.on";
    public const string MutPotionOff = "mut.potion.off";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>钐镰客声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureStandardOverlayPanes("ai.rpr")
            .AddToggle(
                CountdownPull,
                "ai.rpr.countdown_pull", // 倒计时勾刃开怪
                "ai.rpr.short.countdown_pull", // 倒计时勾刃
                defaultValue: true,
                sectionKey: "ai.rpr.section.opener", // 开怪与准备
                descriptionKey: "ai.rpr.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoSoulsow,
                "ai.rpr.auto_soulsow", // 脱战自动播魂种
                "ai.rpr.short.auto_soulsow", // 自动播魂种
                defaultValue: true,
                sectionKey: "ai.rpr.section.opener", // 开怪与准备
                descriptionKey: "ai.rpr.auto_soulsow_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.rpr.potion", // 爆发窗口使用力量药
                "ai.rpr.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.rpr.section.combat", // 战斗控制
                descriptionKey: "ai.rpr.potion_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoTrueNorth,
                "ai.rpr.auto_true_north", // 自动使用真北补身位
                "ai.rpr.short.auto_true_north", // 自动真北
                defaultValue: true,
                sectionKey: "ai.rpr.section.combat", // 战斗控制
                descriptionKey: "ai.rpr.auto_true_north_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.rpr.dungeon_save_burst", // 副本道中保留爆发
                "ai.rpr.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.rpr.section.dungeon", // 副本与日随
                descriptionKey: "ai.rpr.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddOverlayHotkey(
                HotkeyFeint,
                "ai.rpr.hotkey.feint", // 牵制
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                Feint.CanonicalId)
            .AddOverlayHotkey(
                HotkeyArcaneCrest,
                "ai.rpr.hotkey.arcane_crest", // 神秘纹
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                ArcaneCrest.CanonicalId)
            .AddOverlayHotkey(
                HotkeyTrueNorth,
                "ai.rpr.hotkey.true_north", // 真北
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                TrueNorth.CanonicalId)
            .AddOverlayHotkey(
                HotkeyArmsLength,
                "ai.rpr.hotkey.arms_length", // 亲疏自行
                new HotkeyChord(VirtualKeys.VK_4, Control: true, Alt: true),
                ArmsLength.CanonicalId)
            .AddBoolMutations(
                MutCountdownPullOn,
                MutCountdownPullOff,
                CountdownPull,
                "Enable countdown Harpe pull on boss targets",
                "Disable countdown Harpe pull")
            .AddMutation(MutAutoSoulsowOn, AutoSoulsow, SettingValue.FromBool(true), "Enable out-of-combat Soulsow preparation")
            .AddMutation(MutAutoTrueNorthOn, AutoTrueNorth, SettingValue.FromBool(true), "Enable facing-aware automatic True North positional guard")
            .AddMutation(MutPotionOff, Potion, SettingValue.FromBool(false), "Disable burst strength potion")
            .AddBoolMutations(
                MutDungeonSaveBurstOn,
                MutDungeonSaveBurstOff,
                DungeonSaveBurst,
                "Save burst on dying dungeon packs",
                "Spend burst normally without dungeon trash hold")
            .AddPreset(
                PresetHighEnd,
                MutCountdownPullOn,
                MutAutoSoulsowOn,
                MutAutoTrueNorthOn,
                MutDungeonSaveBurstOff)
            .AddPreset(
                PresetDungeon,
                MutCountdownPullOff,
                MutAutoSoulsowOn,
                MutAutoTrueNorthOn,
                MutDungeonSaveBurstOn,
                MutPotionOff)
            .AddChangelog(
                "4.2.0",
                "2026-12-15",
                "ai.rpr.changelog.4_2_0.title",
                "ai.rpr.changelog.4_2_0.burst",
                "ai.rpr.changelog.4_2_0.dungeon",
                "ai.rpr.changelog.4_2_0.presets")
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.rpr.changelog.4_1_0.title",
                "ai.rpr.changelog.4_1_0.ui",
                "ai.rpr.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.rpr.changelog.4_0_0.title",
                "ai.rpr.changelog.4_0_0.priority",
                "ai.rpr.changelog.4_0_0.timeline")
            .Build();
}
