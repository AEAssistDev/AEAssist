using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Beastmaster;
using AEAssist4.Jobs.BlackMage;
using AEAssist4.Jobs.BlueMage;
using AEAssist4.Jobs.Ninja;
using AEAssist4.Jobs.Pictomancer;
using AEAssist4.Jobs.Samurai;
using AEAssist4.Jobs.Viper;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>专项回归测试：覆盖减伤状态保护、绘灵脱战/停机画布、黑魔HoldCasts不耗瞬发与近战身位事实对齐。</summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class AuditRemediationRegressionTests
{
    private const ulong PlayerId = 1;
    private const ulong EnemyId = 7;

    /// <summary>忍者自身持有残影时，面对可读条敌方团伤仍应返回牵制。</summary>
    [Fact]
    public void NinjaMitigation_ReturnsFeintWhenShadeShiftIsActive()
    {
        var frozen = LoadFrozenRotation("NinjaAI", "NinjaAI.dll", out _);
        var gauge = new JobGaugePayload(JobGaugeKind.Ninja, 1, null) { Ninja = new NinjaGauge(0, 0) };
        var frame = BuildFrame(
            frozen.ActionCatalog,
            JobId.Ninja,
            JobRole.MeleeDps,
            100,
            gauge,
            inCombat: true,
            canSubmitGcd: false,
            canSubmitOgcd: true,
            statuses: [new StatusSnapshot(PlayerId, NinjaJobFacts.ShadeShiftStatus, PlayerId, 18_000, 1)]);

        var request = new MitigationRequest(EnemyId, 1001u, frame.Header.SampledAtMs + 3_000);
        var action = Assert.IsType<MitigationAction>(frozen.Mitigation!(frame, new ResolverContext(1, default), request));
        Assert.Equal(NinjaActions.Feint.Key, action.ActionKey);
        Assert.Equal(ActionTarget.ForObjectId(EnemyId), action.Target);
    }

    /// <summary>青魔法师同帧先收AoE减伤后收未命中TankBuster返回null，不应擦除后续GCD哥布防御所需状态。</summary>
    [Fact]
    public void BlueMageMitigation_SameFrameMissedTankBusterPreservesAoeImpactForGobskin()
    {
        var frozen = LoadFrozenRotation("BlueMageAI", "BlueMageAI.dll", out var factStore);
        var lifecycleCtx = new LifecycleContext(1, default, named: factStore);
        var resolverCtx = new ResolverContext(1, default, named: factStore);
        var gauge = new JobGaugePayload(JobGaugeKind.BlueMage, 1, null);

        var frameT1 = BuildFrame(
            frozen.ActionCatalog,
            JobId.BlueMage,
            JobRole.MagicDps,
            80,
            gauge,
            inCombat: true,
            nowMs: 5_000,
            canSubmitGcd: false,
            canSubmitOgcd: true,
            gcdRemainingMs: 1_500,
            actionOverride: state =>
                state.ActionKey == BlueMageActions.Addle.Key || state.ActionKey == BlueMageActions.Swiftcast.Key
                    ? OnCooldown(state, 45_000)
                    : state.ActionKey == BlueMageActions.Gobskin.Key
                        ? state with { CastTimeMs = 2_000 }
                        : state);

        frozen.Enter?.Invoke(lifecycleCtx);
        frozen.Update?.Invoke(frameT1, lifecycleCtx);

        // 先收到可触发记录 _impactAtMs 的团伤回调（昏乱在冷却中，走哥布防御前瞻路径）。
        var aoeRequest = new MitigationRequest(EnemyId, 1001u, 8_500);
        Assert.Null(frozen.Mitigation!(frameT1, resolverCtx, aoeRequest));

        // 同帧紧接着收到未命中的死刑回调并返回 null，不应清空同帧已记录的 _impactAtMs。
        var tbRequest = new MitigationRequest(EnemyId, 1002u, 8_500) { MarkerKind = DamageMarkerKind.TankBuster };
        Assert.Null(frozen.Mitigation!(frameT1, resolverCtx, tbRequest));

        // 下一帧 GCD 就绪且尚未命中，ShouldUseGobskin 应能读到保留的状态并打出哥布防御。
        var frameT2 = BuildFrame(
            frozen.ActionCatalog,
            JobId.BlueMage,
            JobRole.MagicDps,
            80,
            gauge,
            inCombat: true,
            nowMs: 5_500,
            canSubmitGcd: true,
            canSubmitOgcd: false,
            gcdRemainingMs: 0,
            actionOverride: state =>
                state.ActionKey == BlueMageActions.Gobskin.Key
                    ? state with { CastTimeMs = 2_000 }
                    : state);

        frozen.Update?.Invoke(frameT2, lifecycleCtx);
        var gcd = InvokeLane(frozen, ResolverLane.Gcd, frameT2, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, gcd.Outcome);
        Assert.Equal(BlueMageActions.Gobskin.Key, gcd.Intent.ActionKey);
    }

    /// <summary>驯兽师同帧先收AoE减伤后收未命中TankBuster返回null，不应擦除后续GCD魔兽技所需状态。</summary>
    [Fact]
    public void BeastmasterDefense_SameFrameMissedTankBusterPreservesAoeImpactForBeastTech()
    {
        var frozen = LoadFrozenRotation("BeastmasterAI", "BeastmasterAI.dll", out var factStore);
        var lifecycleCtx = new LifecycleContext(1, default, named: factStore);
        var resolverCtx = new ResolverContext(1, default, named: factStore);
        var gauge = new JobGaugePayload(JobGaugeKind.Beastmaster, 1, null)
        {
            Beastmaster = new BeastmasterGauge(0, 0, 0, 1, 0, BeastmasterAffinity.None, 0, 0, 0)
        };
        StatusSnapshot[] statuses = [new StatusSnapshot(PlayerId, BeastmasterJobFacts.InstinctBeastStatus, PlayerId, 20_000, 1)];

        var frameT1 = BuildFrame(
            frozen.ActionCatalog,
            JobId.Beastmaster,
            JobRole.MeleeDps,
            50,
            gauge,
            inCombat: true,
            nowMs: 5_000,
            canSubmitGcd: false,
            canSubmitOgcd: true,
            gcdRemainingMs: 1_500,
            statuses: statuses,
            actionOverride: state =>
                state.ActionKey == BeastmasterActions.Borrow.Key
                    ? OnCooldown(state, 30_000)
                    : state);

        frozen.Enter?.Invoke(lifecycleCtx);
        frozen.Update?.Invoke(frameT1, lifecycleCtx);

        // 先收到命中的团伤回调记录 _impactAtMs。
        var aoeRequest = new MitigationRequest(EnemyId, 1001u, 8_500);
        Assert.Null(frozen.Mitigation!(frameT1, resolverCtx, aoeRequest));

        // 同帧紧接着收到未命中的死刑回调并返回 null。
        var tbRequest = new MitigationRequest(EnemyId, 1002u, 5_300) { MarkerKind = DamageMarkerKind.TankBuster };
        Assert.Null(frozen.Mitigation!(frameT1, resolverCtx, tbRequest));

        // 下一帧 GCD 就绪时仍能触发防御本能魔兽技。
        var frameT2 = BuildFrame(
            frozen.ActionCatalog,
            JobId.Beastmaster,
            JobRole.MeleeDps,
            50,
            gauge,
            inCombat: true,
            nowMs: 5_500,
            canSubmitGcd: true,
            canSubmitOgcd: false,
            gcdRemainingMs: 0,
            statuses: statuses);

        frozen.Update?.Invoke(frameT2, lifecycleCtx);
        var gcd = InvokeLane(frozen, ResolverLane.Gcd, frameT2, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, gcd.Outcome);
        Assert.Equal(BeastmasterActions.BeastTech.Key, gcd.Intent.ActionKey);
    }

    /// <summary>绘灵法师开启AoeDisabled时，战前Pull与战中停机仍可正常预绘生物与武器画布。</summary>
    [Fact]
    public void PictomancerPolicy_AllowsCreatureAndWeaponCanvasesWhenAoeDisabled()
    {
        var frozen = LoadFrozenRotation("PictomancerAI", "PictomancerAI.dll", out var factStore);
        var lifecycleCtx = new LifecycleContext(1, default, named: factStore);
        var resolverCtx = new ResolverContext(1, default, named: factStore);
        frozen.Enter?.Invoke(lifecycleCtx);

        var emptyGauge = new JobGaugePayload(JobGaugeKind.Pictomancer, 1, null)
        {
            Pictomancer = new PictomancerGauge(0, 0, PictomancerCanvasFlags.None, PictomancerCreatureFlags.None)
        };
        var creaturePaintedGauge = new JobGaugePayload(JobGaugeKind.Pictomancer, 1, null)
        {
            Pictomancer = new PictomancerGauge(0, 0, PictomancerCanvasFlags.Pom | PictomancerCanvasFlags.Landscape, PictomancerCreatureFlags.None)
        };

        // 战前 Pull 阶段：AoeDisabled = true 时仍可画生物与武器画布。
        var precombatCreature = BuildFrame(
            frozen.ActionCatalog,
            JobId.Pictomancer,
            JobRole.MagicDps,
            100,
            emptyGauge,
            inCombat: false,
            canSubmitGcd: true,
            canSubmitOgcd: false,
            aoeDisabled: true,
            targetInCombat: false);
        frozen.Update?.Invoke(precombatCreature, lifecycleCtx);
        var preCreatureResult = InvokeLane(frozen, ResolverLane.Pull, precombatCreature, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, preCreatureResult.Outcome);
        Assert.Equal(PictomancerActions.PomMotif.Key, preCreatureResult.Intent.ActionKey);

        var precombatWeapon = BuildFrame(
            frozen.ActionCatalog,
            JobId.Pictomancer,
            JobRole.MagicDps,
            100,
            creaturePaintedGauge,
            inCombat: false,
            canSubmitGcd: true,
            canSubmitOgcd: false,
            aoeDisabled: true,
            targetInCombat: false);
        frozen.Update?.Invoke(precombatWeapon, lifecycleCtx);
        var preWeaponResult = InvokeLane(frozen, ResolverLane.Pull, precombatWeapon, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, preWeaponResult.Outcome);
        Assert.Equal(PictomancerActions.HammerMotif.Key, preWeaponResult.Intent.ActionKey);

        // 战中停机（无有效可攻击目标）：AoeDisabled = true 时仍可画生物与武器画布。
        var downtimeCreatureGauge = new JobGaugePayload(JobGaugeKind.Pictomancer, 1, null)
        {
            Pictomancer = new PictomancerGauge(0, 0, PictomancerCanvasFlags.Landscape, PictomancerCreatureFlags.None)
        };
        var downtimeCreature = BuildFrame(
            frozen.ActionCatalog,
            JobId.Pictomancer,
            JobRole.MagicDps,
            100,
            downtimeCreatureGauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: false,
            aoeDisabled: true,
            includeEnemy: false);
        frozen.Update?.Invoke(downtimeCreature, lifecycleCtx);
        var dtCreatureResult = InvokeLane(frozen, ResolverLane.Gcd, downtimeCreature, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, dtCreatureResult.Outcome);
        Assert.Equal(PictomancerActions.PomMotif.Key, dtCreatureResult.Intent.ActionKey);

        var downtimeWeapon = BuildFrame(
            frozen.ActionCatalog,
            JobId.Pictomancer,
            JobRole.MagicDps,
            100,
            creaturePaintedGauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: false,
            aoeDisabled: true,
            includeEnemy: false);
        frozen.Update?.Invoke(downtimeWeapon, lifecycleCtx);
        var dtWeaponResult = InvokeLane(frozen, ResolverLane.Gcd, downtimeWeapon, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, dtWeaponResult.Outcome);
        Assert.Equal(PictomancerActions.HammerMotif.Key, dtWeaponResult.Intent.ActionKey);
    }

    /// <summary>黑魔在HoldCasts=true且静止但持有通晓瞬发资源时，GCD应打异言且oGCD不消耗三连咏唱与即刻咏唱。</summary>
    [Fact]
    public void BlackMagePolicy_HoldCastsStationaryWithInstantSpendsPolyglotWithoutWastingTriplecastOrSwiftcast()
    {
        var frozen = LoadFrozenRotation("BlackMageAI", "BlackMageAI.dll", out var factStore);
        var lifecycleCtx = new LifecycleContext(1, default, named: factStore);
        var resolverCtx = new ResolverContext(1, default, named: factStore);
        frozen.Enter?.Invoke(lifecycleCtx);

        var gauge = new JobGaugePayload(JobGaugeKind.BlackMage, 1, null)
        {
            BlackMage = new BlackMageGauge(1, 0, 3, 1, 0, 12_000, false, false, true, true)
        };

        var frame = BuildFrame(
            frozen.ActionCatalog,
            JobId.BlackMage,
            JobRole.MagicDps,
            100,
            gauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: true,
            moving: false,
            holdCasts: true,
            statuses: [new StatusSnapshot(EnemyId, BlackMageJobFacts.HighThunderStatus, PlayerId, 20_000, 1)],
            actionOverride: state =>
            {
                if (state.ActionKey == BlackMageActions.LeyLines.Key
                    || state.ActionKey == BlackMageActions.Amplifier.Key
                    || state.ActionKey == BlackMageActions.Manafont.Key)
                    return OnCooldown(state, 40_000);
                if (state.ActionKey == BlackMageActions.Xenoglossy.Key
                    || state.ActionKey == BlackMageActions.Triplecast.Key
                    || state.ActionKey == BlackMageActions.Swiftcast.Key
                    || state.ActionKey == BlackMageActions.Transpose.Key)
                    return state with { CastTimeMs = 0 };
                return state with { CastTimeMs = 2_500 };
            });

        frozen.Update?.Invoke(frame, lifecycleCtx);
        var gcd = InvokeLane(frozen, ResolverLane.Gcd, frame, resolverCtx);
        var ogcd = InvokeLane(frozen, ResolverLane.Ogcd, frame, resolverCtx);

        Assert.Equal(ResolverOutcome.Execute, gcd.Outcome);
        Assert.Equal(BlackMageActions.Xenoglossy.Key, gcd.Intent.ActionKey);
        if (ogcd.Outcome == ResolverOutcome.Execute)
        {
            Assert.NotEqual(BlackMageActions.Triplecast.Key, ogcd.Intent.ActionKey);
            Assert.NotEqual(BlackMageActions.Swiftcast.Key, ogcd.Intent.ActionKey);
        }
    }

    /// <summary>忍者风缠1-2层非爆发期打强甲破点突时，melee.desired_positional应与GCD身位一致并在全向目标时归零且抑制自动真北。</summary>
    [Fact]
    public void NinjaPositionalFact_AlignsWithArmorCrushAndSuppressesAutoTrueNorthWhenOmnidirectional()
    {
        var frozen = LoadFrozenRotation("NinjaAI", "NinjaAI.dll", out var factStore);
        var lifecycleCtx = new LifecycleContext(1, default, named: factStore);
        var resolverCtx = new ResolverContext(1, default, named: factStore);
        frozen.Enter?.Invoke(lifecycleCtx);

        var gauge = new JobGaugePayload(JobGaugeKind.Ninja, 1, null) { Ninja = new NinjaGauge(20, 1) };
        var combo = new ComboSnapshot(NinjaActions.GustSlash.CanonicalId, 20_000);

        ActionStateSnapshot OverrideNinjaActions(ActionStateSnapshot state)
        {
            if (state.ActionKey == NinjaActions.TrueNorth.Key)
                return state with { CurrentCharges = 1, MaximumCharges = 2, NextChargeRemainingMs = 2_000 };
            if (state.ActionKey == NinjaActions.Ten.Key
                || state.ActionKey == NinjaActions.Mug.Key
                || state.ActionKey == NinjaActions.TrickAttack.Key
                || state.ActionKey == NinjaActions.Kassatsu.Key
                || state.ActionKey == NinjaActions.TenChiJin.Key
                || state.ActionKey == NinjaActions.Bunshin.Key
                || state.ActionKey == NinjaActions.Assassinate.Key
                || state.ActionKey == NinjaActions.Meisui.Key)
                return OnCooldown(state, 40_000);
            return state;
        }

        var directional = BuildFrame(
            frozen.ActionCatalog,
            JobId.Ninja,
            JobRole.MeleeDps,
            100,
            gauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: true,
            combo: combo,
            isOmnidirectionalTarget: false,
            actionOverride: OverrideNinjaActions);

        frozen.Update?.Invoke(directional, lifecycleCtx);
        Assert.True(factStore.TryGetFact("melee.desired_positional", out var directionalFact));
        var gcd = InvokeLane(frozen, ResolverLane.Gcd, directional, resolverCtx);
        var ogcdDirectional = InvokeLane(frozen, ResolverLane.Ogcd, directional, resolverCtx);

        Assert.Equal(ResolverOutcome.Execute, gcd.Outcome);
        Assert.Equal(NinjaActions.ArmorCrush.Key, gcd.Intent.ActionKey);
        Assert.Equal(JobActionPositional.Flank, directionalFact.Int64);
        Assert.Equal(JobActionPositional.Of(NinjaActions.ArmorCrush.CanonicalId), directionalFact.Int64);
        Assert.Equal(ResolverOutcome.Execute, ogcdDirectional.Outcome);
        Assert.Equal(NinjaActions.TrueNorth.Key, ogcdDirectional.Intent.ActionKey);

        var omnidirectional = BuildFrame(
            frozen.ActionCatalog,
            JobId.Ninja,
            JobRole.MeleeDps,
            100,
            gauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: true,
            combo: combo,
            isOmnidirectionalTarget: true,
            actionOverride: OverrideNinjaActions);

        frozen.Update?.Invoke(omnidirectional, lifecycleCtx);
        Assert.True(factStore.TryGetFact("melee.desired_positional", out var omniFact));
        var ogcdOmni = InvokeLane(frozen, ResolverLane.Ogcd, omnidirectional, resolverCtx);

        Assert.Equal(JobActionPositional.None, omniFact.Int64);
        if (ogcdOmni.Outcome == ResolverOutcome.Execute)
            Assert.NotEqual(NinjaActions.TrueNorth.Key, ogcdOmni.Intent.ActionKey);
    }

    /// <summary>武士明镜止水下风月大于风花先打花车时，melee.desired_positional应与GCD身位一致并在全向目标时归零且抑制自动真北。</summary>
    [Fact]
    public void SamuraiPositionalFact_AlignsWithKashaUnderMeikyoAndSuppressesAutoTrueNorthWhenOmnidirectional()
    {
        var frozen = LoadFrozenRotation("SamuraiAI", "SamuraiAI.dll", out var factStore);
        var lifecycleCtx = new LifecycleContext(1, default, named: factStore);
        var resolverCtx = new ResolverContext(1, default, named: factStore);
        frozen.Enter?.Invoke(lifecycleCtx);

        var gauge = new JobGaugePayload(JobGaugeKind.Samurai, 1, null)
        {
            Samurai = new SamuraiGauge(0, 0, SamuraiSen.None, SamuraiKaeshi.None)
        };
        StatusSnapshot[] statuses =
        [
            new StatusSnapshot(PlayerId, SamuraiJobFacts.MeikyoShisuiStatus, PlayerId, 12_000, 3),
            new StatusSnapshot(PlayerId, SamuraiJobFacts.FugetsuStatus, PlayerId, 25_000, 1),
            new StatusSnapshot(PlayerId, SamuraiJobFacts.FukaStatus, PlayerId, 10_000, 1)
        ];

        ActionStateSnapshot OverrideSamuraiActions(ActionStateSnapshot state)
        {
            if (state.ActionKey == SamuraiActions.TrueNorth.Key)
                return state with { CurrentCharges = 1, MaximumCharges = 2, NextChargeRemainingMs = 2_000 };
            if (state.ActionKey == SamuraiActions.Ikishoten.Key
                || state.ActionKey == SamuraiActions.MeikyoShisui.Key
                || state.ActionKey == SamuraiActions.Senei.Key
                || state.ActionKey == SamuraiActions.Shoha.Key)
                return OnCooldown(state, 40_000);
            return state;
        }

        var directional = BuildFrame(
            frozen.ActionCatalog,
            JobId.Samurai,
            JobRole.MeleeDps,
            100,
            gauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: true,
            statuses: statuses,
            isOmnidirectionalTarget: false,
            actionOverride: OverrideSamuraiActions);

        frozen.Update?.Invoke(directional, lifecycleCtx);
        Assert.True(factStore.TryGetFact("melee.desired_positional", out var directionalFact));
        var gcd = InvokeLane(frozen, ResolverLane.Gcd, directional, resolverCtx);
        var ogcdDirectional = InvokeLane(frozen, ResolverLane.Ogcd, directional, resolverCtx);

        Assert.Equal(ResolverOutcome.Execute, gcd.Outcome);
        Assert.Equal(SamuraiActions.Kasha.Key, gcd.Intent.ActionKey);
        Assert.Equal(JobActionPositional.Flank, directionalFact.Int64);
        Assert.Equal(JobActionPositional.Of(SamuraiActions.Kasha.CanonicalId), directionalFact.Int64);
        Assert.Equal(ResolverOutcome.Execute, ogcdDirectional.Outcome);
        Assert.Equal(SamuraiActions.TrueNorth.Key, ogcdDirectional.Intent.ActionKey);

        var omnidirectional = BuildFrame(
            frozen.ActionCatalog,
            JobId.Samurai,
            JobRole.MeleeDps,
            100,
            gauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: true,
            statuses: statuses,
            isOmnidirectionalTarget: true,
            actionOverride: OverrideSamuraiActions);

        frozen.Update?.Invoke(omnidirectional, lifecycleCtx);
        Assert.True(factStore.TryGetFact("melee.desired_positional", out var omniFact));
        var ogcdOmni = InvokeLane(frozen, ResolverLane.Ogcd, omnidirectional, resolverCtx);

        Assert.Equal(JobActionPositional.None, omniFact.Int64);
        if (ogcdOmni.Outcome == ResolverOutcome.Execute)
            Assert.NotEqual(SamuraiActions.TrueNorth.Key, ogcdOmni.Intent.ActionKey);
    }

    /// <summary>蝰蛇剑士Dreadwinder双0Buff优先打背SwiftskinsCoil时，melee.desired_positional应与GCD身位一致并在全向目标时归零。</summary>
    [Fact]
    public void ViperPositionalFact_AlignsWithSwiftskinsCoilAndClearsWhenOmnidirectional()
    {
        var frozen = LoadFrozenRotation("ViperAI", "ViperAI.dll", out var factStore);
        var lifecycleCtx = new LifecycleContext(1, default, named: factStore);
        var resolverCtx = new ResolverContext(1, default, named: factStore);
        frozen.Enter?.Invoke(lifecycleCtx);

        var gauge = new JobGaugePayload(JobGaugeKind.Viper, 1, null)
        {
            Viper = new ViperGauge(0, 0, 0, ViperDreadCombo.Dreadwinder, ViperSerpentCombo.None)
        };

        ActionStateSnapshot OverrideViperActions(ActionStateSnapshot state)
        {
            if (state.ActionKey == ViperActions.SerpentsIre.Key
                || state.ActionKey == ViperActions.TwinfangBite.Key
                || state.ActionKey == ViperActions.TwinbloodBite.Key)
                return OnCooldown(state, 40_000);
            return state;
        }

        var directional = BuildFrame(
            frozen.ActionCatalog,
            JobId.Viper,
            JobRole.MeleeDps,
            100,
            gauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: true,
            isOmnidirectionalTarget: false,
            actionOverride: OverrideViperActions);

        frozen.Update?.Invoke(directional, lifecycleCtx);
        Assert.True(factStore.TryGetFact("melee.desired_positional", out var directionalFact));
        var gcd = InvokeLane(frozen, ResolverLane.Gcd, directional, resolverCtx);

        Assert.Equal(ResolverOutcome.Execute, gcd.Outcome);
        Assert.Equal(ViperActions.SwiftskinsCoil.Key, gcd.Intent.ActionKey);
        Assert.Equal(JobActionPositional.Rear, directionalFact.Int64);
        Assert.Equal(JobActionPositional.Of(ViperActions.SwiftskinsCoil.CanonicalId), directionalFact.Int64);

        var omnidirectional = BuildFrame(
            frozen.ActionCatalog,
            JobId.Viper,
            JobRole.MeleeDps,
            100,
            gauge,
            inCombat: true,
            canSubmitGcd: true,
            canSubmitOgcd: true,
            isOmnidirectionalTarget: true,
            actionOverride: OverrideViperActions);

        frozen.Update?.Invoke(omnidirectional, lifecycleCtx);
        Assert.True(factStore.TryGetFact("melee.desired_positional", out var omniFact));
        Assert.Equal(JobActionPositional.None, omniFact.Int64);
    }

    private static ResolverResult InvokeLane(FrozenRotation frozen, ResolverLane lane, ICombatFrame frame, IResolverContext context)
    {
        var key = frozen.Resolvers.First(r => r.Lane == lane).Key;
        return frozen.ResolverHandlers[key](frame, context);
    }

    private static FrozenRotation LoadFrozenRotation(string folder, string dllName, out RotationFactStore factStore)
    {
        var dir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", folder);
        var assemblyPath = Path.Combine(dir, dllName);
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes().Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations());
        var frozen = package.CreateRotation(info.RotationId).Freeze();
        factStore = new RotationFactStore(frozen.Facts, new TimelineInterpreter());
        return frozen;
    }

    private static ActionStateSnapshot OnCooldown(ActionStateSnapshot state, long cooldownRemainingMs) =>
        state with
        {
            IsUsable = false,
            IsOffCooldown = false,
            CooldownRemainingMs = cooldownRemainingMs,
            CurrentCharges = 0,
            NextChargeRemainingMs = cooldownRemainingMs
        };

    private static CombatFrame BuildFrame(
        ActionCatalog catalog,
        JobId jobId,
        JobRole role,
        byte level,
        JobGaugePayload gauge,
        bool inCombat,
        long nowMs = 5_000,
        bool canSubmitGcd = true,
        bool canSubmitOgcd = true,
        long gcdRemainingMs = 0,
        bool moving = false,
        bool holdCasts = false,
        bool aoeDisabled = false,
        bool targetInCombat = true,
        bool includeEnemy = true,
        bool isOmnidirectionalTarget = false,
        ComboSnapshot? combo = null,
        StatusSnapshot[]? statuses = null,
        Func<ActionStateSnapshot, ActionStateSnapshot>? actionOverride = null)
    {
        var harness = new HeadlessCombatHarness { NowMs = nowMs };
        harness.Player = new PlayerSnapshot(
            ObjectId: PlayerId,
            JobId: jobId,
            Level: level,
            PositionYalms: Vector3.Zero,
            FacingRadians: 0f,
            CurrentHp: 100_000,
            MaxHp: 100_000,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            IsMoving: moving,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsDead: false,
            InCombat: inCombat,
            CurrentTargetObjectId: includeEnemy ? EnemyId : null)
        {
            HitboxRadiusYalms = 0.5f,
            Role = role,
            Combo = combo
        };
        harness.CurrentTarget = includeEnemy ? new CurrentTargetSnapshot(EnemyId) : default;
        harness.Gauge = gauge;
        harness.Encounter = new EncounterSnapshot(inCombat, inCombat ? nowMs : null, null, 1, 1, DutyState.InProgress, 1, false, true, false, level);

        harness.Entities.Clear();
        harness.Entities.Add(new EntitySnapshot(
            ObjectId: PlayerId,
            DataId: 1,
            Category: CombatEntityCategory.Friendly,
            PositionYalms: Vector3.Zero,
            HitboxRadiusYalms: 0.5f,
            FacingRadians: 0f,
            IsMoving: moving,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsTargetable: true,
            IsHostile: false,
            IsDead: false,
            InCombat: inCombat,
            CurrentHp: 100_000,
            MaxHp: 100_000,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            CurrentTargetObjectId: includeEnemy ? EnemyId : null));

        if (includeEnemy)
        {
            harness.Entities.Add(new EntitySnapshot(
                ObjectId: EnemyId,
                DataId: 101,
                Category: CombatEntityCategory.Hostile,
                PositionYalms: new Vector3(2f, 0f, 0f),
                HitboxRadiusYalms: 0.5f,
                FacingRadians: 0f,
                IsMoving: false,
                IsCasting: false,
                CastActionId: null,
                CastRemainingMs: null,
                IsTargetable: true,
                IsHostile: true,
                IsDead: false,
                InCombat: targetInCombat,
                CurrentHp: 1_000_000,
                MaxHp: 1_000_000,
                CurrentMp: 0,
                MaxMp: 0,
                CurrentTargetObjectId: PlayerId)
            {
                IsBoss = true,
                IsOmnidirectional = isOmnidirectionalTarget
            });
        }

        harness.Party.Clear();
        harness.Party.Add(new PartyMemberSnapshot(1, PlayerId, jobId, level, 100_000, 100_000, 10_000, 10_000, false)
        {
            IsTargetable = true,
            HitboxRadiusYalms = 0.5f,
            PositionYalms = Vector3.Zero,
            Role = role
        });

        harness.Statuses.Clear();
        if (statuses is { Length: > 0 })
            harness.Statuses.AddRange(statuses);

        harness.ConfigureActions(catalog.Entries.Select(static e =>
            new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

        CombatFrame captured = default;
        Assert.True(harness.Publish(frame => captured = frame));

        if (actionOverride is not null)
        {
            var overridden = captured.ActionStates.ToArray();
            for (var index = 0; index < overridden.Length; index++)
                overridden[index] = actionOverride(overridden[index]);
            captured = captured with { ActionStates = overridden };
        }

        return captured with
        {
            AoeDisabled = aoeDisabled,
            HoldCasts = holdCasts,
            AutoMitigationEnabled = true,
            ExecutionWindow = new ExecutionWindow(
                GcdCycle: 1,
                GcdDurationMs: 2_500,
                GcdRemainingMs: gcdRemainingMs,
                GcdQueueOpenMs: 500,
                AnimationLockRemainingMs: 0,
                EstimatedLatencyMs: 50,
                SafetyMarginMs: 100,
                WeaveLockBudgetMs: 600,
                WeavesThatFit: canSubmitOgcd ? 2 : 0,
                AllowedWeaves: canSubmitOgcd ? 2 : 0,
                ConfirmedWeaveCount: 0,
                SubmittedWeaveReservations: 0,
                SubmittedReservations: 0,
                RemainingWeaveCapacity: canSubmitOgcd ? 2 : 0,
                CanSubmitGcd: canSubmitGcd,
                OgcdQueueOpen: canSubmitOgcd,
                CanSubmitOgcd: canSubmitOgcd,
                SecondHalfOpen: false,
                ClosedForCycle: false)
        };
    }
}
