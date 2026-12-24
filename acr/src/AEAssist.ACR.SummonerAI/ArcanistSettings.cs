using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Summoner.SummonerActions;

namespace AEAssist.ACR.SummonerAI;

/// <summary>秘术家的独立浮层、昏乱热键和更新日志。</summary>
internal static class ArcanistSettings
{
    public static readonly RotationUi Ui = new AcrStandardUiBuilder()
        .ConfigureControlsPane("acn-controls", "ai.acn.overlay.controls_title", 1)
        .ConfigureHotkeysPane("acn-hotkeys", "ai.acn.overlay.hotkeys_title", 1)
        .AddOverlayHotkey(
            "acn-addle",
            "ai.acn.hotkey.addle",
            new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
            Addle.CanonicalId,
            commandName: "mit.party.addle")
        .AddChangelog("1.0.0", "2026-12-24", "ai.acn.changelog.1_0_0.title", "ai.acn.changelog.1_0_0.body")
        .Build();
}
