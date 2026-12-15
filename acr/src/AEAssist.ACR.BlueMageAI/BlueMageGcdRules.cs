using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.BlueMageAI.BlueMagePolicy;
using static AEAssist4.Jobs.BlueMage.BlueMageActions;
using static AEAssist4.Jobs.BlueMage.BlueMageJobFacts;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>青魔法师 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class BlueMageGcdRules
{
    private const long FinalStingWindowMs = 4_500;

    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    internal static readonly PriorityRule<BlueMageGcdContext>[] Rules =
    [
        new("blu.gcd.cleanse", CleanseRule),
        new("blu.gcd.heal", HealRule),
        new("blu.gcd.raise", RaiseRule),
        new("blu.gcd.gobskin", GobskinRule),
        new("blu.gcd.final-sting", FinalStingRule),
        new("blu.gcd.ultravibration", UltravibrationRule),
        new("blu.gcd.bristle-dot", BristleDotRule),
        new("blu.gcd.breath-of-magic", BreathOfMagicRule),
        new("blu.gcd.mortal-flame", MortalFlameRule),
        new("blu.gcd.whistle-opener", WhistleOpenerRule),
        new("blu.gcd.moon-flute", MoonFluteRule),
        new("blu.gcd.waxing-debuff", WaxingDebuffRule),
        new("blu.gcd.waxing-triple-trident", WaxingTripleTridentRule),
        new("blu.gcd.waxing-surpanakha-weave", WaxingSurpanakhaWeaveRule),
        new("blu.gcd.waxing-matra-magic", WaxingMatraMagicRule),
        new("blu.gcd.waxing-conviction-marcato", WaxingConvictionMarcatoRule),
        new("blu.gcd.waxing-winged-reprobation", WaxingWingedReprobationRule),
        new("blu.gcd.waxing-rose-of-destruction", WaxingRoseOfDestructionRule),
        new("blu.gcd.waxing-cold-fog", WaxingColdFogRule),
        new("blu.gcd.waxing-magic-hammer", WaxingMagicHammerRule),
        new("blu.gcd.waxing-bristle-torment", WaxingBristleTormentRule),
        new("blu.gcd.waxing-song-of-torment", WaxingSongOfTormentRule),
        new("blu.gcd.cold-fog", ColdFogRule),
        new("blu.gcd.conviction-marcato", ConvictionMarcatoRule),
        new("blu.gcd.debuff", DebuffRule),
        new("blu.gcd.matra-magic", MatraMagicRule),
        new("blu.gcd.triple-trident", TripleTridentRule),
        new("blu.gcd.rose-of-destruction", RoseOfDestructionRule),
        new("blu.gcd.winged-reprobation", WingedReprobationRule),
        new("blu.gcd.song-of-torment", SongOfTormentRule),
        new("blu.gcd.magic-hammer", MagicHammerRule),
        new("blu.gcd.candy-cane", CandyCaneRule),
        new("blu.gcd.aoe-filler", AoeFillerRule),
        new("blu.gcd.cannot-hardcast-filler", CannotHardcastFillerRule),
        new("blu.gcd.single-filler", SingleFillerRule),
    ];

    /// <summary>按优先级链评估青魔法师 GCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in BlueMageGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult CleanseRule(in BlueMageGcdContext ctx) =>
        ctx.CleanseEnabled && BlueMageHealing.SelectCleanse(ctx.Frame) is { } cleanse
            ? cleanse
            : ResolverResult.NoDecision;

    private static ResolverResult HealRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HealEnabled)
            return ResolverResult.NoDecision;

        var party = new BlueMageParty(ctx.Frame);
        return BlueMageHealing.SelectHeal(ctx.Frame, in party, emergencyOnly: ctx.WaxingLeft > 0) is { } heal
            ? heal
            : ResolverResult.NoDecision;
    }

    private static ResolverResult RaiseRule(in BlueMageGcdContext ctx) =>
        ctx.HealEnabled && ctx.WaxingLeft == 0 && BlueMageHealing.SelectRaiseGcd(ctx.Frame) is { } raise
            ? raise
            : ResolverResult.NoDecision;

    private static ResolverResult GobskinRule(in BlueMageGcdContext ctx) =>
        ctx.ShouldUseGobskin
            ? IntentBuild.Gcd(Gobskin.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    // 终战终极针斩杀（需用户开启开关）。
    private static ResolverResult FinalStingRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.FinalStingEnabled
        && ctx.FightRemainingMs <= FinalStingWindowMs
        && !HasStatus(ctx.Frame, BrushWithDeathStatus)
        && ctx.CanCast(FinalSting, ctx.Native)
        && ctx.CanReachTarget(FinalSting, MeleeRange)
            ? IntentBuild.Gcd(FinalSting.Key)
            : ResolverResult.NoDecision;

    // 群怪冻结 + 超振动连携。
    private static ResolverResult UltravibrationRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && !ctx.Frame.AoeDisabled && ctx.Aoe
        && IsTargetInSelfAoe(ctx.Frame, in ctx.Target, UltravibrationRadius)
        && HasAnyDeepFreeze(ctx.Frame) && ctx.CanCast(Ultravibration)
            ? IntentBuild.Gcd(Ultravibration.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    // 怒发冲冠快照魔法吐息 / 必灭之炎（月之笛外优先准备，避免在月之笛内读增益）。
    private static ResolverResult BristleDotRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft == 0 && (ctx.NeedsBreath || ctx.NeedsMortalFlame)
        && !ctx.BristleActive && !ctx.BristlePending && !ctx.HarmonizeActive && !ctx.TingleActive
        && ctx.CanCast(Bristle)
            ? IntentBuild.Gcd(Bristle.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult BreathOfMagicRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.NeedsBreath && ctx.CanCast(BreathOfMagic)
            ? IntentBuild.Gcd(BreathOfMagic.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult MortalFlameRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.NeedsMortalFlame && ctx.CanCast(MortalFlame, ctx.Native)
        && ctx.CanReachTarget(MortalFlame, AttackRange)
            ? IntentBuild.Gcd(MortalFlame.Key)
            : ResolverResult.NoDecision;

    // 月之笛前用口笛为渔叉三段增伤（30 秒持续时间可完整覆盖月之笛）。
    private static ResolverResult WhistleOpenerRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft == 0 && ctx.CanOpenMoonFlute && ctx.TripleReadySoon
        && !ctx.HarmonizeActive && !ctx.HarmonizePending && !ctx.BristleActive && ctx.CanCast(Whistle)
            ? IntentBuild.Gcd(Whistle.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult MoonFluteRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.CanOpenMoonFlute
            ? IntentBuild.Gcd(MoonFlute.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    // 月之笛狂战士化 15 秒爆发内优先级。
    private static ResolverResult WaxingDebuffRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HasTarget || ctx.WaxingLeft <= 0)
            return ResolverResult.NoDecision;

        if (TargetStatusRemaining(ctx.Frame, ctx.Target.ObjectId, OffGuardStatus) > 0
            || FrameQuery.RecentlyUsedAction(ctx.Frame, OffGuard.Key, StatusLandGuardMs)
            || FrameQuery.RecentlyUsedAction(ctx.Frame, PeculiarLight.Key, StatusLandGuardMs))
        {
            return ResolverResult.NoDecision;
        }

        if (ctx.Cleave2 && !ctx.Frame.AoeDisabled
            && IsTargetInSelfAoe(ctx.Frame, in ctx.Target, PeculiarLightRadius)
            && TargetStatusRemaining(ctx.Frame, ctx.Target.ObjectId, PeculiarLightStatus) <= 0
            && ctx.CanCast(PeculiarLight))
        {
            return IntentBuild.Gcd(PeculiarLight.Key, ActionTarget.Self);
        }

        return ctx.CanCast(OffGuard, ctx.Native) && ctx.CanReachTarget(OffGuard, AttackRange)
            ? IntentBuild.Gcd(OffGuard.Key)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult WaxingTripleTridentRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HasTarget || ctx.WaxingLeft <= 0 || ctx.HoldBurst
            || !ctx.CanCast(TripleTrident, ctx.Native) || !ctx.CanReachTarget(TripleTrident, MeleeRange))
        {
            return ResolverResult.NoDecision;
        }

        if (!ctx.TingleActive && !ctx.TinglePending && !ctx.HarmonizeActive && ctx.WaxingLeft >= 7_000
            && !ctx.BristleActive && ctx.CanCast(Tingle, ctx.Native) && ctx.CanReachTarget(Tingle, TingleRange))
        {
            return IntentBuild.Gcd(Tingle.Key);
        }

        return IntentBuild.Gcd(TripleTrident.Key);
    }

    // 穿甲散弹蓄有两层以上且 120s 超级能力技已泻出时，优先用短读条魔法打开能力技插槽，避免连续 2s 硬读条挤掉四连窗口。
    private static ResolverResult WaxingSurpanakhaWeaveRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HasTarget || ctx.WaxingLeft < 3_500 || ctx.SwiftcastActive || ctx.Frame.AoeDisabled)
            return ResolverResult.NoDecision;

        var needWeaveSlot = IsTargetInSelfAoe(ctx.Frame, in ctx.Target, SurpanakhaRadius)
            && Ready(ctx.Frame, Surpanakha)
            && (FrameQuery.Action(ctx.Frame, Surpanakha.Key)?.CurrentCharges ?? 0) >= 2
            && !(IsTargetInSelfAoe(ctx.Frame, in ctx.Target, NightbloomRadius) && Ready(ctx.Frame, Nightbloom) && !ctx.DotBlacklisted)
            && !(IsTargetInSelfAoe(ctx.Frame, in ctx.Target, BothEndsRadius) && Ready(ctx.Frame, BothEnds)
                && (!IsSpellAvailable(ctx.Frame, Nightbloom) || ctx.DotBlacklisted || ctx.FightEnding))
            && !(IsTargetInSelfAoe(ctx.Frame, in ctx.Target, SeaShantyRadius) && Ready(ctx.Frame, SeaShanty))
            && !(IsTargetInSelfAoe(ctx.Frame, in ctx.Target, BeingMortalRadius) && Ready(ctx.Frame, BeingMortal));
        if (!needWeaveSlot)
            return ResolverResult.NoDecision;

        if (!ctx.HarmonizeActive && ctx.CanCast(WingedReprobation, ctx.Native) && ctx.CanReachTarget(WingedReprobation, AttackRange))
            return IntentBuild.Gcd(WingedReprobation.Key);
        if (!ctx.HarmonizeActive && ctx.CanCast(SharpenedKnife, ctx.Native) && ctx.CanReachTarget(SharpenedKnife, MeleeRange))
            return IntentBuild.Gcd(SharpenedKnife.Key);
        if (ctx.CanCast(SonicBoom, ctx.Native) && ctx.CanReachTarget(SonicBoom, AttackRange))
            return IntentBuild.Gcd(SonicBoom.Key);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult WaxingMatraMagicRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft > 0 && !ctx.HoldBurst
        && ctx.CanCast(MatraMagic, ctx.Native) && ctx.CanReachTarget(MatraMagic, AttackRange)
            ? IntentBuild.Gcd(MatraMagic.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult WaxingConvictionMarcatoRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft > 0 && HasStatus(ctx.Frame, WingedRedemptionStatus)
        && ctx.CanCast(ConvictionMarcato, ctx.Native) && ctx.CanReachTarget(ConvictionMarcato, AttackRange)
            ? IntentBuild.Gcd(ConvictionMarcato.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult WaxingWingedReprobationRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft > 0
        && ctx.CanCast(WingedReprobation, ctx.Native) && ctx.CanReachTarget(WingedReprobation, AttackRange)
            ? IntentBuild.Gcd(WingedReprobation.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult WaxingRoseOfDestructionRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft > 0
        && ctx.CanCast(RoseOfDestruction, ctx.Native) && ctx.CanReachTarget(RoseOfDestruction, AttackRange)
            ? IntentBuild.Gcd(RoseOfDestruction.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult WaxingColdFogRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft > 0 && HasStatus(ctx.Frame, TouchOfFrostStatus) && ctx.CanCast(ColdFog)
            ? IntentBuild.Gcd(ColdFog.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult WaxingMagicHammerRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft > 0
        && ctx.CanCast(MagicHammer, ctx.Native) && ctx.CanReachTarget(MagicHammer, AttackRange)
            ? IntentBuild.Gcd(MagicHammer.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult WaxingBristleTormentRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft >= 5_000 && ctx.NeedsSongOfTorment
        && !ctx.BristleActive && !ctx.BristlePending && !ctx.HarmonizeActive && ctx.CanCast(Bristle)
            ? IntentBuild.Gcd(Bristle.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult WaxingSongOfTormentRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.WaxingLeft > 0 && ctx.NeedsSongOfTorment
        && ctx.CanCast(SongOfTorment, ctx.Native) && ctx.CanReachTarget(SongOfTorment, AttackRange)
            ? IntentBuild.Gcd(SongOfTorment.Key)
            : ResolverResult.NoDecision;

    // 常态循环：易伤、高威独立冷却 GCD、断罪飞翔与苦闷之歌。
    private static ResolverResult ColdFogRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && HasStatus(ctx.Frame, TouchOfFrostStatus) && ctx.CanCast(ColdFog)
            ? IntentBuild.Gcd(ColdFog.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult ConvictionMarcatoRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && HasStatus(ctx.Frame, WingedRedemptionStatus)
        && ctx.CanCast(ConvictionMarcato, ctx.Native) && ctx.CanReachTarget(ConvictionMarcato, AttackRange)
            ? IntentBuild.Gcd(ConvictionMarcato.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult DebuffRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HasTarget || ctx.MoonFluteSoon)
            return ResolverResult.NoDecision;

        if (TargetStatusRemaining(ctx.Frame, ctx.Target.ObjectId, OffGuardStatus) > 0
            || TargetStatusRemaining(ctx.Frame, ctx.Target.ObjectId, PeculiarLightStatus) > 0
            || FrameQuery.RecentlyUsedAction(ctx.Frame, OffGuard.Key, StatusLandGuardMs)
            || FrameQuery.RecentlyUsedAction(ctx.Frame, PeculiarLight.Key, StatusLandGuardMs))
        {
            return ResolverResult.NoDecision;
        }

        if (ctx.Cleave2 && !ctx.Frame.AoeDisabled
            && IsTargetInSelfAoe(ctx.Frame, in ctx.Target, PeculiarLightRadius)
            && ctx.CanCast(PeculiarLight))
        {
            return IntentBuild.Gcd(PeculiarLight.Key, ActionTarget.Self);
        }

        return ctx.CanCast(OffGuard, ctx.Native) && ctx.CanReachTarget(OffGuard, AttackRange)
            ? IntentBuild.Gcd(OffGuard.Key)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult MatraMagicRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && !ctx.MoonFluteSoon && !ctx.HoldBurst
        && ctx.CanCast(MatraMagic, ctx.Native) && ctx.CanReachTarget(MatraMagic, AttackRange)
        && (!ctx.MoonFluteEnabled || !IsSpellAvailable(ctx.Frame, MoonFlute) || ctx.FightEnding)
            ? IntentBuild.Gcd(MatraMagic.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult TripleTridentRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HasTarget || ctx.MoonFluteSoon || ctx.HoldBurst
            || !ctx.CanCast(TripleTrident, ctx.Native) || !ctx.CanReachTarget(TripleTrident, MeleeRange)
            || !(!ctx.MoonFluteEnabled || !IsSpellAvailable(ctx.Frame, MoonFlute) || ctx.FightEnding
                || CooldownRemaining(ctx.Frame, Nightbloom) > 25_000))
        {
            return ResolverResult.NoDecision;
        }

        if (!ctx.HarmonizeActive && !ctx.HarmonizePending && !ctx.BristleActive && !ctx.FightEnding && ctx.CanCast(Whistle))
            return IntentBuild.Gcd(Whistle.Key, ActionTarget.Self);
        if (!ctx.TingleActive && !ctx.TinglePending && !ctx.FightEnding
            && ctx.CanCast(Tingle, ctx.Native) && ctx.CanReachTarget(Tingle, TingleRange))
            return IntentBuild.Gcd(Tingle.Key);

        return IntentBuild.Gcd(TripleTrident.Key);
    }

    private static ResolverResult RoseOfDestructionRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.CanCast(RoseOfDestruction, ctx.Native) && ctx.CanReachTarget(RoseOfDestruction, AttackRange)
        && (!ctx.MoonFluteSoon || ctx.FightEnding || ctx.DowntimeImminent)
            ? IntentBuild.Gcd(RoseOfDestruction.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult WingedReprobationRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.CanCast(WingedReprobation, ctx.Native) && ctx.CanReachTarget(WingedReprobation, AttackRange)
            ? IntentBuild.Gcd(WingedReprobation.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult SongOfTormentRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HasTarget || !ctx.NeedsSongOfTorment)
            return ResolverResult.NoDecision;

        if (!ctx.BristleActive && !ctx.BristlePending && !ctx.HarmonizeActive && !ctx.TingleActive && ctx.CanCast(Bristle))
            return IntentBuild.Gcd(Bristle.Key, ActionTarget.Self);

        return ctx.CanCast(SongOfTorment, ctx.Native) && ctx.CanReachTarget(SongOfTorment, AttackRange)
            ? IntentBuild.Gcd(SongOfTorment.Key)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult MagicHammerRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.CanCast(MagicHammer, ctx.Native) && ctx.CanReachTarget(MagicHammer, AttackRange)
        && (ctx.Frame.Player.CurrentMp < 8_500 || !ctx.MoonFluteSoon)
            ? IntentBuild.Gcd(MagicHammer.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult CandyCaneRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.CanCast(CandyCane, ctx.Native) && ctx.CanReachTarget(CandyCane, AttackRange)
        && ctx.Frame.Player.CurrentMp < 8_000
            ? IntentBuild.Gcd(CandyCane.Key)
            : ResolverResult.NoDecision;

    // 2+ 目标顺劈 / 群体填充（220p + 50% 溅射 = 330p > 单体 220p）。
    private static ResolverResult AoeFillerRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HasTarget || ctx.Frame.AoeDisabled || !ctx.Cleave2)
            return ResolverResult.NoDecision;

        if (IsTargetInSelfAoe(ctx.Frame, in ctx.Target, RamsVoiceRadius) && ctx.CanCast(RamsVoice))
            return IntentBuild.Gcd(RamsVoice.Key, ActionTarget.Self);
        if (IsTargetInSelfAoe(ctx.Frame, in ctx.Target, HydroPullRadius) && ctx.CanCast(HydroPull))
            return IntentBuild.Gcd(HydroPull.Key, ActionTarget.Self);
        if (ctx.CanCast(Blaze, ctx.Native) && ctx.CanReachTarget(Blaze, AttackRange))
            return IntentBuild.Gcd(Blaze.Key);
        if (ctx.Aoe && ctx.CanCast(Tingle, ctx.Native) && ctx.CanReachTarget(Tingle, TingleRange))
            return IntentBuild.Gcd(Tingle.Key);

        return ResolverResult.NoDecision;
    }

    // 禁读条/移动中瞬发填充（哥布林乱拳）。
    private static ResolverResult CannotHardcastFillerRule(in BlueMageGcdContext ctx) =>
        ctx.HasTarget && ctx.CannotHardcastWithoutSwiftcast
        && ctx.CanCast(GoblinPunch, ctx.Native) && ctx.CanReachTarget(GoblinPunch, MeleeRange)
            ? IntentBuild.Gcd(GoblinPunch.Key)
            : ResolverResult.NoDecision;

    // 单体填充：强力守护时哥布林乱拳，否则近战锋利菜刀 / 远程音爆 / 基础水炮。
    // 禁读条且无即刻咏唱时已在上一条决定瞬发或留空，不向下落到普通填充。
    private static ResolverResult SingleFillerRule(in BlueMageGcdContext ctx)
    {
        if (!ctx.HasTarget || ctx.CannotHardcastWithoutSwiftcast)
            return ResolverResult.NoDecision;

        if (HasStatus(ctx.Frame, MightyGuardStatus)
            && ctx.CanCast(GoblinPunch, ctx.Native) && ctx.CanReachTarget(GoblinPunch, MeleeRange))
            return IntentBuild.Gcd(GoblinPunch.Key);

        if (ctx.ReserveMpForRestore)
            return ResolverResult.NoDecision;

        if (ctx.CanCast(SharpenedKnife, ctx.Native) && ctx.CanReachTarget(SharpenedKnife, MeleeRange))
            return IntentBuild.Gcd(SharpenedKnife.Key);
        if (ctx.CanCast(SonicBoom, ctx.Native) && ctx.CanReachTarget(SonicBoom, AttackRange))
            return IntentBuild.Gcd(SonicBoom.Key);
        if (ctx.CanCast(GoblinPunch, ctx.Native) && ctx.CanReachTarget(GoblinPunch, MeleeRange))
            return IntentBuild.Gcd(GoblinPunch.Key);
        if (ctx.CanCast(WaterCannon, ctx.Native) && ctx.CanReachTarget(WaterCannon, AttackRange))
            return IntentBuild.Gcd(WaterCannon.Key);

        return ResolverResult.NoDecision;
    }
}
