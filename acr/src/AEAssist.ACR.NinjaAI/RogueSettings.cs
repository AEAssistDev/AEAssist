using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Ninja.NinjaActions;

namespace AEAssist.ACR.NinjaAI;

/// <summary>双剑士独立浮层、牵制热键与更新日志。</summary>
internal static class RogueSettings
{
    public static readonly RotationUi Ui = new AcrStandardUiBuilder()
        .ConfigureControlsPane("rog-controls", "ai.rog.overlay.controls_title", 1)
        .ConfigureHotkeysPane("rog-hotkeys", "ai.rog.overlay.hotkeys_title", 1)
        .AddOverlayHotkey(
            "rog-feint",
            "ai.rog.hotkey.feint",
            new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
            Feint.CanonicalId,
            commandName: "mit.party.feint")
        .AddChangelog("1.0.0", "2026-12-24", "ai.rog.changelog.1_0_0.title", "ai.rog.changelog.1_0_0.body")
        .Build();
}
