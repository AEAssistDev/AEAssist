using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 三首战歌在**同一条填充**上的个人收益。这条断言钉的是一个被搞反了的结论：
// 2026-10-18 之前的设计文档把"放浪神的小步舞曲在同插槽竞争下更弱"当成训练学歪的原因之一，
// 实测正好相反——放浪神的诗心换 Pitch Perfect（3 层 360 威力），比军神的 4 层 16% 加速高一个身位。
//
// 于是"开场唱军神"不是模型教出来的（模型里放浪神更高），而是策略**没有把 Pitch Perfect 打出来**：
// 不放 Pitch Perfect 时放浪神只剩 2% 暴击（约 +1.4%），确实输给军神的 +14%。
// 这一组用例同时把"放浪神最强"与"它强在 Pitch Perfect"两件事分开钉住。
public class BardSongValueTests
{
    private const uint BurstShot = 16495;
    private const uint EmpyrealArrow = 3558;
    private const uint PitchPerfect = 7404;
    private const uint MagesBallad = 114;
    private const uint ArmysPaeon = 116;
    private const uint WanderersMinuet = 3559;

    // 45 秒 = 一首歌的时长（`BardSongs.MaxSongLengthMs`）。DoT 不在这条跑道上：
    // 三首歌的差别（加速 / 诗心换 Pitch Perfect / 1% 增伤）与 DoT 是加性的，去掉 DoT 让差异更干净。
    private const int SongDurationMs = 45_000;

    [Fact]
    public void WanderersMinuetIsTheStrongestSongOncePitchPerfectIsSpent()
    {
        var none = Run(songId: 0);
        var minuet = Run(WanderersMinuet);
        var paeon = Run(ArmysPaeon);
        var ballad = Run(MagesBallad);

        // 放浪神 > 军神 > 无歌：诗心每 3 秒 80% 采样的节奏下，45 秒能攒出 4 次满档 Pitch Perfect
        // （R1.2 之前的 4/5 网格给 5 次，见下一条用例的说明）。
        Assert.True(minuet.Potency > paeon.Potency,
            $"放浪神应该在个人威力上高于军神：minuet={minuet.Potency:0} paeon={paeon.Potency:0}");
        Assert.True(paeon.Potency > none.Potency,
            $"军神的 4 层加速应该高于无歌：paeon={paeon.Potency:0} none={none.Potency:0}");
        // 贤者是 +1% 增伤：威力一点不涨（不加速、不给诗心），期望伤害涨 1%。
        Assert.Equal(none.Potency, ballad.Potency);
        Assert.True(ballad.Expected > none.Expected * 1.005,
            $"贤者应该比无歌高约 1% 期望伤害：ballad={ballad.Expected:0} none={none.Expected:0}");
    }

    // "放浪神最强"这件事**完全**由 Pitch Perfect 撑着：这里数出 4 次满档 = 1440 威力，
    // 减去它之后放浪神只剩 2% 暴击（比军神低）。这条断言是上一条的解释，也是"策略没打 Pitch Perfect
    // 就学不到放浪神更强"的机制说明。
    //
    // **R1.2 起这个数是采样出来的，不再是 1800。**旧口径是"每 5 次给 4 次"的确定性网格
    // （14 次判定给 12 次 = 4 次满档…），但那条网格第一次判定就给，于是攒到 5 次满档；
    // 现在诗心按 80% 独立伯努利采样（seed 取自 `ProcSeed` 的默认值 1），
    // 45 秒 14 次判定命中 12 次 ⇒ 4 次满档 1440。**这不是"变弱了"**，是随机的形状改对了：
    // 命中次数的分布现在真的是二项分布，而策略要应对的正是"这首歌到底给几层"。
    [Fact]
    public void TheMinuetAdvantageIsEntirelyPitchPerfect()
    {
        var minuet = Run(WanderersMinuet);
        Assert.InRange(minuet.PitchPerfectPotency, 1_440 - 0.01, 1_440 + 0.01);
        // 满档 3 层 = 360 威力：读数必须是它的整数倍（防"层数被算成威力"这类量纲错）。
        Assert.Equal(0d, minuet.PitchPerfectPotency % 360d);
        Assert.True(minuet.Potency - minuet.PitchPerfectPotency < Run(ArmysPaeon).Potency,
            $"去掉 Pitch Perfect 之后放浪神不该还高于军神：minuet={minuet.Potency:0} pp={minuet.PitchPerfectPotency:0}");
    }

    // ── 脚手架 ──────────────────────────────────────────────────────

    // 一次跑：固定填充 + 九天连箭按复唱交 + 诗心满 3 层就交 Pitch Perfect。
    private static SongRun Run(uint songId)
    {
        var world = Build();
        if (songId != 0)
            Assert.True(world.TryUseAction(songId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        var gcds = 0;
        for (var elapsed = 0; elapsed < SongDurationMs; elapsed += 100)
        {
            if (world.IsReady(PitchPerfect) && world.Repertoire >= 3)
                Use(world, PitchPerfect);
            if (world.IsReady(EmpyrealArrow))
                Use(world, EmpyrealArrow);
            if (world.IsReady(BurstShot) && Use(world, BurstShot))
                gcds++;

            world.Advance(100);
        }

        return new SongRun(
            world.TotalPotency,
            world.TotalExpectedDamage,
            gcds,
            world.PotencyByAction.GetValueOrDefault(PitchPerfect));
    }

    private static bool Use(SimulatedCombatWorld world, uint actionId) =>
        world.TryUseAction(actionId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded;

    // 与 `TrainingWorld.Create` 同一条跑道（满级、裸装面板、诗人全套声明）；不铺时间轴、不铺 DoT。
    private static SimulatedCombatWorld Build()
    {
        var world = new SimulatedCombatWorld();
        world.Reset();
        world.SetPlayerLevel(100);
        world.SetCombatStats(SimulatedCombatStats.Level100Base);
        world.DeclareRange([.. SimulatedActionSpecs.BardDefaults]);
        world.DeclareGaugeRules([.. SimulatedActionSpecs.BardGaugeRules]);
        world.DeclareDamageModifiers([.. SimulatedActionSpecs.BardDamageModifiers]);
        world.DeclareRateModifiers([.. SimulatedActionSpecs.BardRateModifiers]);
        world.DeclarePotencyScalings([.. SimulatedActionSpecs.BardPotencyScalings]);
        world.DeclareLinearPotencyScalings([.. SimulatedActionSpecs.BardLinearPotencyScalings]);
        world.DeclareHitScalings([.. SimulatedActionSpecs.BardHitScalings]);
        world.SetEntities([Dummy(7)]);
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        return world;
    }

    private static SimEntity Dummy(ulong objectId) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, 1_000_000, 1_000_000, null, null, null), "Training Dummy");

    private sealed record SongRun(double Potency, double Expected, int Gcds, double PitchPerfectPotency);
}
