using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Scholar;

namespace AEAssist.ACR.ScholarAI;

/// <summary>学者面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配开关、减伤热键、更新日志与浮层窗格。</summary>
internal static class ScholarSettings
{
    public const string Heal = "heal";
    public const string Esuna = "esuna";
    public const string AutoFairy = "auto_fairy";
    public const string DungeonSaveBurst = "dungeon-save-burst";

    public const string MutHealOn = "mut.heal.on";
    public const string MutHealOff = "mut.heal.off";
    public const string MutEsunaOn = "mut.esuna.on";
    public const string MutAutoFairyOn = "mut.auto_fairy.on";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    public const string HotkeySacredSoil = "mit.party.sacred_soil";
    public const string HotkeyExpedient = "mit.party.expedient";
    public const string HotkeyFeyIllumination = "mit.party.fey_illumination";
    public const string HotkeySeraph = "mit.party.seraph";
    public const string HotkeySeraphism = "mit.party.seraphism";
    public const string HotkeyExcogitation = "mit.ally.excogitation";
    public const string HotkeyProtraction = "mit.ally.protraction";
    public const string HotkeySurecast = "util.anti_kb";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>学者声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.sch.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.sch.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                Heal,
                "ai.sch.heal", // 自动治疗
                "ai.sch.short.heal", // 自动治疗
                defaultValue: true,
                sectionKey: "ai.sch.section.healing", // 治疗、妖精与驱散
                descriptionKey: "ai.sch.heal_hint",
                includeInOverlay: true)
            .AddToggle(
                Esuna,
                "ai.sch.esuna", // 自动康复
                "ai.sch.short.esuna", // 自动康复
                defaultValue: true,
                sectionKey: "ai.sch.section.healing", // 治疗、妖精与驱散
                descriptionKey: "ai.sch.esuna_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoFairy,
                "ai.sch.auto_fairy", // 自动召唤朝日小仙女
                "ai.sch.short.auto_fairy", // 自动召唤
                defaultValue: true,
                sectionKey: "ai.sch.section.healing", // 治疗、妖精与驱散
                descriptionKey: "ai.sch.auto_fairy_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.sch.dungeon_save_burst", // 四人本残血波次保留爆发
                "ai.sch.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.sch.section.dungeon", // 副本与日随
                descriptionKey: "ai.sch.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeySacredSoil,
                "ai.sch.hotkey.sacred_soil", // 野战治疗阵
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeySacredSoil),
                iconActionId: ScholarActions.SacredSoil.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyExpedient,
                "ai.sch.hotkey.expedient", // 疾风怒涛之计
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyExpedient),
                iconActionId: ScholarActions.Expedient.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeySeraph,
                "ai.sch.hotkey.seraph", // 炽天召唤
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeySeraph),
                iconActionId: ScholarActions.SummonSeraph.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyExcogitation,
                "ai.sch.hotkey.excogitation", // 深谋远虑之策
                new HotkeyChord(VirtualKeys.VK_4, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyExcogitation),
                iconActionId: ScholarActions.Excogitation.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeySurecast,
                "ai.sch.hotkey.surecast", // 沉稳咏唱
                new HotkeyChord(VirtualKeys.VK_5, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeySurecast),
                iconActionId: ScholarActions.Surecast.CanonicalId,
                includeInOverlay: true)
            .AddMutation(MutHealOn, Heal, SettingValue.FromBool(true), "Enable automatic healing")
            .AddMutation(MutHealOff, Heal, SettingValue.FromBool(false), "Silence automatic healing for high-end timeline play")
            .AddMutation(MutEsunaOn, Esuna, SettingValue.FromBool(true), "Enable automatic Esuna cleanse")
            .AddMutation(MutAutoFairyOn, AutoFairy, SettingValue.FromBool(true), "Enable automatic Summon Eos")
            .AddMutation(MutDungeonSaveBurstOn, DungeonSaveBurst, SettingValue.FromBool(true), "Save burst and DoT on dying dungeon packs")
            .AddMutation(MutDungeonSaveBurstOff, DungeonSaveBurst, SettingValue.FromBool(false), "Spend burst normally without dungeon trash hold")
            .AddPreset(
                PresetHighEnd,
                MutHealOff,
                MutEsunaOn,
                MutAutoFairyOn,
                MutDungeonSaveBurstOff)
            .AddPreset(
                PresetDungeon,
                MutHealOn,
                MutEsunaOn,
                MutAutoFairyOn,
                MutDungeonSaveBurstOn)
            .AddChangelog(
                "4.1.0",
                "2026-12-15",
                "ai.sch.changelog.4_1_0.title",
                "ai.sch.changelog.4_1_0.healer",
                "ai.sch.changelog.4_1_0.dungeon",
                "ai.sch.changelog.4_1_0.fixes")
            .AddChangelog(
                "4.0.0",
                "2026-12-11",
                "ai.sch.changelog.4_0_0.title",
                "ai.sch.changelog.4_0_0.priority",
                "ai.sch.changelog.4_0_0.mitigation")
            .Build();
}
