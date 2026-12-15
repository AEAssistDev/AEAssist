using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Scholar.ScholarActions;
using static AEAssist4.Jobs.Scholar.ScholarJobFacts;

namespace AEAssist.ACR.ScholarAI;

/// <summary>用康复驱散射程内小队成员身上的可净化减益状态。</summary>
internal static class ScholarCleanse
{
    public static ResolverResult? Select(ICombatFrame frame, HealerPartySnapshot party) =>
        HealerCleanseQuery.SelectEsunaTarget(frame, Esuna, party.Lowest?.Id, HealRange);
}
