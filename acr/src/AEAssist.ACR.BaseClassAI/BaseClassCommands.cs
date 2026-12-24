using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlackMage;
using AEAssist4.Jobs.Monk;
using AEAssist4.Jobs.Paladin;

namespace AEAssist.ACR.BaseClassAI;

/// <summary>基础职业在 30 级前可用的通用防御命令：铁壁、雪仇、牵制、昏乱与打断。</summary>
internal static class BaseClassCommands
{
    public const string CommandReprisal = "mit.party.reprisal";
    public const string CommandRampart = "mit.self.rampart";
    public const string CommandFeint = "mit.party.feint";
    public const string CommandAddle = "mit.party.addle";
    public const string CommandInterrupt = "util.interrupt";

    public static readonly CommandSpec SpecReprisal = AcrCommonCommands.MitigationSpec(
        "Cast Reprisal to reduce damage dealt by nearby enemies.", CommandReprisal);
    public static readonly CommandSpec SpecRampart = AcrCommonCommands.MitigationSpec(
        "Cast Rampart to reduce incoming damage for 20s.", CommandRampart);
    public static readonly CommandSpec SpecFeint = AcrCommonCommands.MitigationSpec(
        "Cast Feint on the current hostile target to reduce its damage dealt.", CommandFeint);
    public static readonly CommandSpec SpecAddle = AcrCommonCommands.MitigationSpec(
        "Cast Addle on the current hostile target to reduce its magic damage dealt.", CommandAddle);
    public static readonly CommandSpec SpecInterrupt = AcrCommonCommands.UtilitySpec(
        "Interrupt the current hostile target's cast when it can be interrupted.", CommandInterrupt);

    public static NamedCommandResult Reprisal(ICombatFrame frame, INamedCommandContext context)
        => AcrCommonCommands.ExecuteSelfOgcd(frame, PaladinActions.Reprisal, frame.Player.JobId.GetValueOrDefault());

    public static NamedCommandResult Rampart(ICombatFrame frame, INamedCommandContext context)
        => AcrCommonCommands.ExecuteSelfOgcd(frame, PaladinActions.Rampart, frame.Player.JobId.GetValueOrDefault());

    public static NamedCommandResult Feint(ICombatFrame frame, INamedCommandContext context)
        => MeleeMitigationQuery.TryExecuteFeintCommand(frame, MonkActions.Feint, 10f);

    public static NamedCommandResult Addle(ICombatFrame frame, INamedCommandContext context)
        => CasterMitigationQuery.TryExecuteAddleCommand(frame, BlackMageActions.Addle, 25f);

    public static NamedCommandResult Interrupt(ICombatFrame frame, INamedCommandContext context)
        => AcrCommonCommands.ExecuteInterrupt(frame, BaseClassArcherActions.HeadGraze, 25f, frame.Player.JobId.GetValueOrDefault());

    public static NamedCommandResult TankInterrupt(ICombatFrame frame, INamedCommandContext context)
        => AcrCommonCommands.ExecuteInterrupt(frame, PaladinActions.Interject, 3f, frame.Player.JobId.GetValueOrDefault());

    public static Rotation AddTankCommands(Rotation rotation) => rotation
        .Command(CommandReprisal, Reprisal, SpecReprisal)
        .Command(CommandRampart, Rampart, SpecRampart)
        .Command(CommandInterrupt, TankInterrupt, SpecInterrupt);

    public static Rotation AddFeintCommand(Rotation rotation)
        => rotation.Command(CommandFeint, Feint, SpecFeint);

    public static Rotation AddAddleCommand(Rotation rotation)
        => rotation.Command(CommandAddle, Addle, SpecAddle);

    public static Rotation AddRangedInterruptCommand(Rotation rotation)
        => rotation.Command(CommandInterrupt, Interrupt, SpecInterrupt);
}
