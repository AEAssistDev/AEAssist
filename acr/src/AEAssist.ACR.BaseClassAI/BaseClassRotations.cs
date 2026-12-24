using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Bard;
using AEAssist4.Jobs.BlackMage;
using AEAssist4.Jobs.Dragoon;
using AEAssist4.Jobs.Monk;
using AEAssist4.Jobs.Ninja;
using AEAssist4.Jobs.Paladin;
using AEAssist4.Jobs.Summoner;
using AEAssist4.Jobs.Warrior;
using AEAssist4.Jobs.WhiteMage;

namespace AEAssist.ACR.BaseClassAI;

/// <summary>九个基础职业 1–30 级的轻量纯优先级循环，直接消费原始帧与真实量谱。</summary>
internal static class BaseClassRotations
{
    public static Rotation Create(RotationId rotationId) => rotationId.Value switch
    {
        "ai.gla" => Build(JobId.Gladiator, JobId.Paladin, "ai.gla", PaladinActions.Catalog,
            BaseClassUiKind.Tank, GladiatorGcd, GladiatorOgcd, BaseClassCommands.AddTankCommands),
        "ai.pgl" => Build(JobId.Pugilist, JobId.Monk, "ai.pgl", MonkActions.Catalog,
            BaseClassUiKind.Melee, PugilistGcd, PugilistOgcd, BaseClassCommands.AddFeintCommand),
        "ai.mrd" => Build(JobId.Marauder, JobId.Warrior, "ai.mrd", WarriorActions.Catalog,
            BaseClassUiKind.Tank, MarauderGcd, MarauderOgcd, BaseClassCommands.AddTankCommands),
        "ai.lnc" => Build(JobId.Lancer, JobId.Dragoon, "ai.lnc", DragoonActions.Catalog,
            BaseClassUiKind.Melee, LancerGcd, LancerOgcd, BaseClassCommands.AddFeintCommand),
        "ai.arc" => Build(JobId.Archer, JobId.Bard, "ai.arc", BaseClassArcherActions.Catalog,
            BaseClassUiKind.Ranged, ArcherGcd, ArcherOgcd, BaseClassCommands.AddRangedInterruptCommand),
        "ai.cnj" => Build(JobId.Conjurer, JobId.WhiteMage, "ai.cnj", WhiteMageActions.Catalog,
            BaseClassUiKind.Healer, ConjurerGcd, NoOgcd, null),
        "ai.thm" => Build(JobId.Thaumaturge, JobId.BlackMage, "ai.thm", BlackMageActions.Catalog,
            BaseClassUiKind.Caster, ThaumaturgeGcd, ThaumaturgeOgcd, BaseClassCommands.AddAddleCommand),
        "ai.acn" => Build(JobId.Arcanist, JobId.Summoner, "ai.acn", SummonerActions.Catalog,
            BaseClassUiKind.Caster, ArcanistGcd, ArcanistOgcd, BaseClassCommands.AddAddleCommand),
        "ai.rog" => Build(JobId.Rogue, JobId.Ninja, "ai.rog", NinjaActions.Catalog,
            BaseClassUiKind.Melee, RogueGcd, NoOgcd, BaseClassCommands.AddFeintCommand),
        _ => throw new ArgumentOutOfRangeException(nameof(rotationId)),
    };

    private static ResolverResult NoOgcd(ICombatFrame frame, ICallbackContext? context) => ResolverResult.NoDecision;

    private static readonly ActionCatalogEntry[] RubyGemActions =
        [SummonerActions.RubyRuin, SummonerActions.RubyRuinII, SummonerActions.RubyRuinIII, SummonerActions.RubyRite];
    private static readonly ActionCatalogEntry[] TopazGemActions =
        [SummonerActions.TopazRuin, SummonerActions.TopazRuinII, SummonerActions.TopazRuinIII, SummonerActions.TopazRite];
    private static readonly ActionCatalogEntry[] EmeraldGemActions =
        [SummonerActions.EmeraldRuin, SummonerActions.EmeraldRuinII, SummonerActions.EmeraldRuinIII, SummonerActions.EmeraldRite];
    private static readonly ActionCatalogEntry[] SummonActions =
        [SummonerActions.SummonTopaz, SummonerActions.SummonEmerald, SummonerActions.SummonRuby];

    private static Rotation Build(
        JobId baseJob,
        JobId mappedJob,
        string rotationId,
        ActionCatalog sourceCatalog,
        BaseClassUiKind uiKind,
        Func<ICombatFrame, ICallbackContext?, ResolverResult> gcd,
        Func<ICombatFrame, ICallbackContext?, ResolverResult> ogcd,
        Func<Rotation, Rotation>? commands)
    {
        var rotation = Rotation.Create()
            .ActionCatalog(BaseClassActions.CatalogFor(mappedJob, sourceCatalog))
            .Ui(BaseClassUi.Build(rotationId, uiKind))
            .Resolver(ResolverLane.Gcd, "base-gcd", (frame, context) => gcd(frame, context))
            .Resolver(ResolverLane.Ogcd, "base-ogcd", (frame, context) => ogcd(frame, context));
        return commands is null ? rotation : commands(rotation);
    }

    private static ResolverResult GladiatorGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (!BaseClassActions.TargetValid(frame)) return ResolverResult.NoDecision;
        if (frame.Encounter.InCombat != true
            && !SettingQuery.ReadBoolOrDefault(context, BaseClassActions.AutoPullKey, true))
            return ResolverResult.NoDecision;
        if (!BaseClassActions.InAttackRange(frame, JobId.Gladiator))
        {
            return BaseClassActions.InAttackRange(frame, JobId.Gladiator, 15f)
                && BaseClassActions.Ready(frame, PaladinActions.ShieldLob)
                ? BaseClassActions.Gcd(PaladinActions.ShieldLob)
                : ResolverResult.NoDecision;
        }
        if (BaseClassActions.Hits(frame, 5f) >= 3 && BaseClassActions.Ready(frame, PaladinActions.TotalEclipse))
            return BaseClassActions.Gcd(PaladinActions.TotalEclipse);
        if (BaseClassActions.Ready(frame, PaladinActions.RageOfHalone))
            return BaseClassActions.Gcd(PaladinActions.RageOfHalone);
        if (BaseClassActions.Ready(frame, PaladinActions.RiotBlade))
            return BaseClassActions.Gcd(PaladinActions.RiotBlade);
        return BaseClassActions.Ready(frame, PaladinActions.FastBlade)
            ? BaseClassActions.Gcd(PaladinActions.FastBlade)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult GladiatorOgcd(ICombatFrame frame, ICallbackContext? context)
        => frame.Encounter.InCombat == true && BaseClassActions.Ready(frame, PaladinActions.FightOrFlight)
            ? BaseClassActions.Ogcd(PaladinActions.FightOrFlight, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult MarauderGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (!BaseClassActions.TargetValid(frame)) return ResolverResult.NoDecision;
        if (frame.Encounter.InCombat != true
            && !SettingQuery.ReadBoolOrDefault(context, BaseClassActions.AutoPullKey, true))
            return ResolverResult.NoDecision;
        if (!BaseClassActions.InAttackRange(frame, JobId.Marauder))
        {
            return BaseClassActions.InAttackRange(frame, JobId.Marauder, 15f)
                && BaseClassActions.Ready(frame, WarriorActions.Tomahawk)
                ? BaseClassActions.Gcd(WarriorActions.Tomahawk)
                : ResolverResult.NoDecision;
        }
        if (BaseClassActions.Hits(frame, 5f) >= 3 && BaseClassActions.Ready(frame, WarriorActions.Overpower))
            return BaseClassActions.Gcd(WarriorActions.Overpower);
        if (BaseClassActions.Ready(frame, WarriorActions.StormsPath))
            return BaseClassActions.Gcd(WarriorActions.StormsPath);
        if (BaseClassActions.Ready(frame, WarriorActions.Maim))
            return BaseClassActions.Gcd(WarriorActions.Maim);
        return BaseClassActions.Ready(frame, WarriorActions.HeavySwing)
            ? BaseClassActions.Gcd(WarriorActions.HeavySwing)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult MarauderOgcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.Encounter.InCombat != true) return ResolverResult.NoDecision;
        if (BaseClassActions.Ready(frame, WarriorActions.Burst))
            return BaseClassActions.Ogcd(WarriorActions.Burst, ActionTarget.Self);
        return BaseClassActions.Ready(frame, WarriorActions.Infuriate)
            ? BaseClassActions.Ogcd(WarriorActions.Infuriate, ActionTarget.Self)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult PugilistGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (!BaseClassActions.TargetValid(frame)
            || !BaseClassActions.InAttackRange(frame, JobId.Pugilist))
            return ResolverResult.NoDecision;
        if (BaseClassActions.Hits(frame, 5f) >= 3
            && BaseClassActions.Ready(frame, MonkActions.ArmOfTheDestroyer))
            return BaseClassActions.Gcd(MonkActions.ArmOfTheDestroyer);

        if (FrameQuery.HasPlayerStatus(frame, MonkJobFacts.CoeurlFormStatus))
        {
            if (BaseClassActions.Ready(frame, MonkActions.Demolish))
                return BaseClassActions.Gcd(MonkActions.Demolish);
            if (BaseClassActions.Ready(frame, MonkActions.SnapPunch))
                return BaseClassActions.Gcd(MonkActions.SnapPunch);
        }
        else if (FrameQuery.HasPlayerStatus(frame, MonkJobFacts.RaptorFormStatus))
        {
            if (BaseClassActions.Ready(frame, MonkActions.TwinSnakes))
                return BaseClassActions.Gcd(MonkActions.TwinSnakes);
            if (BaseClassActions.Ready(frame, MonkActions.TrueStrike))
                return BaseClassActions.Gcd(MonkActions.TrueStrike);
        }
        else
        {
            if (BaseClassActions.Ready(frame, MonkActions.DragonKick))
                return BaseClassActions.Gcd(MonkActions.DragonKick);
            if (BaseClassActions.Ready(frame, MonkActions.Bootshine))
                return BaseClassActions.Gcd(MonkActions.Bootshine);
        }
        return ResolverResult.NoDecision;
    }

    private static ResolverResult PugilistOgcd(ICombatFrame frame, ICallbackContext? context)
    {
        var chakra = frame.JobGauge?.Monk?.Chakra ?? 0;
        return chakra >= MonkJobFacts.ChakraCap
            && BaseClassActions.Ready(frame, MonkActions.SteelPeak)
                ? BaseClassActions.Ogcd(MonkActions.SteelPeak)
                : ResolverResult.NoDecision;
    }

    private static ResolverResult LancerGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (!BaseClassActions.TargetValid(frame)) return ResolverResult.NoDecision;
        if (!BaseClassActions.InAttackRange(frame, JobId.Lancer))
        {
            return BaseClassActions.InAttackRange(frame, JobId.Lancer, 15f)
                && BaseClassActions.Ready(frame, DragoonActions.PiercingTalon)
                ? BaseClassActions.Gcd(DragoonActions.PiercingTalon)
                : ResolverResult.NoDecision;
        }
        if (BaseClassActions.Hits(frame, 5f) >= 3 && BaseClassActions.Ready(frame, DragoonActions.DoomSpike))
            return BaseClassActions.Gcd(DragoonActions.DoomSpike);
        if (BaseClassActions.Ready(frame, DragoonActions.Disembowel))
            return BaseClassActions.Gcd(DragoonActions.Disembowel);
        if (BaseClassActions.Ready(frame, DragoonActions.FullThrust))
            return BaseClassActions.Gcd(DragoonActions.FullThrust);
        if (BaseClassActions.Ready(frame, DragoonActions.VorpalThrust))
            return BaseClassActions.Gcd(DragoonActions.VorpalThrust);
        return BaseClassActions.Ready(frame, DragoonActions.TrueThrust)
            ? BaseClassActions.Gcd(DragoonActions.TrueThrust)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult LancerOgcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.Encounter.InCombat != true) return ResolverResult.NoDecision;
        if (BaseClassActions.Ready(frame, DragoonActions.LifeSurge))
            return BaseClassActions.Ogcd(DragoonActions.LifeSurge, ActionTarget.Self);
        return BaseClassActions.Ready(frame, DragoonActions.LanceCharge)
            ? BaseClassActions.Ogcd(DragoonActions.LanceCharge, ActionTarget.Self)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult ArcherGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (!BaseClassActions.TargetValid(frame)
            || !BaseClassActions.InAttackRange(frame, JobId.Archer))
            return ResolverResult.NoDecision;
        if (BaseClassActions.Hits(frame, 5f) >= 3
            && BaseClassActions.Ready(frame, BaseClassArcherActions.QuickNock))
            return BaseClassActions.Gcd(BaseClassArcherActions.QuickNock);
        if (!BaseClassActions.HasTargetStatus(frame, BardJobStatusIds.VenomousBite)
            && !BaseClassActions.HasTargetStatus(frame, BardJobStatusIds.CausticBite)
            && BaseClassActions.Ready(frame, BaseClassArcherActions.VenomousBite))
            return BaseClassActions.Gcd(BaseClassArcherActions.VenomousBite);
        if (!BaseClassActions.HasTargetStatus(frame, BardJobStatusIds.Windbite)
            && !BaseClassActions.HasTargetStatus(frame, BardJobStatusIds.Stormbite)
            && BaseClassActions.Ready(frame, BaseClassArcherActions.Windbite))
            return BaseClassActions.Gcd(BaseClassArcherActions.Windbite);
        if (BaseClassActions.Ready(frame, BaseClassArcherActions.StraightShot))
            return BaseClassActions.Gcd(BaseClassArcherActions.StraightShot);
        return BaseClassActions.Ready(frame, BaseClassArcherActions.HeavyShot)
            ? BaseClassActions.Gcd(BaseClassArcherActions.HeavyShot)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult ArcherOgcd(ICombatFrame frame, ICallbackContext? context)
        => frame.Encounter.InCombat == true
            && BaseClassActions.Ready(frame, BaseClassArcherActions.Bloodletter)
                ? BaseClassActions.Ogcd(BaseClassArcherActions.Bloodletter)
                : ResolverResult.NoDecision;

    private static ResolverResult ConjurerGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (SettingQuery.ReadBoolOrDefault(context, BaseClassActions.AutoHealKey, true))
        {
            if (BaseClassActions.TryDispellablePartyMember(frame, out var debuffed)
                && BaseClassActions.Ready(frame, WhiteMageActions.Esuna))
                return BaseClassActions.Gcd(WhiteMageActions.Esuna, ActionTarget.ForObjectId(debuffed.ObjectId));

            if (BaseClassActions.TryLowestHpPartyMember(frame, 65, out var injured))
            {
                var target = ActionTarget.ForObjectId(injured.ObjectId);
                var hp = FrameQuery.HpPercent(injured) ?? 100;
                if (hp <= 35 && BaseClassActions.Ready(frame, WhiteMageActions.CureII))
                    return BaseClassActions.Gcd(WhiteMageActions.CureII, target);
                if (BaseClassActions.LowPartyCount(frame, 60) >= 2
                    && BaseClassActions.Ready(frame, WhiteMageActions.Medica))
                    return BaseClassActions.Gcd(WhiteMageActions.Medica, ActionTarget.Self);
                if (BaseClassActions.Ready(frame, WhiteMageActions.CureII))
                    return BaseClassActions.Gcd(WhiteMageActions.CureII, target);
                if (BaseClassActions.Ready(frame, WhiteMageActions.Cure))
                    return BaseClassActions.Gcd(WhiteMageActions.Cure, target);
            }
        }

        if (!BaseClassActions.TargetValid(frame)
            || !BaseClassActions.InAttackRange(frame, JobId.Conjurer))
            return ResolverResult.NoDecision;
        if (!BaseClassActions.HasTargetStatus(frame, WhiteMageJobFacts.AeroStatus)
            && BaseClassActions.Ready(frame, WhiteMageActions.Dot))
            return BaseClassActions.Gcd(WhiteMageActions.Dot);
        return BaseClassActions.Ready(frame, WhiteMageActions.Filler)
            ? BaseClassActions.Gcd(WhiteMageActions.Filler)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult ThaumaturgeGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (!BaseClassActions.TargetValid(frame)
            || !BaseClassActions.InAttackRange(frame, JobId.Thaumaturge))
            return ResolverResult.NoDecision;

        var gauge = frame.JobGauge?.BlackMage;
        var inAstralFire = gauge?.InAstralFire == true;
        var inUmbralIce = gauge?.InUmbralIce == true;
        var mpPercent = FrameQuery.MpPercent(frame.Player) ?? 100;
        var level = frame.Player.Level ?? 30;

        if (inAstralFire && mpPercent <= 20)
        {
            if (level < BlackMageJobFacts.TransposeLevel && BaseClassActions.Ready(frame, BlackMageActions.Blizzard))
                return BaseClassActions.Gcd(BlackMageActions.Blizzard);
            return ResolverResult.NoDecision;
        }

        if (!BaseClassActions.HasTargetStatus(frame, BlackMageJobFacts.ThunderStatus)
            && !BaseClassActions.HasTargetStatus(frame, BlackMageJobFacts.ThunderIIStatus))
        {
            if (BaseClassActions.Hits(frame, 8f) >= 3
                && BaseClassActions.Ready(frame, BlackMageActions.ThunderII))
                return BaseClassActions.Gcd(BlackMageActions.ThunderII);
            if (BaseClassActions.Ready(frame, BlackMageActions.Thunder))
                return BaseClassActions.Gcd(BlackMageActions.Thunder);
        }

        if (BaseClassActions.Hits(frame, 8f) >= 3)
        {
            if (inAstralFire && BaseClassActions.Ready(frame, BlackMageActions.FireII))
                return BaseClassActions.Gcd(BlackMageActions.FireII);
            if (inUmbralIce && BaseClassActions.Ready(frame, BlackMageActions.BlizzardII))
                return BaseClassActions.Gcd(BlackMageActions.BlizzardII);
        }

        if (inAstralFire)
            return BaseClassActions.Ready(frame, BlackMageActions.Fire)
                ? BaseClassActions.Gcd(BlackMageActions.Fire)
                : ResolverResult.NoDecision;
        if (inUmbralIce)
        {
            if (mpPercent < 100 && BaseClassActions.Ready(frame, BlackMageActions.Blizzard))
                return BaseClassActions.Gcd(BlackMageActions.Blizzard);
            if (BaseClassActions.Ready(frame, BlackMageActions.Fire))
                return BaseClassActions.Gcd(BlackMageActions.Fire);
            return BaseClassActions.Ready(frame, BlackMageActions.Blizzard)
                ? BaseClassActions.Gcd(BlackMageActions.Blizzard)
                : ResolverResult.NoDecision;
        }
        if (BaseClassActions.Ready(frame, BlackMageActions.Blizzard))
            return BaseClassActions.Gcd(BlackMageActions.Blizzard);
        return BaseClassActions.Ready(frame, BlackMageActions.Fire)
            ? BaseClassActions.Gcd(BlackMageActions.Fire)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult ThaumaturgeOgcd(ICombatFrame frame, ICallbackContext? context)
    {
        var gauge = frame.JobGauge?.BlackMage;
        var mpPercent = FrameQuery.MpPercent(frame.Player) ?? 100;
        if (gauge?.InAstralFire == true && mpPercent <= 20
            && BaseClassActions.Ready(frame, BlackMageActions.Transpose))
            return BaseClassActions.Ogcd(BlackMageActions.Transpose, ActionTarget.Self);
        if (mpPercent <= 30 && BaseClassActions.Ready(frame, BlackMageActions.LucidDreaming))
            return BaseClassActions.Ogcd(BlackMageActions.LucidDreaming, ActionTarget.Self);
        return ResolverResult.NoDecision;
    }

    private static ResolverResult ArcanistGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (!BaseClassActions.TargetValid(frame)
            || !BaseClassActions.InAttackRange(frame, JobId.Arcanist))
            return ResolverResult.NoDecision;

        var gauge = frame.JobGauge?.Summoner;
        if (gauge?.HasCarbuncle != true && BaseClassActions.Ready(frame, SummonerActions.SummonCarbuncle))
            return BaseClassActions.Gcd(SummonerActions.SummonCarbuncle, ActionTarget.Self);

        if (gauge?.AttunementType is { } element)
        {
            var gem = element switch
            {
                SummonerAttunement.Ifrit => FirstReady(frame, RubyGemActions),
                SummonerAttunement.Titan => FirstReady(frame, TopazGemActions),
                SummonerAttunement.Garuda => FirstReady(frame, EmeraldGemActions),
                _ => null,
            };
            if (gem is { } action)
                return BaseClassActions.Gcd(action);
        }

        if (gauge is { Attunement: 0 } or null)
        {
            if (BaseClassActions.Ready(frame, SummonerActions.Aethercharge))
                return BaseClassActions.Gcd(SummonerActions.Aethercharge, ActionTarget.Self);
            var summon = FirstReady(frame, SummonActions);
            if (summon is { } action)
                return BaseClassActions.Gcd(action);
        }

        if (BaseClassActions.Hits(frame, 5f) >= 3
            && BaseClassActions.Ready(frame, SummonerActions.Outburst))
            return BaseClassActions.Gcd(SummonerActions.Outburst);
        return BaseClassActions.Ready(frame, SummonerActions.Ruin)
            ? BaseClassActions.Gcd(SummonerActions.Ruin)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult ArcanistOgcd(ICombatFrame frame, ICallbackContext? context)
    {
        var gauge = frame.JobGauge?.Summoner;
        if (gauge is { AetherflowStacks: > 0 }
            && BaseClassActions.Ready(frame, SummonerActions.Fester))
            return BaseClassActions.Ogcd(SummonerActions.Fester);
        return (gauge?.AetherflowStacks ?? 0) < SummonerJobFacts.AetherflowCap
            && BaseClassActions.Ready(frame, SummonerActions.EnergyDrain)
                ? BaseClassActions.Ogcd(SummonerActions.EnergyDrain)
                : ResolverResult.NoDecision;
    }

    private static ResolverResult RogueGcd(ICombatFrame frame, ICallbackContext? context)
    {
        if (!BaseClassActions.TargetValid(frame)) return ResolverResult.NoDecision;
        if (!BaseClassActions.InAttackRange(frame, JobId.Rogue))
        {
            return BaseClassActions.InAttackRange(frame, JobId.Rogue, 15f)
                && BaseClassActions.Ready(frame, NinjaActions.ThrowingDagger)
                ? BaseClassActions.Gcd(NinjaActions.ThrowingDagger)
                : ResolverResult.NoDecision;
        }
        if (BaseClassActions.Hits(frame, 5f) >= 3
            && BaseClassActions.Ready(frame, NinjaActions.DeathBlossom))
            return BaseClassActions.Gcd(NinjaActions.DeathBlossom);
        if (BaseClassActions.Ready(frame, NinjaActions.AeolianEdge))
            return BaseClassActions.Gcd(NinjaActions.AeolianEdge);
        if (BaseClassActions.Ready(frame, NinjaActions.GustSlash))
            return BaseClassActions.Gcd(NinjaActions.GustSlash);
        return BaseClassActions.Ready(frame, NinjaActions.SpinningEdge)
            ? BaseClassActions.Gcd(NinjaActions.SpinningEdge)
            : ResolverResult.NoDecision;
    }

    private static ActionCatalogEntry? FirstReady(ICombatFrame frame, ActionCatalogEntry[] actions)
    {
        foreach (var action in actions)
        {
            if (BaseClassActions.Ready(frame, action))
                return action;
        }
        return null;
    }
}
