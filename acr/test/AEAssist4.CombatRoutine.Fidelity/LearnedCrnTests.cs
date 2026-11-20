using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// CRN（common random numbers）端到端验证。世界 RNG 以 <c>hash(seed, tick, source)</c>
/// 取值，使同一世界中不同动作的反事实共享触发。
///
/// <para>
/// 只经过 <see cref="SimulatedCombatWorld"/> 的公开面（<c>TryUseAction</c> / <c>Advance</c> / <c>StatusTimeline</c>）。
/// <c>SimulatedProcSampler</c> 是 internal，本测试工程不在 <c>InternalsVisibleTo</c> 里，
/// 所以这里无法直接调用 <c>Judge</c>；改为测"世界对外表现出的 proc 判定"，这正是 CRN 要保证的东西。
/// </para>
///
/// <para>
/// 反事实构造：同一 seed 下，三个世界分别是"什么都不先施放 / 先施放 Caustic Bite(7406) / 先施放 Stormbite(7407)"，
/// 然后三者都推进相同时长，再连续打 <see cref="Samples"/> 发爆裂箭（16495，鹰眼 350‰）。
/// 每一发的绝对时刻与爆裂箭自己的提交序号在三个世界里都相同；若 CRN 成立，三者的逐发判定必须逐位一致。
/// </para>
/// </summary>
public sealed class LearnedCrnTests
{
    private static readonly uint BurstShotId = JobIds.Current.Actions.BurstShot;      // 鹰眼 proc 源：ProcPermille = 350
    private static readonly uint HawksEyeStatusId = JobIds.Current.Statuses.HawksEye;  // 鹰眼
    private static readonly uint CausticBiteId = JobIds.Current.Actions.CausticBite;     // 反事实动作 A
    private static readonly uint StormbiteId = JobIds.Current.Actions.Stormbite;       // 反事实动作 B
    private const ulong PlayerObjectId = 1;
    private const ulong TargetObjectId = 7;
    private const long ProbeIntervalMs = 3_000;  // 大于 GCD（2500），保证每发爆裂箭都能提交
    private const int Samples = 2_000;
    private const double HawksEyeProbability = 0.35;

    // 设定概率的容差：±3%（大样本 2000 发下 σ ≈ 1.07%，±3% 约 2.8σ，固定种子下必然可复现）。
    private const double Tolerance = 0.03;

    // 同种子同输入 → 逐发判定与逐发时刻完全相同。
    [Fact]
    public void SameSeedReplaysTheSameJudgmentsAtTheSameTicks()
    {
        var first = Run(seed: 1UL, castFirst: null);
        var again = Run(seed: 1UL, castFirst: null);

        Assert.Equal(first.Ticks, again.Ticks);
        Assert.Equal(Pattern(first.Granted), Pattern(again.Granted));
    }

    // 换 seed 必须改变判定图案（否则 seed 根本没参与，上一条就是空话）。
    [Fact]
    public void ChangingTheSeedChangesTheJudgments()
    {
        var one = Run(seed: 1UL, castFirst: null);
        var two = Run(seed: 2UL, castFirst: null);

        Assert.Equal(one.Ticks, two.Ticks);
        Assert.NotEqual(Pattern(one.Granted), Pattern(two.Granted));
    }

    // 核心断言：同一 seed、同一 tick、同一爆裂箭提交序号下，先施放什么动作都不改变判定。
    [Fact]
    public void ProcJudgmentIsIndependentOfTheCounterfactualAction()
    {
        var none = Run(seed: 1UL, castFirst: null);
        var caustic = Run(seed: 1UL, castFirst: CausticBiteId);
        var stormbite = Run(seed: 1UL, castFirst: StormbiteId);

        // 时刻必须先对齐，否则"判定相同"没有可比的前提。
        Assert.Equal(none.Ticks, caustic.Ticks);
        Assert.Equal(none.Ticks, stormbite.Ticks);

        Assert.Equal(Pattern(none.Granted), Pattern(caustic.Granted));
        Assert.Equal(Pattern(none.Granted), Pattern(stormbite.Granted));
    }

    // 大样本：跨 tick 的命中率接近设定的 35%。
    [Fact]
    public void HitRateAcrossTicksMatchesTheConfiguredProbability()
    {
        var run = Run(seed: 1UL, castFirst: null);

        var hits = 0;
        foreach (var granted in run.Granted)
        {
            if (granted)
                hits++;
        }

        var rate = (double)hits / Samples;
        Assert.InRange(rate, HawksEyeProbability - Tolerance, HawksEyeProbability + Tolerance);
    }

    // 跑一个世界：可选先施放一个动作，推进 ProbeIntervalMs，然后连打 Samples 发爆裂箭。
    // 返回每一发提交时的绝对时刻，以及这一发是否挂上了鹰眼（按状态时间轴上的 Applied/Refreshed 计）。
    private static ProbeRun Run(ulong seed, uint? castFirst)
    {
        var world = BuildWorld(seed, castFirst);
        // 三个世界共用同一条时间网格：不管先不先施放，第一发爆裂箭都在 t = ProbeIntervalMs。
        // 反事实只允许改变"施放了什么"，不允许改变"判定落在哪个时刻"。
        if (castFirst is { } first)
            Assert.True(world.TryUseAction(first, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
        world.Advance(ProbeIntervalMs);

        // 基线取在反事实动作之后：动作自己的 proc（7406/7407 也带 350‰ 鹰眼）若在这里挂上鹰眼，
        // 那是它自己的判定，不能被算成第一发爆裂箭的 grant。
        var ticks = new long[Samples];
        var granted = new bool[Samples];
        var seen = CountHawksEyeGrants(world);
        for (var use = 0; use < Samples; use++)
        {
            ticks[use] = world.MonotonicTimeMs;
            Assert.True(world.TryUseAction(BurstShotId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(TargetObjectId)).Succeeded);
            var now = CountHawksEyeGrants(world);
            granted[use] = now > seen;
            seen = now;
            world.Advance(ProbeIntervalMs);
        }

        return new ProbeRun(ticks, granted);
    }

    private static SimulatedCombatWorld BuildWorld(ulong seed, uint? castFirst)
    {
        var specs = new List<SimulatedActionSpec>
        {
            BardActionTable.BardDefaults.Single(spec => spec.ActionId == BurstShotId),
        };
        if (castFirst is { } first)
            specs.Add(BardActionTable.BardDefaults.Single(spec => spec.ActionId == first));

        var world = new SimulatedCombatWorld();
        world.SetPlayerLevel(100);
        // 与 ReadyWorld 同口径：清成无歌的量谱，免得歌的 proc 混进鹰眼的判定里。
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        world.DeclareRange(specs);
        world.SetEntities([Dummy(TargetObjectId)]);
        world.SetCurrentTarget(TargetObjectId);
        world.DeclareProcSeed(seed);
        world.EnableStatusTimeline();
        return world;
    }

    private static SimEntity Dummy(ulong objectId, uint hp = 10_000) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, hp, hp, null, null, null), "Training Dummy");

    // 鹰眼被挂上/刷新的次数（"移除"不算）。
    private static int CountHawksEyeGrants(SimulatedCombatWorld world)
    {
        var count = 0;
        foreach (var entry in world.StatusTimeline)
        {
            if (entry.StatusId == HawksEyeStatusId && entry.TargetObjectId == PlayerObjectId
                && entry.Change != DiagnosticStatusChange.Removed)
                count++;
        }

        return count;
    }

    // 把判定图案压成字符串：断言失败时能直接看出差在哪一发。
    private static string Pattern(bool[] granted) =>
        string.Create(granted.Length, granted, static (span, values) =>
        {
            for (var index = 0; index < values.Length; index++)
                span[index] = values[index] ? '1' : '0';
        });

    private readonly record struct ProbeRun(long[] Ticks, bool[] Granted);
}
