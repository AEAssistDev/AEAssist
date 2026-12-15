using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Monk.MonkActions;
using static AEAssist4.Jobs.Monk.MonkJobFacts;

namespace AEAssist.ACR.MonkAI;

/// <summary>武僧 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class MonkOgcdRules
{
    /// <summary>自顶向下求值的静态 oGCD 优先级规则表。</summary>
    public static readonly PriorityRule<MonkOgcdContext>[] Rules =
    [
        new("mnk.ogcd.brotherhood", OgcdBrotherhood),
        new("mnk.ogcd.riddle-of-fire", OgcdRiddleOfFire),
        new("mnk.ogcd.potion", OgcdPotion),
        new("mnk.ogcd.chakra-spender", OgcdChakraSpender),
        new("mnk.ogcd.riddle-of-wind", OgcdRiddleOfWind),
        new("mnk.ogcd.perfect-balance", OgcdPerfectBalance),
        new("mnk.ogcd.true-north", OgcdTrueNorth),
    ];

    /// <summary>按优先级链求值武僧 oGCD 动作并输出命中规则标识。</summary>
    public static ResolverResult Evaluate(in MonkOgcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate<MonkOgcdContext>(Rules, in ctx, out matchedRuleId);

    // 2a. 义结金兰（对齐开场团辅窗）
    private static ResolverResult OgcdBrotherhood(in MonkOgcdContext ctx)
    {
        if (ctx.AllowBurstWindow
            && !ctx.HoldLongTrashBurst
            && ctx.Level >= BrotherhoodLevel
            && ctx.OpenerSettled
            && !ctx.WaitForExpectedSupport
            && !PartyBuffOverlapQuery.HasOtherPartyMemberBuff(ctx.Frame, BrotherhoodStatus)
            && ctx.FightRemainingMs > 10_000
            && ctx.DowntimeInMs > 10_000
            && MonkPolicy.Ready(ctx.Frame, Brotherhood))
        {
            return MonkPolicy.SelfOgcd(Brotherhood);
        }

        return ResolverResult.NoDecision;
    }

    // 2b. 红莲极意（对齐义结金兰，若金兰即将在 <= 4s 内就绪则略微等待重叠）
    private static ResolverResult OgcdRiddleOfFire(in MonkOgcdContext ctx)
    {
        if (ctx.AllowBurstWindow
            && !ctx.HoldShortTrashBurst
            && ctx.Level >= RiddleOfFireLevel
            && ctx.OpenerSettled
            && !ctx.WaitForExpectedSupport
            && !ctx.WaitForBrotherhood
            && ctx.FightRemainingMs > 8_000
            && ctx.DowntimeInMs > 8_000
            && MonkPolicy.Ready(ctx.Frame, RiddleOfFire))
        {
            return MonkPolicy.SelfOgcd(RiddleOfFire);
        }

        return ResolverResult.NoDecision;
    }

    // 3. 偶数分钟爆发药（红莲+金兰期间对 Boss/训练假人）
    private static ResolverResult OgcdPotion(in MonkOgcdContext ctx)
    {
        if (!ctx.Frame.BurstDisabled
            && ctx.MeleeReachable
            && (ctx.RofActive || ctx.BrotherhoodActive)
            && ctx.Target is ({ IsBoss: true } or { IsDummy: true })
            && PartyBurstWindow.Phase(ctx.Frame) is <= 25_000
            && SettingQuery.ReadBoolOrDefault(ctx.Context, MonkSettings.Potion, false)
            && FrameQuery.ActionReady(ctx.Frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        return ResolverResult.NoDecision;
    }

    // 4. 满 5 斗气倾泻；若红莲极意/义结金兰/预期团辅极临近（<= 1s）且未临近 10 档溢出，让路高优爆发
    private static ResolverResult OgcdChakraSpender(in MonkOgcdContext ctx)
    {
        if (ctx.Gauge.Chakra < ChakraCost || ctx.YieldChakraForBurst)
            return ResolverResult.NoDecision;

        if (ctx.Level >= HowlingFistLevel
            && !ctx.Frame.AoeDisabled
            && (!ctx.MeleeReachable || MonkPolicy.ChakraLineHits(ctx.Frame, ctx.Target) * ctx.AoePotency > ctx.SinglePotency)
            && MonkPolicy.ReadyOnTarget(ctx.Frame, HowlingFist, ctx.Target, ctx.Distance is <= EnlightenmentLineLength))
        {
            return IntentBuild.Ogcd(HowlingFist.Key, target: ctx.Hostile);
        }

        if (MonkPolicy.ReadyOnTarget(ctx.Frame, SteelPeak, ctx.Target, ctx.WithinMeleeRange))
            return IntentBuild.Ogcd(SteelPeak.Key, target: ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    // 5. 疾风极意（卡 CD 释放；若红莲极意在 6s 内就绪且有余裕则对齐红莲）
    private static ResolverResult OgcdRiddleOfWind(in MonkOgcdContext ctx)
    {
        if (!ctx.Frame.BurstDisabled
            && !ctx.HoldLongTrashBurst
            && ctx.HasUptime
            && ctx.OpenerSettled
            && !ctx.WaitRowForRof
            && ctx.FightRemainingMs > 6_000
            && ctx.DowntimeInMs > 6_000
            && MonkPolicy.Ready(ctx.Frame, RiddleOfWind))
        {
            return MonkPolicy.SelfOgcd(RiddleOfWind);
        }

        return ResolverResult.NoDecision;
    }

    // 6. 震脚（红莲极意期间优先开启，或防 2/2 充能溢出，或终战倾泻）
    private static ResolverResult OgcdPerfectBalance(in MonkOgcdContext ctx)
    {
        var gauge = ctx.Gauge;
        var pbState = FrameQuery.Action(ctx.Frame, PerfectBalance.Key);
        var hasThreeBeast = MonkPolicy.CountBeastChakras(in gauge) >= BeastChakraCount;
        var hasFormless = MonkPolicy.HasStatus(ctx.Frame, FormlessFistStatus);
        var urgentRofFinish = ctx.RofActive && MonkPolicy.Remaining(ctx.Frame, RiddleOfFireStatus) <= 4 * ctx.GcdMs;
        if (!ctx.HasUptime
            || ctx.Level < PerfectBalanceLevel
            || MonkPolicy.ReadPerfectBalanceStacks(ctx.Frame) != 0
            || hasThreeBeast
            || gauge.BlitzRemainingMs > 0
            || MonkPolicy.IsPerfectBalanceRecentlyUsed(ctx.Frame)
            || (hasFormless && !urgentRofFinish)
            || !MonkPolicy.Ready(ctx.Frame, PerfectBalance))
        {
            return ResolverResult.NoDecision;
        }

        var pbOvercapSoon = MonkPolicy.NearChargeCap(pbState, 3 * ctx.GcdMs)
            && (ctx.Frame.BurstDisabled || ctx.Level < RiddleOfFireLevel || ctx.RofCd > 10_000);
        var pbInBurst = !ctx.Frame.BurstDisabled && (ctx.RofActive || ctx.Level < RiddleOfFireLevel);
        var pbAllowedInTrash = !ctx.BossNearlyDead
            && (!ctx.TrashSave
                || (!ctx.Pack.IsDyingPack()
                    && ((pbState?.MaximumCharges ?? 1) < 2 || MonkPolicy.NearChargeCap(pbState, 3 * ctx.GcdMs))));
        if (pbAllowedInTrash && (pbInBurst || pbOvercapSoon || (ctx.FightEnding && ctx.FightRemainingMs >= 3 * ctx.GcdMs)))
            return MonkPolicy.SelfOgcd(PerfectBalance);

        return ResolverResult.NoDecision;
    }

    // 7. 可选自动真北（目标非全向且下一发真实 GCD 需要背/侧身位）
    private static ResolverResult OgcdTrueNorth(in MonkOgcdContext ctx)
    {
        if (SettingQuery.ReadBoolOrDefault(ctx.Context, MonkSettings.AutoTrueNorth, false)
            && ctx.MeleeReachable
            && ctx.Target is not { IsOmnidirectional: true }
            && ctx.Level >= TrueNorthLevel
            && !MonkPolicy.HasStatus(ctx.Frame, TrueNorthStatus)
            && ctx.Frame.ExecutionWindow.RemainingWeaveCapacity >= 1
            && MonkPolicy.Ready(ctx.Frame, TrueNorth)
            && ctx.Policy.PickGcd(ctx.Frame, ctx.Context, forecast: true, out _) is { Outcome: ResolverOutcome.Execute, Intent.Kind: ActionKind.Gcd } nextGcd
            && FrameQuery.Action(ctx.Frame, nextGcd.Intent.ActionKey)?.ResolvedId is { } nextGcdId
            && JobActionPositional.Of(nextGcdId) is JobActionPositional.Rear or JobActionPositional.Flank)
        {
            return MonkPolicy.SelfOgcd(TrueNorth);
        }

        return ResolverResult.NoDecision;
    }
}
