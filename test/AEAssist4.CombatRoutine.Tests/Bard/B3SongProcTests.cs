using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// B3：诗心判定挂**歌自己的** 3 秒计时器（起唱/换歌归零），不再是全局 DoT 节拍。
/// 45 s 自然到期 14 次（45.0 s 边界不判）、43 s 切歌 14 次、34 s 军神 11 次，首判都在 3 s。
/// </summary>
public sealed class B3SongProcTests
{
    private const uint CausticBite = 7406;
    private const int Target = 7;

    [Fact]
    public void NaturalFortyFiveSecondSongJudgesFourteenTimes()
    {
        var world = Build(BardSong.ArmysPaeon);

        world.Advance(2_999);
        Assert.Equal(0, world.SongProcCount);
        Assert.Equal(0, world.Repertoire);

        world.Advance(1);
        Assert.Equal(1, world.SongProcCount);
        Assert.Equal(1, world.Repertoire);

        world.Advance(42_000); // 45.0 s：自然到期，45.0 s 那次不判
        Assert.Equal(14, world.SongProcCount);
        Assert.Equal(BardSong.None, world.ActiveSong);
        Assert.Equal(0, world.Repertoire);

        world.Advance(3_000);
        Assert.Equal(14, world.SongProcCount);
    }

    [Fact]
    public void SwitchingAtFortyThreeSecondsLeavesFourteenJudgements()
    {
        var world = Build(BardSong.None);
        world.Advance(2_900);
        SetSong(world, BardSong.ArmysPaeon);
        world.Advance(43_000);

        Assert.Equal(14, world.SongProcCount);

        SetSong(world, BardSong.WanderersMinuet);
        Assert.Equal(0, world.SongProcCount);
        world.Advance(2_999);
        Assert.Equal(0, world.SongProcCount);
        world.Advance(1);
        Assert.Equal(1, world.SongProcCount);
    }

    [Fact]
    public void ARealSongActionAtFortyThreeSecondsResetsThePhase()
    {
        var world = Build(BardSong.ArmysPaeon);
        world.Advance(43_000);
        Assert.Equal(14, world.SongProcCount);

        Assert.True(Use(world, 3559)); // Wanderer's Minuet
        Assert.Equal(BardSong.WanderersMinuet, world.ActiveSong);
        Assert.Equal(0, world.SongProcCount);

        world.Advance(2_999);
        Assert.Equal(0, world.SongProcCount);
        world.Advance(1);
        Assert.Equal(1, world.SongProcCount);
    }

    [Fact]
    public void ThirtyFourSecondArmySongJudgesElevenTimes()
    {
        var world = Build(BardSong.None);
        world.Advance(2_900);
        SetSong(world, BardSong.ArmysPaeon);
        world.Advance(2_999);
        Assert.Equal(0, world.SongProcCount);

        world.Advance(1);
        Assert.Equal(1, world.SongProcCount);

        world.Advance(31_000); // 34 s
        Assert.Equal(11, world.SongProcCount);
        Assert.Equal(4, world.Repertoire);
    }

    [Fact]
    public void SwitchingSongsResetsTheProcCounterAndItsPhase()
    {
        var world = Build(BardSong.WanderersMinuet);
        world.Advance(10_000);
        Assert.Equal(3, world.SongProcCount); // 3 / 6 / 9 s

        SetSong(world, BardSong.ArmysPaeon);
        Assert.Equal(0, world.SongProcCount);
        world.Advance(2_999);
        Assert.Equal(0, world.SongProcCount);
        world.Advance(1);
        Assert.Equal(1, world.SongProcCount);
    }

    [Fact]
    public void DeathClearsTheSongAndTheFirstProcOfTheNewSongIsAtThreeSeconds()
    {
        var world = Build(BardSong.ArmysPaeon);
        world.SetSchedule(new FightSchedule([new FightSegment(5_000, 6_000, FightWindow.PlayerDead)]));

        world.Advance(4_500);
        Assert.Equal(1, world.SongProcCount);

        world.Advance(500); // 5.0 s：死亡清歌
        Assert.Equal(0, world.SongProcCount);
        Assert.Equal(BardSong.None, world.ActiveSong);

        world.Advance(1_000); // 6.0 s：复活，新歌从这里起算
        SetSong(world, BardSong.WanderersMinuet);
        world.Advance(2_999);
        Assert.Equal(0, world.SongProcCount);
        world.Advance(1);
        Assert.Equal(1, world.SongProcCount);
    }

    [Fact]
    public void DotTicksNoLongerGrantRepertoire()
    {
        var world = Build(BardSong.None);
        world.Advance(1_000);
        SetSong(world, BardSong.ArmysPaeon);
        world.Advance(1_000); // 2.0 s
        Assert.True(Use(world, CausticBite));

        world.Advance(1_000); // 3.0 s：全局 DoT 跳一次；歌自己的计时器才走 2 s
        Assert.Equal(0, world.SongProcCount);
        Assert.Equal(0, world.Repertoire);

        world.Advance(1_000); // 4.0 s：歌自己的 3 s 边界才到
        Assert.Equal(1, world.SongProcCount);
        Assert.Equal(1, world.Repertoire);
    }

    [Fact]
    public void TheScriptIndexesSongJudgementsNotDotTicks()
    {
        var world = Build(BardSong.None);
        world.Advance(2_900);
        SetSong(world, BardSong.ArmysPaeon);
        world.DeclareProcScript(new SimulatedProcScript(repertoirePerSong: [[true, true]]));

        world.Advance(10_000); // 3 次判定：第 0/1 次给，第 2 次脚本越界 = 不给
        Assert.Equal(3, world.SongProcCount);
        Assert.Equal(2, world.Repertoire);
    }

    private static bool Use(SimulatedCombatWorld world, uint actionId) =>
        world.TryUseAction(actionId, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(Target)).Succeeded;

    private static void SetSong(SimulatedCombatWorld world, BardSong song, long remainingMs = 45_000) =>
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1,
            new BardGauge(song, remainingMs, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None)));

    private static SimulatedCombatWorld Build(BardSong song)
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
        world.SetEntities([Dummy(Target)]);
        SetSong(world, song, song == BardSong.None ? 0 : 45_000);
        return world;
    }

    private static SimEntity Dummy(ulong objectId) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, 1_000_000, 1_000_000, null, null, null), "Training Dummy");
}
