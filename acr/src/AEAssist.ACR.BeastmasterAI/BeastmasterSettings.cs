using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Beastmaster;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>驯兽师面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、兽笛/借用热键与更新日志。</summary>
internal static class BeastmasterSettings
{
    public const string AutoSummonBattlehorn = "auto-summon-battlehorn";
    public const string AutoCapture = "auto-capture";
    public const string UseFinalSting = "use-final-sting";
    public const string AutoBeastTech = "auto-beast-tech";
    public const string Potion = "potion";
    public const string DungeonSaveBurst = "dungeon-save-burst";

    public const string MutAutoSummonOn = "mut.auto_summon.on";
    public const string MutAutoCaptureOff = "mut.auto_capture.off";
    public const string MutUseFinalStingOff = "mut.final_sting.off";
    public const string MutPotionOff = "mut.potion.off";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    private const string HotkeyBattlehorn1 = "summon-battlehorn-1";
    private const string HotkeyBattlehorn2 = "summon-battlehorn-2";
    private const string HotkeyBattlehorn3 = "summon-battlehorn-3";
    private const string HotkeyBorrow = "borrow-instinct";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>驯兽师声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.bst.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.bst.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoSummonBattlehorn,
                "ai.bst.auto_summon", // 无同行魔兽时自动召唤一号兽笛
                "ai.bst.short.auto_summon", // 自动召唤
                defaultValue: true,
                sectionKey: "ai.bst.section.familiar", // 魔兽与召唤
                descriptionKey: "ai.bst.auto_summon_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoCapture,
                "ai.bst.auto_capture", // 低血量自动尝试捕获可捕获怪物
                "ai.bst.short.auto_capture", // 自动捕获
                defaultValue: false,
                sectionKey: "ai.bst.section.familiar", // 魔兽与召唤
                descriptionKey: "ai.bst.auto_capture_hint",
                includeInOverlay: true)
            .AddToggle(
                UseFinalSting,
                "ai.bst.final_sting", // 终战前自动释放最后一击收尾
                "ai.bst.short.final_sting", // 最后一击
                defaultValue: false,
                sectionKey: "ai.bst.section.combat", // 战斗控制
                descriptionKey: "ai.bst.final_sting_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoBeastTech,
                "ai.bst.auto_beast_tech", // 自动施放借用获得的魔兽技
                "ai.bst.short.auto_beast_tech", // 魔兽技
                defaultValue: false,
                sectionKey: "ai.bst.section.combat", // 战斗控制
                descriptionKey: "ai.bst.auto_beast_tech_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.bst.potion", // 双数分钟爆发使用力量药
                "ai.bst.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.bst.section.combat", // 战斗控制
                descriptionKey: "ai.bst.potion_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.bst.dungeon_save_burst", // 四人本残血小怪保留大招/号角与终结技
                "ai.bst.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.bst.section.dungeon", // 副本与日随
                descriptionKey: "ai.bst.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBattlehorn1,
                "ai.bst.hotkey.battlehorn_1", // 召唤一号兽笛
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, BeastmasterCommands.CommandBattlehorn1),
                iconActionId: BeastmasterActions.Battlehorn1.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBattlehorn2,
                "ai.bst.hotkey.battlehorn_2", // 召唤二号兽笛
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, BeastmasterCommands.CommandBattlehorn2),
                iconActionId: BeastmasterActions.Battlehorn2.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBattlehorn3,
                "ai.bst.hotkey.battlehorn_3", // 召唤三号兽笛
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, BeastmasterCommands.CommandBattlehorn3),
                iconActionId: BeastmasterActions.Battlehorn3.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBorrow,
                "ai.bst.hotkey.borrow", // 借用同行魔兽本能
                new HotkeyChord(VirtualKeys.VK_B, Control: true, Alt: true),
                new Binding(BindingKind.Command, BeastmasterCommands.CommandMitSelfBorrow),
                iconActionId: BeastmasterActions.Borrow.CanonicalId,
                includeInOverlay: true)
            .AddMutation(MutAutoSummonOn, AutoSummonBattlehorn, SettingValue.FromBool(true), "Auto-summon Battlehorn I when no familiar is active")
            .AddMutation(MutAutoCaptureOff, AutoCapture, SettingValue.FromBool(false), "Disable automatic Capture during high-end encounters")
            .AddMutation(MutUseFinalStingOff, UseFinalSting, SettingValue.FromBool(false), "Disable automatic Final Sting in dungeon trash")
            .AddMutation(MutPotionOff, Potion, SettingValue.FromBool(false), "Disable burst strength potion")
            .AddMutation(MutDungeonSaveBurstOn, DungeonSaveBurst, SettingValue.FromBool(true), "Hold Signature Move, horn cooldowns, and finishers on dying dungeon packs")
            .AddMutation(MutDungeonSaveBurstOff, DungeonSaveBurst, SettingValue.FromBool(false), "Spend burst and finishers normally without dungeon trash hold")
            .AddPreset(
                PresetHighEnd,
                MutAutoSummonOn,
                MutDungeonSaveBurstOff,
                MutAutoCaptureOff)
            .AddPreset(
                PresetDungeon,
                MutAutoSummonOn,
                MutDungeonSaveBurstOn,
                MutPotionOff,
                MutUseFinalStingOff)
            .AddChangelog(
                "4.2.0",
                "2026-12-15",
                "ai.bst.changelog.4_2_0.title",
                "ai.bst.changelog.4_2_0.dungeon",
                "ai.bst.changelog.4_2_0.fixes")
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.bst.changelog.4_1_0.title",
                "ai.bst.changelog.4_1_0.rotation",
                "ai.bst.changelog.4_1_0.debug")
            .Build();
}
