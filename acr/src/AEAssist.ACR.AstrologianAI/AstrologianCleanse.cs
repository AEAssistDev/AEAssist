using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Astrologian.AstrologianActions;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>用康复驱散射程内的可驱散状态。</summary>
internal static class AstrologianCleanse
{
    public static ResolverResult? Select(ICombatFrame frame, HealerPartySnapshot party) =>
        HealerCleanseQuery.SelectEsunaTarget(frame, Esuna, party.Lowest?.Id, HealRange);
}
