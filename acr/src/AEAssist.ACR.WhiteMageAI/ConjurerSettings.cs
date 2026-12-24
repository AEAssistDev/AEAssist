using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>幻术家的独立浮层窗格与更新日志（30 级前无独立减伤热键）。</summary>
internal static class ConjurerSettings
{
    public static readonly RotationUi Ui = new AcrStandardUiBuilder()
        .ConfigureControlsPane("cnj-controls", "ai.cnj.overlay.controls_title", 1)
        .ConfigureHotkeysPane("cnj-hotkeys", "ai.cnj.overlay.hotkeys_title", 1)
        .AddChangelog("1.0.0", "2026-12-24", "ai.cnj.changelog.1_0_0.title", "ai.cnj.changelog.1_0_0.body")
        .Build();
}
