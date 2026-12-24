using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Warrior.WarriorActions;

namespace AEAssist.ACR.WarriorAI;

/// <summary>斧术师独立浮层、拉怪开关、雪仇热键与更新日志。</summary>
internal static class MarauderSettings
{
    public const string AutoPull = "auto-pull";

    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane("mrd-controls", "ai.mrd.overlay.controls_title", 1)
            .ConfigureHotkeysPane("mrd-hotkeys", "ai.mrd.overlay.hotkeys_title", 1)
            .AddToggle(
                AutoPull,
                "ai.mrd.auto_pull", // 自动拉怪并维持一仇（迷宫）
                "ai.mrd.short.auto_pull", // 自动拉怪
                defaultValue: false,
                sectionKey: "ai.mrd.section.pull", // 开怪与拉怪
                descriptionKey: "ai.mrd.auto_pull_hint",
                includeInOverlay: true)
            .AddOverlayHotkey(
                "mrd-reprisal",
                "ai.mrd.hotkey.reprisal", // 雪仇
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                Reprisal.CanonicalId,
                commandName: "mit.party.reprisal")
            .AddChangelog("1.0.0", "2026-12-24", "ai.mrd.changelog.1_0_0.title", "ai.mrd.changelog.1_0_0.body")
            .Build();
}
