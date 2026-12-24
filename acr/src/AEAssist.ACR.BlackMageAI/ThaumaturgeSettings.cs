using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlackMage.BlackMageActions;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>咒术家的独立浮层、昏乱热键与更新日志（30 级前不注册魔罩/沉稳咏唱）。</summary>
internal static class ThaumaturgeSettings
{
    public static readonly RotationUi Ui = new AcrStandardUiBuilder()
        .ConfigureControlsPane("thm-controls", "ai.thm.overlay.controls_title", 1)
        .ConfigureHotkeysPane("thm-hotkeys", "ai.thm.overlay.hotkeys_title", 1)
        .AddOverlayHotkey(
            "thm-addle",
            "ai.thm.hotkey.addle",
            new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
            Addle.CanonicalId,
            commandName: BlackMageCommands.CommandMitPartyAddle)
        .AddChangelog("1.0.0", "2026-12-24", "ai.thm.changelog.1_0_0.title", "ai.thm.changelog.1_0_0.body")
        .Build();
}
