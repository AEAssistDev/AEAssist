using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Monk.MonkActions;

namespace AEAssist.ACR.MonkAI;

/// <summary>格斗家的独立浮层、牵制热键和更新日志。</summary>
internal static class PugilistSettings
{
    public static readonly RotationUi Ui = new AcrStandardUiBuilder()
        .ConfigureControlsPane("pgl-controls", "ai.pgl.overlay.controls_title", 1)
        .ConfigureHotkeysPane("pgl-hotkeys", "ai.pgl.overlay.hotkeys_title", 1)
        .AddOverlayHotkey(
            "pgl-feint",
            "ai.pgl.hotkey.feint",
            new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
            Feint.CanonicalId,
            commandName: "mit.party.feint")
        .AddChangelog("1.0.0", "2026-12-24", "ai.pgl.changelog.1_0_0.title", "ai.pgl.changelog.1_0_0.body")
        .Build();
}
