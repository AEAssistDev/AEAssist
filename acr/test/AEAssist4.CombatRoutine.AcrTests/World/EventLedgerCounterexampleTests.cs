using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
// 两个同名枚举数值不同，不能混：Contracts 那个是 catalog 声明，MemApi 那个是提交时告诉宿主的种类。
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests;

// 手算反例：每一条都把"期望值是怎么算出来的"写在注释里，
// 断言直接比那个手算的数——不是比"和上一次跑出来的一样"。
//
// 这批反例守的是事件账守恒：一发动作可能落成多个伤害事件（多段、多目标），
// 一条 DoT 可能在同一毫秒跳多跳（两个独立状态），末尾挂上但没到期就不该有跳。
// 这些形状在累加器里最容易悄悄少算或多算，而它坏了以后没有任何门会红——
// 对账表的 matched + unmatched == total 仍然成立，只是那几行归错了类。
//
// 伤害账有两个空间：`PotencyByStatus` 记原始威力（20 / 25），`TotalDamageDealt` 记折算后的伤害
// （乘了增伤与暴击/直击）。所以"锁面板"这类断言必须读后者，读前者永远相等。
public sealed class EventLedgerCounterexampleTests
{
    private const ulong PlayerObjectId = 1;
    private const ulong TargetObjectId = 7;
    private const ulong SecondObjectId = 8;

    private const uint CausticBiteId = 7_406;
    private const uint StormBiteId = 7_407;
    private const uint RefulgentArrowId = 7_408;
    private const uint BarrageId = 7_409;
    private const uint ApexArrowId = 16_496;
    private const uint CausticStatusId = 1_200;
    private const uint StormStatusId = 1_201;
    private const uint BarrageStatusId = 128;
    private const uint DamageBuffStatusId = 2_692;
    private const uint CausticPotency = 150;
    private const uint StormPotency = 100;
    private const uint RefulgentPotency = 300;
    private const float CausticTick = 20f;
    private const float StormTick = 25f;

    private static readonly TimelineInterval[] WholeFight = [];

    /// <summary>
    /// 一发多段：纷乱箭（128）在身时，下一发单体武器技能打 3 段。手算：3 段 = 3 个伤害事件，
    /// 每个事件各 300 威力，所以该发总威力 900。段数不改变复唱与量谱。
    /// </summary>
    [Fact]
    public void OneCastWithThreeHitsProducesThreeSeparateDamageEvents()
    {
        var world = ReadyWorld(
            SimulatedActionSpec.Ogcd(BarrageId, recastMs: 90_000, animationLockMs: 0) with
            {
                Level = 88,
                Potency = 0,
                AppliedStatuses =
                [
                    new SimulatedAppliedStatus(BarrageStatusId, 30_000, Side: SimulatedStatusSide.Self),
                ],
            },
            SimulatedActionSpec.Gcd(RefulgentArrowId, recastMs: 2_500, animationLockMs: 0) with
            {
                Level = 90,
                Potency = RefulgentPotency,
                ConsumedStatuses = [BarrageStatusId],
            });
        world.DeclareHitScalings(new SimulatedHitScaling(
            RefulgentArrowId,
            [new SimulatedHitTier(SimulatedActionCondition.OwnsStatus(BarrageStatusId), 3)]));

        Assert.True(world.TryUseAction(BarrageId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        world.Advance(SimulatedCombatWorld.StatusLandDelayMs);  // 等 0.3s 状态落地
        Assert.True(world.TryUseAction(RefulgentArrowId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);

        // 手算：3 段 × 300 = 900。事件个数必须是 3，不是 1。
        var events = world.DamageLog.Where(e => !e.IsDot && e.SourceId == RefulgentArrowId).ToArray();
        Assert.Equal(3, events.Length);
        Assert.Equal(900d, events.Sum(e => (double)e.Potency), 3);
        Assert.All(events, e => Assert.Equal((double)RefulgentPotency, (double)e.Potency, 3));
    }

    /// <summary>
    /// 一发一目标：两发单体各打一个目标，各落一个事件。手算：2 个目标 × 150 威力 = 300，
    /// 且两个事件的 <c>TargetObjectId</c> 必须不同——这就是"这一发打在谁身上"在账上可读的前提
    /// （那个字段恒为 0 时，双目标场次的逐目标对账读不出来）。
    /// </summary>
    [Fact]
    public void OneCastPerTargetKeepsTheTargetOnEachEvent()
    {
        var world = ReadyWorld(
            [
                SimulatedActionSpec.Gcd(CausticBiteId, recastMs: 2_500, animationLockMs: 0) with
                {
                    Level = 64,
                    Potency = CausticPotency,
                },
                SimulatedActionSpec.Gcd(StormBiteId, recastMs: 2_500, animationLockMs: 0) with
                {
                    Level = 64,
                    Potency = CausticPotency,
                },
            ],
            secondTarget: true);

        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        world.Advance(2_500);
        Assert.True(world.TryUseAction(StormBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(SecondObjectId)).Succeeded);

        var events = world.DamageLog.Where(e => !e.IsDot).ToArray();
        Assert.Equal(2, events.Length);
        Assert.Equal(2, events.Select(e => e.TargetObjectId).Distinct().Count());
        Assert.Equal(300d, events.Sum(e => (double)e.Potency), 3);
    }

    /// <summary>
    /// 同帧多个独立 DoT 跳：两条不同状态的 DoT 在同一次 3 秒节拍上各跳一次。
    /// 手算：烈毒咬箭 20 + 狂风蚀箭 25 = 45 原始威力，两个事件。这一条守的是"跳伤循环不按状态去重"。
    /// </summary>
    [Fact]
    public void TwoIndependentDotsTickInTheSameFrameAndBothCount()
    {
        var world = ReadyWorld(
            DotSpec(CausticBiteId, CausticStatusId, CausticPotency, CausticTick),
            SecondDotSpec());
        world.SetDotTickPhase(0);

        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        world.Advance(2_500);
        Assert.True(world.TryUseAction(StormBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);

        // t=3000：全局 3 秒节拍只跨过这一次，两条状态各结算一次 = 20 + 25 = 45。
        world.Advance(500);
        Assert.Equal(45d,
            world.PotencyByStatus.GetValueOrDefault(CausticStatusId)
            + world.PotencyByStatus.GetValueOrDefault(StormStatusId),
            3);

        var ticks = world.DamageLog.Where(e => e.IsDot).ToArray();
        Assert.Equal(2, ticks.Length);
        Assert.Equal(2, ticks.Select(e => e.SourceId).Distinct().Count());
    }

    /// <summary>
    /// 末尾已挂但未跳：DoT 跳过一跳之后仍然挂着，但到下一跳之前不再产生事件。
    /// 手算：施加于 t=0，第一跳在 t=3000（20 威力）。t=3500 时仍是 20——
    /// "挂着"与"跳过"是两件事，累加器不能把"还在"当成"又跳了"。
    /// </summary>
    [Fact]
    public void ADotHangingPastTheLastObservedTickIsStillPresentButAddsNothingMore()
    {
        var world = ReadyWorld(DotSpec(CausticBiteId, CausticStatusId, CausticPotency, CausticTick));
        world.SetDotTickPhase(0);

        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        world.Advance(3_000);
        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);

        world.Advance(500);                   // t=3500，还没到 t=6000 的下一跳
        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        Assert.True(HasStatus(world, TargetObjectId, CausticStatusId));
        Assert.Single(world.DamageLog, e => e.IsDot);
    }

    /// <summary>
    /// 提前离场：目标在 DoT 到期前消失。手算：t=0 挂上、t=3000 跳一次（20 威力），
    /// t=4000 目标消失，于是 t=6000 与 t=9000 两跳都不结算。总 DoT 威力 = 20，不是 60。
    /// </summary>
    [Fact]
    public void ATargetThatLeavesEarlyStopsItsDotsAtTheDisappearance()
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        world.SetHitRates(SimulatedHitRates.None);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        world.DeclareRange([DotSpec(CausticBiteId, CausticStatusId, CausticPotency, CausticTick)]);
        world.SetSchedule(new FightSchedule(new TimelineSchedule(
            20_000,
            [],
            [],
            [new TimelineTarget("add", 101, TimelineTargetRole.Focus, 0, 4_000, WholeFight)],
            [])));
        world.SetDotTickPhase(0);

        var target = world.TimelineTargets[0].ObjectId;
        Assert.NotEqual(0UL, target);
        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(target)).Succeeded);

        world.Advance(3_000);                 // 第一跳：20
        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        world.Advance(1_000);                 // t=4000，目标离场
        Assert.False(world.TimelineTargets[0].IsPresent);
        world.Advance(6_000);                 // t=10000：本该再跳 2 次，但目标不在了

        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        Assert.Single(world.DamageLog, e => e.IsDot);
    }

    /// <summary>
    /// 应用与到期同刻：DoT 的持续时间正好是跳的整数倍，最后一跳落在到期边界上。
    /// 手算：挂上时剩余 3000 ms，t=3000 时正好走到 0 —— 边界算最后一跳（2.0 秒挂上的
    /// 那条 DoT 也会在 3.0 秒跳），所以是 1 跳 20 威力。若把边界判成"已到期"，整条会丢掉。
    /// </summary>
    [Fact]
    public void ADotExpiringExactlyOnATickStillLandsThatTick()
    {
        var world = ReadyWorld(SimulatedActionSpec.Gcd(CausticBiteId, recastMs: 2_500, animationLockMs: 0) with
        {
            Level = 64,
            Potency = CausticPotency,
            AppliedStatuses = [new SimulatedAppliedStatus(CausticStatusId, 3_000, Potency: CausticTick)],
        });
        world.SetDotTickPhase(0);

        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);

        world.Advance(3_000);
        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        Assert.Single(world.DamageLog, e => e.IsDot);

        world.Advance(3_000);                 // 已到期，不再跳
        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        Assert.False(HasStatus(world, TargetObjectId, CausticStatusId));
    }

    /// <summary>
    /// 跨爆发窗的旧/新快照：DoT 的增伤在施加那一刻锁死，之后面板掉下来不影响已在跳的那条。
    /// 手算：t=0 挂着 2.0 倍增伤时挂主目标的 DoT → 它的每跳按 2.0；t=1500 增伤在 t=1000 已过期，
    /// 此时挂第二目标的同一条 DoT → 它的每跳按 1.0。t=3000 是下一次全局节拍，两跳分别 20×2=40
    /// 与 20×1=20，合计 60。若每跳都读当下面板，两跳都是 20、合计 40。
    /// </summary>
    [Fact]
    public void ADotKeepsTheMultiplierItWasAppliedWithAcrossABurstWindow()
    {
        var world = ReadyWorld(
            [
                SimulatedActionSpec.Ogcd(BarrageId, recastMs: 90_000, animationLockMs: 0) with
                {
                    Level = 88,
                    Potency = 0,
                    AppliedStatuses =
                    [
                        new SimulatedAppliedStatus(DamageBuffStatusId, 1_000, Side: SimulatedStatusSide.Self),
                    ],
                },
                // 复唱 500 ms：让第二次挂 DoT 在 t=1500 就绪，同时把直伤抹成 0，账上只剩跳伤。
                SimulatedActionSpec.Gcd(CausticBiteId, recastMs: 500, animationLockMs: 0) with
                {
                    Level = 64,
                    Potency = 0,
                    AppliedStatuses = [new SimulatedAppliedStatus(CausticStatusId, 45_000, Potency: CausticTick)],
                },
            ],
            secondTarget: true);
        world.SetHitRates(SimulatedHitRates.None);
        world.SetDotTickPhase(0);
        world.DeclareDamageModifiers(new SimulatedDamageModifier(
            DamageBuffStatusId, SimulatedDamageSide.Player, 2f));

        Assert.True(world.TryUseAction(BarrageId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        Assert.Equal(0d, world.TotalDamageDealt, 3);        // 直伤为 0，跳伤还没到

        world.Advance(1_500);                               // t=1500：增伤已于 t=1000 到期
        Assert.False(HasStatus(world, PlayerObjectId, DamageBuffStatusId));
        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(SecondObjectId)).Succeeded);

        world.Advance(1_500);                               // t=3000：两条各跳一次

        Assert.Equal(60d, world.TotalDamageDealt, 3);       // 40（快照 2.0）+ 20（快照 1.0）
        Assert.Equal(40d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3); // 原始威力不乘快照
    }

    /// <summary>
    /// 未知资源分档的上下界：同一发 Apex Arrow 在灵魂之声 25 / 40 / 100 各取一档，档位之间不许互相顶替。
    /// 手算（`SimulatedPotencyScaling` 按声明顺序取第一个成立的档：GaugeAtLeast 80 → 700、
    /// 40 → 280、25 → 175）：100 取第 1 档 700；40 取第 2 档 280；25 取第 3 档 175；
    /// 24 三档都不成立，退回 `spec.Potency` 的 1。⇒ 量表读数未知时能给出的只是区间 [1, 700]，
    /// 不许把任何一档当成确定值。
    /// </summary>
    [Fact]
    public void APotencyThatDependsOnAnUnknownGaugeIsOnlyPinnedByItsTierBoundaries()
    {
        var world = ReadyWorld(SimulatedActionSpec.Gcd(ApexArrowId, recastMs: 2_500, animationLockMs: 0) with
        {
            Level = 80,
            Potency = 1f,
            GaugeEffects = [SimulatedGaugeEffect.Add(SimulatedGaugeField.SoulVoice, -100)],
        });
        world.SetHitRates(SimulatedHitRates.None);
        world.DeclarePotencyScalings(new SimulatedPotencyScaling(ApexArrowId,
        [
            new SimulatedPotencyTier(SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 80), 700f),
            new SimulatedPotencyTier(SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 40), 280f),
            new SimulatedPotencyTier(SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 25), 175f),
        ]));

        Assert.Equal(700d, FireApex(world, soulVoice: 100), 3);   // 第 1 档
        Assert.Equal(280d, FireApex(world, soulVoice: 40), 3);    // 第 2 档
        Assert.Equal(175d, FireApex(world, soulVoice: 25), 3);    // 第 3 档
        Assert.Equal(1d, FireApex(world, soulVoice: 24), 3);      // 三档都不成立，退回 spec
    }

    /// <summary>
    /// 团辅项的"合法 0"与"缺失"：世界侧必须能把"这一场团辅贡献确实是 0"与"根本没测"分开。
    /// 手算：① 不声明队伍 → `PartySupportMultiplier` 恒 1，伤害 300；② 声明队伍但 `SupportFactor = 1.0`
    /// → 倍率同样恒 1、伤害同样 300，这才是测得的 0；③ 声明队伍且 `SupportFactor = 1.15`、
    /// 时间落在支援窗口 `[5000,25000)` 内 → 伤害必须是 300 × 1.15 = 345。
    /// ①②在账上都表现为"没有额外伤害"，但一个是没测、一个是测得 0，不能合并成一个读数。
    /// </summary>
    [Fact]
    public void AnUndeclaredPartyIsNotTheSameAsAZeroPartyContribution()
    {
        static SimulatedActionSpec Strike() =>
            SimulatedActionSpec.Gcd(RefulgentArrowId, recastMs: 100, animationLockMs: 0) with
            {
                Level = 90,
                Potency = RefulgentPotency,
            };

        static double Fire(SimulatedCombatWorld world)
        {
            Assert.True(world.TryUseAction(RefulgentArrowId, MemApiActionKind.Action,
                ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
            return world.TotalDamageDealt;
        }

        var bare = ReadyWorld(Strike());
        bare.SetHitRates(SimulatedHitRates.None);
        Assert.Equal(1f, bare.PartySupportMultiplier);
        Assert.Equal((double)RefulgentPotency, Fire(bare), 3);        // ① 没测

        var zero = ReadyWorld(Strike());
        zero.SetHitRates(SimulatedHitRates.None);
        zero.DeclareParty(SimulatedPartySpec.Default with { SupportFactor = 1f });
        Assert.Equal(1f, zero.PartySupportMultiplier);
        Assert.Equal((double)RefulgentPotency, Fire(zero), 3);        // ② 测得的 0，与①同值

        var buffed = ReadyWorld(Strike());
        buffed.SetHitRates(SimulatedHitRates.None);
        buffed.DeclareParty(SimulatedPartySpec.Default);
        buffed.Advance(6_000);                                        // 落进支援窗口 [5000,25000)
        Assert.Equal(1.15f, buffed.PartySupportMultiplier);
        Assert.Equal(RefulgentPotency * 1.15, Fire(buffed), 3);       // ③ 345 证明②的 1.0 是测出来的
    }

    /// <summary>
    /// 全局不可选中段：整段里 DoT 不结算，但状态不掉，段外立刻恢复跳。
    /// 手算：t=0 挂 DoT，`[1000,7000)` 是不可选中段。t=3000 与 t=6000 两跳都落在段内 → 不结算；
    /// t=9000 那跳在段外 → 结算一跳 20。总威力 20，不是 60。这与"目标提前离场"不同：
    /// 目标仍在，状态仍在，只是这一段时间里不结算。
    /// </summary>
    [Fact]
    public void AnUntargetableWindowPausesTicksWithoutRemovingTheDot()
    {
        var world = ReadyWorld(DotSpec(CausticBiteId, CausticStatusId, CausticPotency, CausticTick));
        world.SetSchedule(new FightSchedule([new FightSegment(1_000, 7_000, FightWindow.Untargetable)], 20_000));
        world.SetDotTickPhase(0);

        Assert.True(world.TryUseAction(CausticBiteId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        world.Advance(3_000);                 // t=3000，在段内
        Assert.Equal(0d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        Assert.True(HasStatus(world, TargetObjectId, CausticStatusId));  // 状态没掉
        world.Advance(3_000);                 // t=6000，仍在段内
        Assert.Equal(0d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
        world.Advance(3_000);                 // t=9000，段外：这一跳结算

        Assert.Equal(20d, world.PotencyByStatus.GetValueOrDefault(CausticStatusId), 3);
    }

    private static double FireApex(SimulatedCombatWorld world, int soulVoice)
    {
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1,
            new BardGauge(BardSong.None, 0, 0, (byte)soulVoice, BardCoda.None, BardCoda.None, BardCoda.None)));
        world.SetHitRates(SimulatedHitRates.None);
        var before = world.TotalPotency;
        Assert.True(world.TryUseAction(ApexArrowId, MemApiActionKind.Action,
            ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        var dealt = world.TotalPotency - before;   // 原始威力账：按档位取值，不乘增伤
        world.Advance(2_600);                      // 让下一发就绪（复唱 2500）
        return dealt;
    }

    private static SimulatedActionSpec DotSpec(uint actionId, uint statusId, uint potency, float tick) =>
        SimulatedActionSpec.Gcd(actionId, recastMs: 2_500, animationLockMs: 0) with
        {
            Level = 64,
            Potency = potency,
            AppliedStatuses = [new SimulatedAppliedStatus(statusId, 45_000, Potency: tick)],
        };

    private static SimulatedActionSpec SecondDotSpec() =>
        SimulatedActionSpec.Gcd(StormBiteId, recastMs: 2_500, animationLockMs: 0) with
        {
            Level = 64,
            Potency = StormPotency,
            AppliedStatuses = [new SimulatedAppliedStatus(StormStatusId, 45_000, Potency: StormTick)],
        };

    // 一个"能打"的起点：声明给定的规格、摆一两个可打的目标、满级、无歌无常驻加速。
    private static SimulatedCombatWorld ReadyWorld(params SimulatedActionSpec[] specs) =>
        ReadyWorld(specs, false);

    private static SimulatedCombatWorld ReadyWorld(IReadOnlyList<SimulatedActionSpec> specs, bool secondTarget)
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        world.DeclareRange(specs);
        world.SetEntities(secondTarget
            ? [Dummy(TargetObjectId), Dummy(SecondObjectId)]
            : [Dummy(TargetObjectId)]);
        world.SetCurrentTarget(TargetObjectId);
        return world;
    }

    private static bool HasStatus(SimulatedCombatWorld world, ulong targetObjectId, uint statusId)
    {
        var statuses = new StatusSnapshot[16];
        if (!world.TryCopyStatuses(statuses, out var count))
            return false;
        for (var index = 0; index < count; index++)
        {
            if (statuses[index].TargetObjectId == targetObjectId && statuses[index].StatusId == statusId)
                return true;
        }

        return false;
    }

    // 一个可打的目标：敌对、可选中、没死、有血量。
    private static SimEntity Dummy(ulong objectId, uint hp = 100_000) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, hp, hp, null, null, null), "Training Dummy");
}
