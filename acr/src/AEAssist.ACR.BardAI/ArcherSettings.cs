using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI;

/// <summary>弓箭手的独立浮层与更新日志。</summary>
internal static class ArcherSettings
{
    public static readonly RotationUi Ui = new AcrStandardUiBuilder()
        .ConfigureControlsPane("arc-controls", "ai.arc.overlay.controls_title", 1)
        .ConfigureHotkeysPane("arc-hotkeys", "ai.arc.overlay.hotkeys_title", 1)
        .AddOverlayHotkey(
            "arc-interrupt",
            "ai.arc.hotkey.interrupt",
            new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
            BardActions.Of(BardAction.HeadGraze).CanonicalId,
            commandName: "util.interrupt")
        .AddChangelog("1.0.0", "2026-12-24", "ai.arc.changelog.1_0_0.title", "ai.arc.changelog.1_0_0.body")
        .Build();
}
