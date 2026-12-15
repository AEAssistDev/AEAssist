using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Viper.ViperActions;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>响应宿主识别的团队伤害，在未覆盖牵制时对施法者自动施加牵制。</summary>
internal static class ViperMitigation
{
    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!RangedMitigationQuery.TryTimeToImpactMs(frame, request, out var remaining)
            || remaining <= MeleeMitigationQuery.MitigationApplicationMs
            || !ViperPolicy.TryLevel(frame, out var level)
            || level < FeintLevel)
        {
            return null;
        }

        if (frame.JobGauge?.Viper?.SerpentCombo is ViperSerpentCombo.FirstLegacy
                or ViperSerpentCombo.SecondLegacy
                or ViperSerpentCombo.ThirdLegacy
                or ViperSerpentCombo.FourthLegacy
            && remaining > (frame.ExecutionWindow.GcdRemainingMs ?? 1_700) + MeleeMitigationQuery.MitigationApplicationMs + 600)
        {
            return null;
        }

        return MeleeMitigationQuery.TrySelectFeint(frame, in request, in Feint, FeintRange, FeintStatus, out var action)
            ? action
            : null;
    }
}
