using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Sage.SageActions;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist.ACR.SageAI;

/// <summary>用康复驱散射程内队员身上的可净化减益状态。</summary>
internal static class SageCleanse
{
    public static ResolverResult? Select(ICombatFrame frame, SageParty party) =>
        HealerCleanseQuery.SelectEsunaTarget(frame, Esuna, party.Lowest?.Id, HealRange);
}
