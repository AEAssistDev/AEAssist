using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士统一控制面减伤与防击退命名命令。</summary>
internal static class MachinistCommands
{
    public static NamedCommandResult MitPartyTactician(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, MachinistActions.Tactician);

    public static NamedCommandResult MitPartyDismantle(ICombatFrame frame, INamedCommandContext context)
    {
        if (!MachinistPolicy.TryReadLevel(frame, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, MachinistActions.Dismantle)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, MachinistJobFacts.WeaponRangeYalms))
        {
            return NamedCommandResult.Rejected;
        }

        return NamedCommandResult.Execute(
            IntentBuild.Ogcd(MachinistActions.Dismantle.Key, target: ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        SelfOgcd(frame, MachinistActions.ArmsLength);

    private static NamedCommandResult SelfOgcd(ICombatFrame frame, in ActionCatalogEntry action)
    {
        if (!MachinistPolicy.TryReadLevel(frame, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, action))
            return NamedCommandResult.Rejected;

        return NamedCommandResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent);
    }
}
