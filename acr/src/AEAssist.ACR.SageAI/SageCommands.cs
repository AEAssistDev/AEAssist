using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Sage.SageActions;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist.ACR.SageAI;

/// <summary>贤者统一控制面与时间轴命名命令（团减、单体减伤与防击退）。</summary>
internal static class SageCommands
{
    public static readonly CommandSpec SpecKerachole = AcrCommonCommands.MitigationSpec(
        "Cast Kerachole for party mitigation and HoT (consumes 1 Addersgall).",
        "mit.party.kerachole");

    public static readonly CommandSpec SpecHolos = AcrCommonCommands.MitigationSpec(
        "Cast Holos for party heal, shield, and 10% damage reduction.",
        "mit.party.holos");

    public static readonly CommandSpec SpecPanhaima = AcrCommonCommands.MitigationSpec(
        "Cast Panhaima for multi-hit party shields.",
        "mit.party.panhaima");

    public static readonly CommandSpec SpecPhilosophia = AcrCommonCommands.MitigationSpec(
        "Cast Philosophia to boost healing magic and grant party Eudaimonia healing.",
        "mit.party.philosophia");

    public static readonly CommandSpec SpecTaurochole = AcrCommonCommands.MitigationSpec(
        "Cast Taurochole on target ally (or lowest HP tank) for single-target heal and 10% mitigation.",
        "mit.ally.taurochole");

    public static readonly CommandSpec SpecHaima = AcrCommonCommands.MitigationSpec(
        "Cast Haima on target ally (or lowest HP tank) for multi-stack single-target barrier.",
        "mit.ally.haima");

    public static readonly CommandSpec SpecKrasis = AcrCommonCommands.MitigationSpec(
        "Cast Krasis on target ally (or lowest HP tank) to increase healing received by 20%.",
        "mit.ally.krasis");

    public static readonly CommandSpec SpecAntiKb = AcrCommonCommands.UtilitySpec(
        "Cast Surecast for knockback and draw-in immunity.",
        "util.anti_kb");

    public static NamedCommandResult MitPartyKerachole(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Kerachole, JobId.Sage);

    public static NamedCommandResult MitPartyHolos(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Holos, JobId.Sage);

    public static NamedCommandResult MitPartyPanhaima(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Panhaima, JobId.Sage);

    public static NamedCommandResult MitPartyPhilosophia(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Philosophia, JobId.Sage);

    public static NamedCommandResult MitAllyTaurochole(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteAllyMitigation(frame, Taurochole, HealRange, JobId.Sage, preferTankAndSelfFallback: true);

    public static NamedCommandResult MitAllyHaima(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteAllyMitigation(frame, Haima, HealRange, JobId.Sage, preferTankAndSelfFallback: true);

    public static NamedCommandResult MitAllyKrasis(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteAllyMitigation(frame, Krasis, HealRange, JobId.Sage, preferTankAndSelfFallback: true);

    public static NamedCommandResult UtilAntiKb(ICombatFrame frame, INamedCommandContext context) =>
        AcrCommonCommands.ExecuteSelfOgcd(frame, Surecast, JobId.Sage);
}
