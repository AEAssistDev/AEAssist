using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.BeastmasterAI.BeastmasterPolicy;
using static AEAssist4.Jobs.Beastmaster.BeastmasterActions;
using static AEAssist4.Jobs.Beastmaster.BeastmasterJobFacts;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>驯兽师 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class BeastmasterOgcdRules
{
    private const long ProcMarginMs = 250;

    /// <summary>自顶向下求值的静态 oGCD 优先级规则表。</summary>
    internal static readonly PriorityRule<BeastmasterOgcdContext>[] Rules =
    [
        new("bst.ogcd.personal-defense", PersonalDefenseRule),
        new("bst.ogcd.signature-move", SignatureMoveRule),
        new("bst.ogcd.potion", PotionRule),
        new("bst.ogcd.cheering", CheeringRule),
        new("bst.ogcd.encouragement", EncouragementRule),
        new("bst.ogcd.defensive-borrow", DefensiveBorrowRule),
        new("bst.ogcd.release", ReleaseRule),
        new("bst.ogcd.borrow", BorrowRule),
        new("bst.ogcd.shield-bash", ShieldBashRule),
        new("bst.ogcd.final-sting", FinalStingRule),
    ];

    /// <summary>按优先级链评估驯兽师 oGCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in BeastmasterOgcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult PersonalDefenseRule(in BeastmasterOgcdContext ctx) =>
        BeastmasterDefense.Personal(ctx.Frame) is { } defense
            ? defense
            : ResolverResult.NoDecision;

    private static ResolverResult SignatureMoveRule(in BeastmasterOgcdContext ctx) =>
        ctx.CanTargetHostileOgcd
        && !ctx.PackDying
        && ctx.HasFamiliar
        && ctx.Gauge is { PetTpGauge: >= PetTpCost }
        && ReadyOnTarget(ctx.Frame, SignatureMove, ctx.Target, ctx.Distance is { } sigDist && sigDist <= SignatureMoveRange - ctx.RangeMargin)
            ? IntentBuild.Ogcd(SignatureMove.Key, target: ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult PotionRule(in BeastmasterOgcdContext ctx) =>
        !ctx.Frame.BurstDisabled
        && !ctx.PackDying
        && ctx.Melee
        && ctx.Target is ({ IsBoss: true } or { IsDummy: true })
        && (ctx.Raid.RemainingMs > ProcMarginMs || PartyBurstWindow.Phase(ctx.Frame) is <= 22_000)
        && SettingQuery.ReadBoolOrDefault(ctx.ResolverContext, BeastmasterSettings.Potion, false)
        && FrameQuery.ActionReady(ctx.Frame, Potion.Key)
            ? IntentBuild.Potion(Potion.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult CheeringRule(in BeastmasterOgcdContext ctx)
    {
        if (ctx.PackDying || !ctx.HasFamiliar || !Ready(ctx.Frame, Cheering))
            return ResolverResult.NoDecision;

        var natural = ctx.Gauge?.NaturalInstinct ?? 0;
        var petTp = ctx.Gauge?.PetTpGauge ?? 0;
        var gain = CheeringBasePetTp + natural * CheeringPerStackPetTp;
        var shouldCheer = petTp < PetTpCost && (ctx.DumpBeforeFightEnd
            ? petTp + gain >= PetTpCost
            : natural > 0 && petTp + gain <= PetTpCap);
        return shouldCheer ? SelfOgcd(Cheering) : ResolverResult.NoDecision;
    }

    private static ResolverResult EncouragementRule(in BeastmasterOgcdContext ctx)
    {
        if (ctx.PackDying || !Ready(ctx.Frame, Encouragement))
            return ResolverResult.NoDecision;

        var mastered = ctx.Gauge?.MasteredInstinct ?? 0;
        var tp = ctx.Gauge?.TpGauge ?? 0;
        // 50 级攒三层回满，或用已有层数正好补到强化斧。终战前优先凑够一次出手。
        var gain = EncouragementBaseTp + mastered * EncouragementPerStackTp;
        var shouldEncourage = tp < TpCost && (ctx.DumpBeforeFightEnd
            ? tp + gain >= TpCost
            : mastered > 0 && (ctx.Level < MaxLevel || tp + gain >= TpCap));
        return shouldEncourage ? SelfOgcd(Encouragement) : ResolverResult.NoDecision;
    }

    private static ResolverResult DefensiveBorrowRule(in BeastmasterOgcdContext ctx) =>
        ctx.CanSpendKinship
        && ctx.Frame.AutoMitigationEnabled
        && BeastmasterDefense.NeedsDefensiveBorrow(ctx.Frame)
        && BeastmasterDefense.IsDefensiveHornConfigured(ctx.Frame)
        && Ready(ctx.Frame, Borrow)
            ? SelfOgcd(Borrow)
            : ResolverResult.NoDecision;

    private static ResolverResult ReleaseRule(in BeastmasterOgcdContext ctx) =>
        !ctx.PackDying && ctx.CanSpendKinship && Ready(ctx.Frame, Release)
            ? SelfOgcd(Release)
            : ResolverResult.NoDecision;

    private static ResolverResult BorrowRule(in BeastmasterOgcdContext ctx) =>
        !ctx.PackDying
        && ctx.CanSpendKinship
        && !BeastmasterDefense.HasAnyBorrowedInstinct(ctx.Frame)
        && Ready(ctx.Frame, Borrow)
            ? SelfOgcd(Borrow)
            : ResolverResult.NoDecision;

    private static ResolverResult ShieldBashRule(in BeastmasterOgcdContext ctx) =>
        ctx.CanTargetHostileOgcd
        && !ctx.PackDying
        && ReadyOnTarget(ctx.Frame, ShieldBash, ctx.Target, ctx.Distance is { } bashDist && bashDist <= ShieldBashRange - ctx.RangeMargin)
        && (ctx.Distance is > MeleeRange || ctx.Hits >= 2 || ctx.Raid.RemainingMs > ProcMarginMs || ctx.DumpBeforeFightEnd || !ctx.ExpectedSoon)
            ? IntentBuild.Ogcd(ShieldBash.Key, target: ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult FinalStingRule(in BeastmasterOgcdContext ctx) =>
        ctx.CanTargetHostileOgcd
        && !ctx.PackDying
        && SettingQuery.ReadBoolOrDefault(ctx.ResolverContext, BeastmasterSettings.UseFinalSting, false)
        && ctx.HasFamiliar
        && ctx.FightRemainingMs <= 2 * ctx.GcdMs
        && ReadyOnTarget(ctx.Frame, FinalSting, ctx.Target, ctx.Distance is { } stingDist && stingDist <= FinalStingRange - ctx.RangeMargin)
            ? IntentBuild.Ogcd(FinalSting.Key, target: ctx.Hostile)
            : ResolverResult.NoDecision;
}
