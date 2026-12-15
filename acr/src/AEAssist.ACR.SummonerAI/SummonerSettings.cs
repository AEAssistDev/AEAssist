using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Summoner;

namespace AEAssist.ACR.SummonerAI;

/// <summary>召唤师面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配倒计时开怪开关、防御热键、更新日志与浮层窗格。</summary>
internal static class SummonerSettings
{
    public const string AutoPull = SummonerOpener.AutoPull;
    public const string AutoCarbuncle = "auto-carbuncle";
    public const string DungeonSaveBurst = "dungeon-save-burst";
    public const string AutoCrimsonCyclone = "auto-crimson-cyclone";
    public const string CrimsonCycloneMeleeOnly = "crimson-cyclone-melee-only";
    public const string HotkeyAddle = "mit.party.addle";
    public const string HotkeyRadiantAegis = "mit.self.radiant_aegis";
    public const string HotkeySurecast = "util.anti_kb";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>召唤师声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.smn.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.smn.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoPull,
                "ai.smn.countdown_pull", // 倒计时预读毁荡
                "ai.smn.short.countdown_pull", // 倒计时开怪
                defaultValue: true,
                sectionKey: "ai.smn.section.opener", // 开怪与起手
                descriptionKey: "ai.smn.countdown_pull_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoCarbuncle,
                "ai.smn.auto_carbuncle", // 脱战自动召唤宝石兽
                "ai.smn.short.auto_carbuncle", // 自动宝石兽
                defaultValue: true,
                sectionKey: "ai.smn.section.dungeon", // 副本与日随
                descriptionKey: "ai.smn.auto_carbuncle_hint",
                includeInOverlay: true)
            .AddToggle(
                DungeonSaveBurst,
                "ai.smn.dungeon_save_burst", // 副本道中保留爆发
                "ai.smn.short.dungeon_save_burst", // 道中留爆发
                defaultValue: true,
                sectionKey: "ai.smn.section.dungeon", // 副本与日随
                descriptionKey: "ai.smn.dungeon_save_burst_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoCrimsonCyclone,
                "ai.smn.auto_crimson_cyclone", // 自动深红旋风突进
                "ai.smn.short.auto_crimson_cyclone", // 深红旋风
                defaultValue: true,
                sectionKey: "ai.smn.section.combat", // 战斗与蛮神
                descriptionKey: "ai.smn.auto_crimson_cyclone_hint",
                includeInOverlay: true)
            .AddToggle(
                CrimsonCycloneMeleeOnly,
                "ai.smn.crimson_cyclone_melee_only", // 深红旋风仅近战距离释放
                "ai.smn.short.crimson_cyclone_melee_only", // 近战旋风
                defaultValue: false,
                sectionKey: "ai.smn.section.combat", // 战斗与蛮神
                descriptionKey: "ai.smn.crimson_cyclone_melee_only_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyAddle,
                "ai.smn.hotkey.addle", // 昏乱
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyAddle),
                iconActionId: SummonerActions.Addle.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyRadiantAegis,
                "ai.smn.hotkey.radiant_aegis", // 守护之光
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeyRadiantAegis),
                iconActionId: SummonerActions.RadiantAegis.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeySurecast,
                "ai.smn.hotkey.surecast", // 沉稳咏唱
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, HotkeySurecast),
                iconActionId: SummonerActions.Surecast.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.smn.changelog.4_1_0.title",
                "ai.smn.changelog.4_1_0.ui",
                "ai.smn.changelog.4_1_0.debug")
            .AddChangelog(
                "4.0.0",
                "2026-11-28",
                "ai.smn.changelog.4_0_0.title",
                "ai.smn.changelog.4_0_0.priority",
                "ai.smn.changelog.4_0_0.timeline")
            .Build();
}
