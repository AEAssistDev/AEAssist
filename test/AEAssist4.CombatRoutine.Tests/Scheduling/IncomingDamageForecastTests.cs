using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 验证宿主伤害基线还原、当前减伤/护盾折算与致死判定。
public sealed class IncomingDamageForecastTests
{
    private const ulong PlayerId = 1;
    private const ulong SourceId = 20;

    [Fact]
    public void BaselineNormalizesObservedMitigationAndForecastAppliesCurrentMitigationAndShield()
    {
        var effects = new FakeEnemyActionEffects();
        using var tracker = new IncomingDamageForecastTracker(effects);
        tracker.Observe(Frame(1_000, hp: 6_000, maxHp: 10_000));
        Assert.True(effects.DamageSamplingActive);

        // 观测时铁壁（1191）减伤 20%：还原基准 8000 / 0.8 = 10000。
        effects.EnqueueDamage(SourceId, 100, new EnemyActionDamageHit(PlayerId, 8_000, false, false, false));
        tracker.Observe(Frame(1_100, hp: 6_000, maxHp: 10_000,
            statuses: [new StatusSnapshot(PlayerId, 1191, PlayerId, 20_000, 1)]));

        var request = new MitigationRequest(SourceId, 100, 4_000) { DamageType = TimelineDamageType.Physical };
        var forecast = tracker.Predict(Frame(1_100, hp: 6_000, maxHp: 10_000), request);
        Assert.NotNull(forecast);
        Assert.Equal(10_000u, forecast!.Value.BaselineDamage);
        Assert.Equal(10_000u, forecast.Value.PredictedDamage);
        Assert.Equal(6_000u, forecast.Value.EffectiveHp);
        Assert.Equal(1, forecast.Value.Samples);
        Assert.True(forecast.Value.Lethal);

        // 40% 盾（+4000）与 10000 持平，含 5% 浮动余量仍判死；50% 盾（+5000）判活。
        var shielded = tracker.Predict(Frame(1_100, hp: 6_000, maxHp: 10_000, shieldPercent: 40), request);
        Assert.True(shielded!.Value.Lethal);
        Assert.Equal(10_000u, shielded.Value.EffectiveHp);
        var safe = tracker.Predict(Frame(1_100, hp: 6_000, maxHp: 10_000, shieldPercent: 50), request);
        Assert.False(safe!.Value.Lethal);
        Assert.Equal(11_000u, safe.Value.EffectiveHp);
        Assert.Equal(110, FrameQuery.EffectiveHpPercent(Frame(1_100, hp: 6_000, maxHp: 10_000, shieldPercent: 50).Player));

        // 预测时铁壁覆盖命中：基准 10000 × 0.8 = 8000；HP 6000 + 20% 盾 = 8000，含余量判死。
        var mitStatuses = new[] { new StatusSnapshot(PlayerId, 1191, PlayerId, 20_000, 1) };
        var mitigated = tracker.Predict(Frame(1_100, hp: 6_000, maxHp: 10_000, shieldPercent: 20, statuses: mitStatuses), request);
        Assert.Equal(8_000u, mitigated!.Value.PredictedDamage);
        Assert.Equal(1f - 0.8f, mitigated.Value.MitigationPercent, 3);
        Assert.True(mitigated.Value.Lethal);
        var mitigatedSafe = tracker.Predict(Frame(1_100, hp: 6_000, maxHp: 10_000, shieldPercent: 30, statuses: mitStatuses), request);
        Assert.False(mitigatedSafe!.Value.Lethal);
    }

    [Fact]
    public void DamageTypeAndEnemyDamageDownStatusesAreApplied()
    {
        var effects = new FakeEnemyActionEffects();
        using var tracker = new IncomingDamageForecastTracker(effects);
        tracker.Observe(Frame(1_000, hp: 50_000, maxHp: 50_000));
        effects.EnqueueDamage(SourceId, 200, new EnemyActionDamageHit(PlayerId, 10_000, false, false, false));
        tracker.Observe(Frame(1_100, hp: 50_000, maxHp: 50_000));

        // 弃明投暗（746）：物理 10% / 魔法 20%；未知属性只吃全体减伤（此处无）。
        var statuses = new[] { new StatusSnapshot(PlayerId, 746, PlayerId, 20_000, 1) };
        var physical = tracker.Predict(Frame(1_100, hp: 10_000, maxHp: 50_000, statuses: statuses),
            new MitigationRequest(SourceId, 200, 5_000) { DamageType = TimelineDamageType.Physical });
        var magical = tracker.Predict(Frame(1_100, hp: 10_000, maxHp: 50_000, statuses: statuses),
            new MitigationRequest(SourceId, 200, 5_000) { DamageType = TimelineDamageType.Magical });
        var unknown = tracker.Predict(Frame(1_100, hp: 10_000, maxHp: 50_000, statuses: statuses),
            new MitigationRequest(SourceId, 200, 5_000));
        Assert.Equal(9_000u, physical!.Value.PredictedDamage);
        Assert.Equal(8_000u, magical!.Value.PredictedDamage);
        Assert.Equal(10_000u, unknown!.Value.PredictedDamage);

        // 雪仇（1193）落在施法者身上：全体伤害下降 10%。
        var debuffs = new[] { new StatusSnapshot(SourceId, 1193, PlayerId, 20_000, 1) };
        var reprisal = tracker.Predict(Frame(1_100, hp: 10_000, maxHp: 50_000, statuses: debuffs),
            new MitigationRequest(SourceId, 200, 5_000) { DamageType = TimelineDamageType.Physical });
        Assert.Equal(9_000u, reprisal!.Value.PredictedDamage);
    }

    [Fact]
    public void InvulnerabilityInvalidSamplesAndExpiredStatusesAreHandled()
    {
        var effects = new FakeEnemyActionEffects();
        using var tracker = new IncomingDamageForecastTracker(effects);
        tracker.Observe(Frame(1_000, hp: 10_000, maxHp: 10_000));

        // 被吸收/格挡/招架的命中不能作基线。
        effects.EnqueueDamage(SourceId, 300, new EnemyActionDamageHit(PlayerId, 0, true, false, false));
        effects.EnqueueDamage(SourceId, 301, new EnemyActionDamageHit(PlayerId, 7_000, false, true, false));
        effects.EnqueueDamage(SourceId, 302, new EnemyActionDamageHit(PlayerId, 7_000, false, false, true));
        tracker.Observe(Frame(1_100, hp: 10_000, maxHp: 10_000));
        var request = new MitigationRequest(SourceId, 300, 5_000) { DamageType = TimelineDamageType.Physical };
        Assert.Null(tracker.Predict(Frame(1_100, hp: 10_000, maxHp: 10_000), request));
        Assert.Null(tracker.Predict(Frame(1_100, hp: 10_000, maxHp: 10_000), request with { EnemyActionId = 301 }));

        // 无敌状态（神圣领域 82）覆盖命中时预计伤害为 0。
        effects.EnqueueDamage(SourceId, 300, new EnemyActionDamageHit(PlayerId, 10_000, false, false, false));
        tracker.Observe(Frame(1_200, hp: 10_000, maxHp: 10_000));
        var invuln = tracker.Predict(Frame(1_200, hp: 100, maxHp: 10_000,
            statuses: [new StatusSnapshot(PlayerId, 82, PlayerId, 20_000, 1)]), request);
        Assert.Equal(0u, invuln!.Value.PredictedDamage);
        Assert.Equal(1f, invuln.Value.MitigationPercent);
        Assert.False(invuln.Value.Lethal);

        // 减伤状态在命中前到期：不计入。
        var expired = tracker.Predict(Frame(1_200, hp: 10_000, maxHp: 10_000,
            statuses: [new StatusSnapshot(PlayerId, 1191, PlayerId, 500, 1)]), request);
        Assert.Equal(10_000u, expired!.Value.PredictedDamage);
    }

    [Fact]
    public void NonHostileSourceSamplesAreIgnored()
    {
        var effects = new FakeEnemyActionEffects();
        using var tracker = new IncomingDamageForecastTracker(effects);
        tracker.Observe(Frame(1_000, hp: 10_000, maxHp: 10_000));
        effects.EnqueueDamage(PlayerId, 400, new EnemyActionDamageHit(PlayerId, 10_000, false, false, false));
        tracker.Observe(Frame(1_100, hp: 10_000, maxHp: 10_000));
        var request = new MitigationRequest(PlayerId, 400, 5_000) { DamageType = TimelineDamageType.Physical };
        Assert.Null(tracker.Predict(Frame(1_100, hp: 10_000, maxHp: 10_000), request));
    }

    [Fact]
    public void BaselineAveragesSamplesAndResetsOnTerritoryOrSessionChange()
    {
        var effects = new FakeEnemyActionEffects();
        using var tracker = new IncomingDamageForecastTracker(effects);
        tracker.Observe(Frame(1_000, hp: 10_000, maxHp: 10_000));
        effects.EnqueueDamage(SourceId, 500, new EnemyActionDamageHit(PlayerId, 8_000, false, false, false));
        effects.EnqueueDamage(SourceId, 500, new EnemyActionDamageHit(PlayerId, 12_000, false, false, false));
        tracker.Observe(Frame(1_100, hp: 10_000, maxHp: 10_000));
        var request = new MitigationRequest(SourceId, 500, 5_000) { DamageType = TimelineDamageType.Physical };
        var forecast = tracker.Predict(Frame(1_100, hp: 10_000, maxHp: 10_000), request);
        Assert.Equal(10_000u, forecast!.Value.BaselineDamage);
        Assert.Equal(2, forecast.Value.Samples);

        // 切图清空基线。
        tracker.Observe(Frame(1_200, hp: 10_000, maxHp: 10_000) with { Header = new(1_200, 2, 1) });
        Assert.Null(tracker.Predict(Frame(1_200, hp: 10_000, maxHp: 10_000), request));

        // 新基线落地后切换运行时会话同样清空。
        effects.EnqueueDamage(SourceId, 500, new EnemyActionDamageHit(PlayerId, 9_000, false, false, false));
        tracker.Observe(Frame(1_300, hp: 10_000, maxHp: 10_000) with { Header = new(1_300, 2, 1) });
        Assert.NotNull(tracker.Predict(Frame(1_300, hp: 10_000, maxHp: 10_000), request));
        tracker.Observe(Frame(1_400, hp: 10_000, maxHp: 10_000) with { Header = new(1_400, 2, 2) });
        Assert.Null(tracker.Predict(Frame(1_400, hp: 10_000, maxHp: 10_000), request));
    }

    private static CombatFrame Frame(long now, uint hp, uint maxHp, uint? shieldPercent = null,
        StatusSnapshot[]? statuses = null, EntitySnapshot[]? entities = null) => new(
        new CombatFrameHeader(now, 1, 1),
        new PlayerSnapshot(
            ObjectId: PlayerId,
            JobId: JobId.DarkKnight,
            Level: 100,
            PositionYalms: Vector3.Zero,
            FacingRadians: 0f,
            CurrentHp: hp,
            MaxHp: maxHp,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            IsDead: false,
            InCombat: true,
            CurrentTargetObjectId: SourceId)
        {
            ShieldPercent = shieldPercent
        },
        new CurrentTargetSnapshot(SourceId),
        ReadOnlyMemory<PartyMemberSnapshot>.Empty,
        entities ?? [Hostile()],
        statuses ?? [],
        null,
        ReadOnlyMemory<ActionStateSnapshot>.Empty,
        new EncounterSnapshot(InCombat: true, CombatElapsedMs: now, CountdownRemainingMs: null, TerritoryId: 1,
            ContentId: 1, DutyState.InProgress, WeatherId: 0, IsPvp: false, IsHighEndDuty: true,
            IsLevelSynced: false, SyncedLevel: null),
        default,
        default,
        default,
        default,
        default);

    private static EntitySnapshot Hostile() => default(EntitySnapshot) with
    {
        ObjectId = SourceId,
        Category = CombatEntityCategory.Hostile,
        IsHostile = true,
        IsDead = false,
        InCombat = true
    };
}

// 伤害采样来源替身：队列由测试直接写入。
internal sealed class FakeEnemyActionEffects : IMemApiEnemyActionEffects
{
    private readonly Queue<EnemyActionEffect> _effects = new();
    private readonly Queue<EnemyActionDamage> _damage = new();

    public bool CaptureActive { get; set; }
    public bool DamageSamplingActive { get; set; }
    public string? Start() => null;
    public void Stop() { CaptureActive = false; _effects.Clear(); }
    public bool TryRead(out EnemyActionEffect effect) => _effects.TryDequeue(out effect);
    public string? StartDamageSampling() => null;
    public void StopDamageSampling() { DamageSamplingActive = false; _damage.Clear(); }
    public bool TryReadDamage(out EnemyActionDamage damage) => _damage.TryDequeue(out damage);

    public void EnqueueDamage(ulong source, uint action, params EnemyActionDamageHit[] hits) =>
        _damage.Enqueue(new EnemyActionDamage(source, action, 0, hits));
}
