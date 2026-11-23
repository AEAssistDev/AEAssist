using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;
using Xunit;
using MemApiActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 量谱累积规则相关测试（量谱与 120 秒推演变更 Task 4）。
//
// 累积规则是环境的声明，不是某个技能的属性：真机上"歌生效期间每打一个武器技能攒灵魂之声"是一条规则。
// 因此这一组用例全部自己声明一条规则，而不去查 `BardDefaults`——内容层的数据由
// `SimulatedBardEffectDataTests` 那一组单独钉。
public class SimulatedGaugeRuleTests
{
    // 这条钉的是顺序：累积的条件要用"本动作自身效果施加之后"的量谱判定，
    // 否则唱第一首歌的那个 GCD 吃不到累积，此后每一拍都差一——而那是最难从读数上看出来的那种错。
    [Fact]
    public void TheGcdThatStartsTheSongAlsoAccumulates()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(3559) with {
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.WanderersMinuet, 45_000)],
        });
        world.DeclareGaugeRules(new SimulatedGaugeRule(
            SimulatedActionCondition.SongActive(),
            SimulatedActionKind.Gcd,
            BardGaugeEffects.AddRepertoire(+1)));
        world.SetEntities([Dummy(7)]);
        world.SetGauge(NoSongGauge);

        Assert.True(world.TryUseAction(3559, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        Assert.Equal(1, ReadBard(world).Repertoire);    // 不是 0
    }

    // 条件不成立时不累积：无歌却攒灵魂之声会让量谱与真机行为相反，而 120 秒推演的计数基线也会从此不可信。
    [Fact]
    public void AccumulationRequiresItsCondition()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(98));
        world.DeclareGaugeRules(new SimulatedGaugeRule(
            SimulatedActionCondition.SongActive(),
            SimulatedActionKind.Gcd,
            BardGaugeEffects.AddSoulVoice(+5)));
        world.SetEntities([Dummy(7)]);
        world.SetGauge(NoSongGauge);

        Assert.True(world.TryUseAction(98, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        Assert.Equal(0, ReadBard(world).SoulVoice);
    }

    // 只声明了 GCD 的规则不该被 oGCD 触发。触发类别比的是声明里的那一份（`spec.Kind`），
    // 不是调用方传进来的那一位——"这个动作是 GCD 还是 oGCD"由技能表定义。
    [Fact]
    public void ARuleOnlyFiresForItsTriggerKind()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Ogcd(3558));
        world.DeclareGaugeRules(new SimulatedGaugeRule(
            SimulatedActionCondition.SongActive(),
            SimulatedActionKind.Gcd,
            BardGaugeEffects.AddSoulVoice(+5)));
        world.SetGauge(SongUp30s);                      // 有歌，条件成立；发声的是 oGCD

        Assert.True(world.TryUseAction(3558, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(1)).Succeeded);

        Assert.Equal(SongUp30s.Bard!.Value.SoulVoice, ReadBard(world).SoulVoice);
    }

    // 同一类别的规则可以有多条，逐条施加。诗心那条规则自己会把灵魂之声抬 5：量谱模型按官方
    // Soul Voice 特性在"获得诗心"时加灵魂之声（`GrantRepertoire`），所以这里看到 50 + 5（诗心）+ 5（第二条规则）
    // = 60。歌里每 GCD +5 不能叠在这个模型上，否则双记。
    [Fact]
    public void EveryMatchingRuleApplies()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(98));
        world.DeclareGaugeRules(
            new SimulatedGaugeRule(SimulatedActionCondition.SongActive(), SimulatedActionKind.Gcd,
                BardGaugeEffects.AddRepertoire(+1)),
            new SimulatedGaugeRule(SimulatedActionCondition.SongActive(), SimulatedActionKind.Gcd,
                BardGaugeEffects.AddSoulVoice(+5)));
        world.SetEntities([Dummy(7)]);
        world.SetGauge(SongUp30s);                      // 诗心 2 / 灵魂之声 50

        Assert.True(world.TryUseAction(98, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        var bard = ReadBard(world);
        Assert.Equal(3, bard.Repertoire);
        Assert.Equal(60, bard.SoulVoice);
    }

    // 累积同样钳住上限：从接近上限的初值出发声明一个必然越界的增量，量谱必须仍然可用（不是 1095）。
    [Fact]
    public void AccumulationCannotPushTheGaugeOutOfRange()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(98));
        world.DeclareGaugeRules(new SimulatedGaugeRule(
            SimulatedActionCondition.SongActive(),
            SimulatedActionKind.Gcd,
            BardGaugeEffects.AddSoulVoice(+1000)));
        world.SetEntities([Dummy(7)]);
        world.SetGauge(RichGauge);                      // 灵魂之声 90

        Assert.True(world.TryUseAction(98, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        Assert.Equal(100, ReadBard(world).SoulVoice);
    }

    // 规则是 setup 阶段的声明：`Reset()` 要连它一起清（与技能表、复唱同一口径，
    // 否则"同一个 setup → 同一起点"在规则这一层就不成立）。
    [Fact]
    public void ResetClearsTheDeclaredRules()
    {
        var world = new SimulatedCombatWorld();
        world.Declare(SimulatedActionSpec.Gcd(98));
        world.DeclareGaugeRules(new SimulatedGaugeRule(
            SimulatedActionCondition.SongActive(),
            SimulatedActionKind.Gcd,
            BardGaugeEffects.AddSoulVoice(+5)));
        world.Reset();
        world.Declare(SimulatedActionSpec.Gcd(98));
        world.SetEntities([Dummy(7)]);
        world.SetGauge(SongUp30s);

        Assert.True(world.TryUseAction(98, MemApiActionKind.Action, ResolvedActionTarget.ForObjectId(7)).Succeeded);

        Assert.Equal(SongUp30s.Bard!.Value.SoulVoice, ReadBard(world).SoulVoice);
    }

    // ── 夹具 ─────────────────────────────────────────────────────────
    // 与 `SimulatedGaugeEffectTests` 同形（那边同一条注释写了理由）：刻意与世界默认量谱逐字段不同。
    private static readonly JobGaugePayload NoSongGauge =
        new(JobGaugeKind.Bard, 1, default(BardGauge));

    private static readonly JobGaugePayload SongUp30s =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 30_000, 2, 50,
            BardCoda.None, BardCoda.None, BardCoda.None));

    private static readonly JobGaugePayload RichGauge =
        new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.WanderersMinuet, 30_000, 1, 90,
            BardCoda.None, BardCoda.None, BardCoda.None));

    // 一个可打的目标：敌对、可选中、没死、有血量。照 `SimulatedActionTableTests.Dummy` 的形状——
    // 裸世界里目标 7 没有实体，提交给 `ForObjectId(7)` 的用例必须先铺上。
    private static SimEntity Dummy(ulong objectId, uint hp = 10_000) =>
        new(new EntitySnapshot(objectId, 1, CombatEntityCategory.Hostile, Vector3.Zero, 1, 0, null, null, null, null,
            true, true, false, true, hp, hp, null, null, null), "Training Dummy");

    private static BardGauge ReadBard(SimulatedCombatWorld world)
    {
        Assert.True(world.TryReadGauge(out var gauge));
        Assert.NotNull(gauge.Bard);
        return gauge.Bard!.Value;
    }
}
