using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;
using Xunit;
// 提交时给的是 MemApi 那个 `ActionKind`（Action/Item/Potion），不是 Contracts 的 catalog 声明枚举。
// 别名照 `SimulatedActionTableTests.cs:11` 的既定做法。
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 量谱效果与量谱演化相关测试（量谱与 120 秒推演变更 Task 2 / Task 3）。
//
// 两侧分开写是为了让"世界照着声明改量谱"与"时间推量谱"各自有一组用例：前者只认提交，
// 后者只认 `Advance`——把两条混在一起，一条红时分不出是效果没施加还是时间没走。
public class SimulatedGaugeEffectTests
{
    // ── Task 2：动作按声明改量谱 ─────────────────────────────────────

    // 三首歌的动作形状：提交之后量谱报出那首歌，且歌计时从声明的时长起转、诗心归零。
    // 断言剩余时间而不是"报出了那首歌"——后者在"SetSong 忘了起转计时"时照样绿。
    [Fact]
    public void SubmittingASongActionReportsThatSong()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(3559) with {
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.WanderersMinuet, 45_000)],
        });
        world.SetGauge(NoSongGauge);

        Assert.True(world.TryUseAction(3559, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);

        var bard = ReadBard(world);
        Assert.Equal(BardSong.WanderersMinuet, bard.ActiveSong);
        Assert.Equal(45_000, bard.SongRemainingMs);
        Assert.Equal(0, bard.Repertoire);      // 换歌把诗心归零（真机语义：换歌就是重新开始）
    }

    // 失败路径一个字段都不改：未声明的动作是最省事的一次失败（连目标都不用铺）。
    // 逐字段比 `record struct` 的相等——只比某一项的话，"失败时把别的项改了"会溜过去。
    [Fact]
    public void AFailedSubmissionLeavesTheGaugeUntouched()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(3559) with {
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.WanderersMinuet, 45_000)],
        });
        world.SetGauge(NoSongGauge);
        Assert.True(world.TryReadGauge(out var before));

        var result = world.TryUseAction(999_999, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1));

        Assert.False(result.Succeeded);
        Assert.True(world.TryReadGauge(out var after));
        Assert.Equal(before, after);
    }

    // 钳制：灵魂之声的已知内容上限是 100（官方职业技能表 Apex Arrow 的灵魂之声条 0..100）。
    // 不钳的话推演里会出现真机上不可能出现的读数——发布器不会因此丢帧（它只查结构），
    // 但"模拟出来的世界"与"真机能给出的世界"就不再是同一个范围了。
    [Fact]
    public void GaugeEffectsClampToTheKnownContentRange()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(3558) with {
            GaugeEffects = [BardGaugeEffects.AddSoulVoice(+1000)],
        });
        world.SetGauge(RichGauge);                      // 灵魂之声 90

        Assert.True(world.TryUseAction(3558, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);

        Assert.Equal(100, ReadBard(world).SoulVoice);   // 钳到上限，不是 1090
    }

    // 诗心的内容上限按歌分：军神 4 档（官方 "Can be stacked up to 4 times"），放浪神 3 档。
    // 两个钳制是两个可能各自写错的地方——这里的 3 一旦照着宿主那条同样写错的判定抄，
    // 世界就永远造不出"诗心 = 4"这个真机上必然出现的样本。
    [Fact]
    public void PaeonRepertoireAccumulationClampsAtFour()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(3558) with {
            GaugeEffects = [BardGaugeEffects.AddRepertoire(+9)],
        });
        world.SetGauge(PaeonGauge);                     // 军神，诗心 2

        Assert.True(world.TryUseAction(3558, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);

        Assert.Equal(4, ReadBard(world).Repertoire);
    }

    // 放浪神的小步舞曲的诗心是 Pitch Perfect 的档数，上限 3，不是军神的 4。
    [Fact]
    public void MinuetRepertoireAccumulationClampsAtThree()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(3558) with {
            GaugeEffects = [BardGaugeEffects.AddRepertoire(+9)],
        });
        world.SetGauge(SongUp30s);                      // 放浪神，诗心 2

        Assert.True(world.TryUseAction(3558, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);

        Assert.Equal(3, ReadBard(world).Repertoire);
    }

    // ── Task 3：量谱随虚拟时间演化 ───────────────────────────────────

    [Fact]
    public void SongTimerDecrementsAndKeepsTheSong()
    {
        var world = new SimulatedCombatWorld();
        world.SetGauge(SongUp30s);                      // Wanderer's Minuet，剩余 30_000
        world.Advance(10_000);

        var bard = ReadBard(world);
        Assert.Equal(BardSong.WanderersMinuet, bard.ActiveSong);
        Assert.Equal(20_000, bard.SongRemainingMs);
    }

    // 到期必须结束歌，而不是把剩余钳到 0 却仍报那首歌——后者会让推演里这首歌永远在生效，
    // 换歌的规则永远不触发，`--combat-run` 的"歌切换过"那条断言变成一条永远不成立的探针。
    [Fact]
    public void ExpiredSongEndsRatherThanLingeringAtZero()
    {
        var world = new SimulatedCombatWorld();
        world.SetGauge(SongUp30s);
        world.Advance(31_000);

        var bard = ReadBard(world);
        Assert.Equal(BardSong.None, bard.ActiveSong);
        Assert.Equal(0, bard.SongRemainingMs);          // 不是负数
        Assert.Equal(0, bard.Repertoire);               // 诗心回到无歌的取值
    }

    // 读时不补算：与其余演化步骤同一条口径——`Advance` 是唯一会改量谱的地方，光读几次不该让它动。
    [Fact]
    public void WithoutAdvancingTheGaugeDoesNotMove()
    {
        var world = new SimulatedCombatWorld();
        world.SetGauge(SongUp30s);
        Assert.True(world.TryReadGauge(out var before));

        _ = world.TryReadGauge(out _);
        _ = world.TryReadGauge(out _);

        Assert.True(world.TryReadGauge(out var after));
        Assert.Equal(before, after);
    }

    // 量谱不在身上（空槽位）时演化不抛，也不编一个量谱出来。
    [Fact]
    public void AdvancingWithoutAGaugeIsHarmless()
    {
        var world = new SimulatedCombatWorld();
        // 青魔法师是"游戏侧根本没有这个分区"的那一个，所以它的载荷槽位按构造为空。
        world.SetGauge(new JobGaugePayload(JobGaugeKind.BlueMage, 1, null));

        world.Advance(10_000);

        Assert.True(world.TryReadGauge(out var gauge));
        Assert.Null(gauge.Bard);
    }

    // ── 隔离：量谱状态归每个世界自己持有 ─────────────────────────────

    // 两个世界各自铺过一次量谱之后必须互不可见。世界的 `_gaugeModel` 在 `SetGauge` 之前是
    // `CreateDefault()` 造的那一份（归属于自己），`SetGauge` 只能换种类、不能换成共用实例——
    // 共用实例会让"同一 setup → 同一结果"在并行跑测试时不成立（表现为随机某条量谱用例翻红）。
    [Fact]
    public void TwoWorldsDoNotShareGaugeState()
    {
        var first = new SimulatedCombatWorld();
        first.SetGauge(RichGauge);                       // 灵魂之声 90
        var second = new SimulatedCombatWorld();
        second.SetGauge(NoSongGauge);                    // 灵魂之声 0

        Assert.True(first.TryReadGauge(out var after));
        Assert.Equal(90, after.Bard!.Value.SoulVoice);   // 不是 0
    }

    // 同一个世界反复 `SetGauge` 之间也不许串：第二条世界的构造与演化不该改动第一条。
    [Fact]
    public void SetGaugeTwiceOnOneWorldDoesNotLeakForward()
    {
        var world = new SimulatedCombatWorld();
        world.SetGauge(RichGauge);
        world.SetGauge(SongUp30s);                       // 切到灵魂之声 50 的另一份

        var other = new SimulatedCombatWorld();
        other.SetGauge(RichGauge);
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.Equal(50, gauge.Bard!.Value.SoulVoice);   // 仍是自己那份，不是 other 的 90

        // 构造第三个世界不该影响前两个中的任何一个。
        _ = new SimulatedCombatWorld();
        Assert.True(world.TryReadGauge(out var again));
        Assert.Equal(50, again.Bard!.Value.SoulVoice);
    }

    // ── 夹具 ─────────────────────────────────────────────────────────
    //
    // 与 `SimulatedActionTableTests` 里那批同形（那边定义一次供它自己用），这里的用例独立于那边的
    // 状态施加主题，所以自带一份。刻意让"有歌那一份"与世界的 `DefaultGauge` 逐字段不同
    // ——默认是 Wanderer's Minuet / 30_000 / 诗心 2 / 灵魂之声 80，夹具若与它相同，
    // 断言就分不出"场景铺过"与"世界本来就是"。

    private static readonly JobGaugePayload NoSongGauge =
        new(JobGaugeKind.Bard, 1, default(BardGauge));                 // 无歌 / 0 / 0

    private static readonly JobGaugePayload SongUp30s =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 30_000, 2, 50,
            BardCoda.None, BardCoda.None, BardCoda.None));             // 放浪神 / 30_000 / 诗心 2 / 灵魂之声 50

    private static readonly JobGaugePayload PaeonGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.ArmysPaeon, 30_000, 2, 50,
            BardCoda.None, BardCoda.None, BardCoda.None));             // 军神 / 30_000 / 诗心 2 / 灵魂之声 50

    private static readonly JobGaugePayload RichGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 30_000, 1, 90,
            BardCoda.None, BardCoda.None, BardCoda.None));             // 灵魂之声 90：接近上限，用来钉钳制

    // `BardGauge` 是 Nullable<BardGauge> 的槽位，读它一律先判非空（与 ACR 侧 `frame.JobGauge?.Bard is { }`
    // 同口径）。判不出来就当场抛——本文件所有用例铺的都是诗人量谱，读不到说明世界那边坏了。
    private static BardGauge ReadBard(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.NotNull(gauge.Bard);
        return gauge.Bard!.Value;
    }
}
