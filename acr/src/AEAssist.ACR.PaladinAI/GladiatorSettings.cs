using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Paladin.PaladinActions;

namespace AEAssist.ACR.PaladinAI;

/// <summary>剑术师独立浮层、拉怪开关、雪仇热键与更新日志。</summary>
internal static class GladiatorSettings
{
    public const string AutoPull = "auto-pull";

    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane("gla-controls", "ai.gla.overlay.controls_title", 1)
            .ConfigureHotkeysPane("gla-hotkeys", "ai.gla.overlay.hotkeys_title", 1)
            .AddToggle(
                AutoPull,
                "ai.gla.auto_pull", // 自动拉怪并维持一仇（迷宫）
                "ai.gla.short.auto_pull", // 自动拉怪
                defaultValue: false,
                sectionKey: "ai.gla.section.pull", // 开怪与拉怪
                descriptionKey: "ai.gla.auto_pull_hint",
                includeInOverlay: true)
            .AddOverlayHotkey(
                "gla-reprisal",
                "ai.gla.hotkey.reprisal", // 雪仇
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                Reprisal.CanonicalId,
                commandName: "mit.party.reprisal")
            .AddChangelog("1.0.0", "2026-12-24", "ai.gla.changelog.1_0_0.title", "ai.gla.changelog.1_0_0.body")
            .Build();
}
