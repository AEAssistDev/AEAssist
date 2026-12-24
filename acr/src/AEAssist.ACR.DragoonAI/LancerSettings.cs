using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dragoon.DragoonActions;

namespace AEAssist.ACR.DragoonAI;

/// <summary>枪术师独立浮层、牵制热键与更新日志。</summary>
internal static class LancerSettings
{
    public static readonly RotationUi Ui = new AcrStandardUiBuilder()
        .ConfigureControlsPane("lnc-controls", "ai.lnc.overlay.controls_title", 1)
        .ConfigureHotkeysPane("lnc-hotkeys", "ai.lnc.overlay.hotkeys_title", 1)
        .AddOverlayHotkey(
            "lnc-feint",
            "ai.lnc.hotkey.feint",
            new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
            Feint.CanonicalId,
            commandName: "mit.party.feint")
        .AddChangelog("1.0.0", "2026-12-24", "ai.lnc.changelog.1_0_0.title", "ai.lnc.changelog.1_0_0.body")
        .Build();
}
