using System.Linq;
using System.Numerics;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// P2 快照读取器（<see cref="LearnedLabelSnapshotReader"/>）的读数门禁：DoT 快照倍率、充能、禁区与目标派生量，
/// 以及"占位已消除"的可断言检查。手算例写在各用例注释中。
/// </summary>
public sealed class LearnedSnapshotReaderTests
{
    private const ulong TargetObjectId = 7;
    private const uint BuffActionId = 9_001;      // 测试用自施 buff 动作（不在 BardDefaults 中）
    private static readonly uint CausticBiteId = JobIds.Current.Actions.CausticBite;     // 烈毒咬
    private static readonly uint BloodletterId = JobIds.Current.Actions.Bloodletter;       // 放血
    private static readonly uint CausticStatusId = JobIds.Current.Statuses.CausticBite;   // 烈毒咬 DoT 状态
    private static readonly uint DamageBuffStatusId = JobIds.Current.Statuses.DamageBuff;
    private const long ContextDurationMs = 300_000;

    private static readonly LearnedLabelCutContext Context =
        new(new LearnedLabelWindow(0, 0, false), ContextDurationMs, 0);

    /// <summary>
    /// 手算：buff（2692，×1.1，持续 1000 ms）在 t=0 挂上；t=600 施放烈毒咬，快照锁 1.1；t=1000 buff 过期；
    /// t=5000 读：快照仍为 1.1，当前倍率为 1.0。DoT 跳在 3000 ms 处发生一次（600 之后第一个 3000 倍数），
    /// 所以 DoT 跳数 = 1，PotencyByStatus[1200] = 1 × 烈毒咬跳威力，与伤害日志中 DoT 事件之和一致。
    /// </summary>
    [Fact]
    public void DotSnapshotMultiplierIsLockedAtApplicationAndMatchesPotencyByStatus()
    {
        var world = NewWorld(BuffSpec(), BardSpec(CausticBiteId));
        world.DeclareDamageModifiers(new SimulatedDamageModifier(DamageBuffStatusId, SimulatedDamageSide.Player, 1.1f));

        Assert.True(world.TryUseAction(BuffActionId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        world.Advance(600);
        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        world.Advance(4_400);

        var snapshot = Read(world, 5_000);
        Assert.Equal(1.1d, snapshot.CausticBiteDot.SnapshotMultiplier, 5);
        Assert.Equal(1d, snapshot.CurrentMultiplier, 5);
        Assert.True(snapshot.CausticBiteDot.RemainingMs > 0);

        var dotEvents = world.DamageLog.Where(e => e.IsDot && e.SourceId == CausticStatusId).ToArray();
        Assert.Single(dotEvents);
        var potency = dotEvents.Sum(e => (double)e.Potency);
        Assert.Equal(world.PotencyByStatus.GetValueOrDefault(CausticStatusId), potency, 3);
        Assert.Equal((double)BardJobFacts.CausticTickPotency, potency, 3);
    }

    /// <summary>手算：放血（110）默认 3 层、单层 15000 ms（SimulatedActionSpecs.BardDefaults）。
    /// 未用：Charges=3、MaxCharges=3、FullIn=0；用一层后：Charges=2、FullIn=单层 15000 + 0 × 单层 = 15000。</summary>
    [Fact]
    public void BloodletterChargeReadingMatchesBardDefaults()
    {
        var spec = BardSpec(BloodletterId);
        var world = NewWorld(spec);

        var before = Read(world, 0).BloodletterCharge;
        Assert.Equal((int)spec.Charges, before.MaxCharges);
        Assert.Equal((int)spec.Charges, before.Charges);
        Assert.Equal(0d, before.FullInMs, 3);

        Assert.True(world.TryUseAction(BloodletterId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        var after = Read(world, 0).BloodletterCharge;
        Assert.Equal((int)spec.Charges - 1, after.Charges);
        Assert.Equal((double)spec.RecastMs, after.FullInMs, 3);
    }

    /// <summary>手算：烈毒咬（7406）声明 1 层、GCD 复唱 2500 ms。未用：Charges=1、Max=1、FullIn=0；
    /// 用掉后：Charges=0、FullIn=GCD 复唱 2500 ms（同一时刻读，无推进）。</summary>
    [Fact]
    public void CausticBiteChargeReadingMatchesBardDefaults()
    {
        var spec = BardSpec(CausticBiteId);
        var world = NewWorld(spec);

        var before = Read(world, 0).CausticBiteCharge;
        Assert.Equal((int)spec.Charges, before.MaxCharges);
        Assert.Equal((int)spec.Charges, before.Charges);
        Assert.Equal(0d, before.FullInMs, 3);

        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        var after = Read(world, 0).CausticBiteCharge;
        Assert.Equal(0, after.Charges);
        Assert.Equal((double)spec.RecastMs, after.FullInMs, 3);
    }

    /// <summary>占位消除：心神风无动作声明，读数必须是 MaxCharges=-1、FullIn=NaN 并登记 unread，不是静默的 (0,0,0)。</summary>
    [Fact]
    public void MindWindChargeIsMarkedUnreadNotSilentZero()
    {
        var snapshot = Read(NewWorld(), 0);
        Assert.Equal(-1, snapshot.MindWindCharge.MaxCharges);
        Assert.True(double.IsNaN(snapshot.MindWindCharge.FullInMs));
        Assert.Contains(snapshot.UnreadFields, f => f.StartsWith("MindWindCharge", StringComparison.Ordinal));
    }

    /// <summary>
    /// 未读指示端到端：心神风（无声明）与 SV / Repertoire 溢出未读时，特征的未读指示 50、51、52 为 1，
    /// 对应数值维（12、13、18–21）写 0，不是 NaN 也不是静默的 1。
    /// </summary>
    [Fact]
    public void UnreadSnapshotRaisesIndicatorDimensionsAndWritesZeroValues()
    {
        // 放血已声明（已读），心神风 / 溢出未读。
        var features = LearnedFeatureVector.Build(Read(NewWorld(BardSpec(BloodletterId)), 0));
        Assert.Equal(0f, features[48]);     // 放血已读
        Assert.Equal(1f, features[50]);     // 心神风未读
        Assert.Equal(0f, features[12]);
        Assert.Equal(0f, features[13]);
        Assert.Equal(1f, features[51]);     // SV 溢出未读
        Assert.Equal(0f, features[18]);
        Assert.Equal(0f, features[21]);
        Assert.Equal(1f, features[52]);     // Repertoire 溢出未读
        Assert.Equal(0f, features[19]);
        Assert.Equal(0f, features[20]);
    }

    /// <summary>已读指示：未声明的放血（110 不在 world 声明中）→ 指示 48 = 1；声明后（已读）→ 指示 48 = 0。同一世界仅差一条声明。</summary>
    [Fact]
    public void DeclaredChargeClearsItsIndicatorDimension()
    {
        Assert.Equal(1f, LearnedFeatureVector.Build(Read(NewWorld(), 0))[48]);
        Assert.Equal(0f, LearnedFeatureVector.Build(Read(NewWorld(BardSpec(BloodletterId)), 0))[48]);
    }

    /// <summary>占位消除：SV 未满、Repertoire 无歌（上限 0）时，溢出时刻不是 0 也不是 +∞，而是 NaN 且登记 unread。</summary>
    [Fact]
    public void OverflowIsUnreadUnlessAlreadyAtCap()
    {
        var snapshot = Read(NewWorld(), 0);
        Assert.True(double.IsNaN(snapshot.SoulVoiceOverflowMs));
        Assert.True(double.IsNaN(snapshot.RepertoireOverflowMs));
        Assert.Contains(snapshot.UnreadFields, f => f.StartsWith("SoulVoiceOverflowMs", StringComparison.Ordinal));
        Assert.Contains(snapshot.UnreadFields, f => f.StartsWith("RepertoireOverflowMs", StringComparison.Ordinal));
    }

    /// <summary>占位消除：TargetSelectable 不再恒真。无禁区的 Free 时间轴下目标在场即可选中；
    /// 目标所在窗口为 Untargetable 时必须为假。目标存活：时间轴未声明消失 → +∞（由世界声明推得）。</summary>
    [Fact]
    public void TargetSelectableFollowsLiveTargetAndUntargetableWindow()
    {
        var free = Read(NewWorld(), 5_000);
        Assert.True(free.TargetSelectable);
        Assert.True(double.IsPositiveInfinity(free.TargetAliveMs));

        var world = NewWorld();
        world.SetSchedule(new FightSchedule([new FightSegment(0, 10_000, FightWindow.Untargetable)], 10_000));
        var blocked = Read(world, 5_000);
        Assert.False(blocked.TargetSelectable);
    }

    /// <summary>占位消除：副 DoT 不在场时快照倍率为 NaN（无快照），不是占位的 1；访问器对不在场状态返回 false。</summary>
    [Fact]
    public void AbsentDotSnapshotIsNaNNotPlaceholderOne()
    {
        var world = NewWorld();
        var snapshot = Read(world, 0);
        Assert.Equal(0d, snapshot.StormbiteDot.RemainingMs, 3);
        Assert.True(double.IsNaN(snapshot.StormbiteDot.SnapshotMultiplier));
        Assert.False(world.TryGetStatusSnapshotMultiplier(1_201, (uint)TargetObjectId, out _));
    }

    /// <summary>占位消除：禁区由锁行动窗口 [2000, 4000) 推出。t=1000：permitUntil = 2000（下一禁区起点），
    /// 下一禁区起点 = 2000；t=3000 在禁区内：permitUntil = now = 3000。无禁区的 Free 时间轴：两者均为 +∞。</summary>
    [Fact]
    public void PermitAndForbiddenHorizonsComeFromLockWindows()
    {
        var world = NewWorld();
        world.SetSchedule(new FightSchedule([new FightSegment(2_000, 4_000, FightWindow.ActionLocked)], 10_000));

        var before = Read(world, 1_000);
        Assert.Equal(2_000d, before.PermitUntilMs, 3);
        Assert.Equal(2_000d, before.NextForbiddenStartMs, 3);

        var inside = Read(world, 3_000);
        Assert.Equal(3_000d, inside.PermitUntilMs, 3);

        var free = Read(NewWorld(), 1_000);
        Assert.True(double.IsPositiveInfinity(free.PermitUntilMs));
        Assert.True(double.IsPositiveInfinity(free.NextForbiddenStartMs));
    }

    // 读快照的薄包装：统一上下文，避免每个用例重复。
    private static LearnedDecisionSnapshot Read(SimulatedCombatWorld world, long tMs) =>
        LearnedLabelSnapshotReader.Read(world, tMs, Context);

    // 最小战斗世界：9 级以上、量谱清空、目标为一个可选中的假人（与 LearnedCrnTests 同口径）。
    private static SimulatedCombatWorld NewWorld(params SimulatedActionSpec[] specs)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        world.DeclareRange(specs);
        world.SetEntities([Dummy(TargetObjectId)]);
        world.SetCurrentTarget(TargetObjectId);
        return world;
    }

    // 环境表里的 Bard 动作声明（与训练世界同一份）。
    private static SimulatedActionSpec BardSpec(uint actionId) =>
        SimulatedActionSpecs.BardDefaults.Single(spec => spec.ActionId == actionId);

    // 测试用自施 buff：挂 2692，持续 1000 ms，无动画锁。
    private static SimulatedActionSpec BuffSpec() =>
        SimulatedActionSpec.Ogcd(BuffActionId, recastMs: 90_000, animationLockMs: 0) with
        {
            Level = 90,
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(DamageBuffStatusId, 1_000, Side: SimulatedStatusSide.Self),
            ],
        };

    private static SimEntity Dummy(ulong objectId, uint hp = 10_000) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, hp, hp, null, null, null), "Training Dummy");
}
