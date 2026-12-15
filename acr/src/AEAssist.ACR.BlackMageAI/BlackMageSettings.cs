using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlackMage;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>黑魔法师面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配开怪开关、热键、更新日志与浮层窗格。</summary>
internal static class BlackMageSettings
{
    public const string AutoPull = BlackMageOpener.AutoPull;
    public const string AutoUmbralSoul = "auto-umbral-soul";
    public const string DungeonSaveBurst = "dungeon-save-burst";
    public const string HotkeyAddle = BlackMageCommands.CommandMitPartyAddle;
    public const string HotkeyManaward = BlackMageCommands.CommandMitSelfManaward;
    public const string HotkeySurecast = BlackMageCommands.CommandUtilAntiKb;

    public const string MutCountdownPullOn = "mut.countdown_pull.on";
    public const string MutCountdownPullOff = "mut.countdown_pull.off";
    public const string MutAutoUmbralSoulOn = "mut.auto_umbral_soul.on";
    public const string MutAutoUmbralSoulOff = "mut.auto_umbral_soul.off";
    public const string MutDungeonSaveBurstOn = "mut.dungeon_save_burst.on";
    public const string MutDungeonSaveBurstOff = "mut.dungeon_save_burst.off";

    public const string PresetHighEnd = "preset.high_end";
    public const string PresetDungeon = "preset.dungeon";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>黑魔法师声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.blm.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.blm.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.blm.countdown_pull", // 倒计时预读爆炎
                "ai.blm.short.countdown_pull", // 倒计时开怪
                defaultValue: true,
                sectionKey: "ai.blm.section.opener", // 开怪与起手
                descriptionKey: "ai.blm.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoUmbralSoul,
                "ai.blm.auto_umbral_soul", // 脱战自动灵极魂
                "ai.blm.short.auto_umbral_soul", // 自动灵极魂
                defaultValue: true,
                sectionKey: "ai.blm.section.dungeon", // 副本与日随
                descriptionKey: "ai.blm.auto_umbral_soul_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.blm.dungeon_save_burst", // 副本道中保留爆发
                "ai.blm.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.blm.section.dungeon", // 副本与日随
                descriptionKey: "ai.blm.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyAddle,
                "ai.blm.hotkey.addle", // 昏乱
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyAddle),
                iconActionId: BlackMageActions.Addle.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyManaward,
                "ai.blm.hotkey.manaward", // 魔罩
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyManaward),
                iconActionId: BlackMageActions.Manaward.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeySurecast,
                "ai.blm.hotkey.surecast", // 沉稳咏唱
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeySurecast),
                iconActionId: BlackMageActions.Surecast.CanonicalId,
                includeInOverlay: true)
            .AddMutation(MutCountdownPullOn, AutoPull, SettingValue.FromBool(true), "Enable countdown precast Fire III opener")
            .AddMutation(MutCountdownPullOff, AutoPull, SettingValue.FromBool(false), "Disable countdown precast Fire III opener")
            .AddMutation(MutAutoUmbralSoulOn, AutoUmbralSoul, SettingValue.FromBool(true), "Enable out-of-combat Transpose and Umbral Soul upkeep")
            .AddMutation(MutAutoUmbralSoulOff, AutoUmbralSoul, SettingValue.FromBool(false), "Disable out-of-combat Umbral Soul upkeep")
            .AddMutation(MutDungeonSaveBurstOn, DungeonSaveBurst, SettingValue.FromBool(true), "Save burst on dying dungeon packs")
            .AddMutation(MutDungeonSaveBurstOff, DungeonSaveBurst, SettingValue.FromBool(false), "Spend burst normally without dungeon trash hold")
            .AddPreset(
                PresetHighEnd,
                MutCountdownPullOn,
                MutAutoUmbralSoulOn,
                MutDungeonSaveBurstOff)
            .AddPreset(
                PresetDungeon,
                MutCountdownPullOn,
                MutAutoUmbralSoulOn,
                MutDungeonSaveBurstOn)
            .AddChangelog(
                "4.3.0",
                "2026-12-15",
                "ai.blm.changelog.4_3_0.title",
                "ai.blm.changelog.4_3_0.common",
                "ai.blm.changelog.4_3_0.presets",
                "ai.blm.changelog.4_3_0.safety")
            .AddChangelog(
                "4.2.0",
                "2026-12-14",
                "ai.blm.changelog.4_2_0.title",
                "ai.blm.changelog.4_2_0.pull",
                "ai.blm.changelog.4_2_0.aoe",
                "ai.blm.changelog.4_2_0.dungeon")
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.blm.changelog.4_1_0.title",
                "ai.blm.changelog.4_1_0.ui",
                "ai.blm.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.blm.changelog.4_0_0.title",
                "ai.blm.changelog.4_0_0.priority",
                "ai.blm.changelog.4_0_0.timeline")
            .Build();
}
