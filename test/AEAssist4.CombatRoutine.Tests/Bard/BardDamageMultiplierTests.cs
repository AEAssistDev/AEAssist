using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 增伤倍率的口径网：<see cref="BardDamageModel.CurrentMultiplier"/> 是 DoT 快照**唯一**读的那个乘区。
///
/// <para>
/// 为什么只钉这一个函数：它回答的是"这一发 DoT 挂上去时世界锁了什么"，不是"这一发值多少威力"——
/// 后者由 L1 的闭式收益算术（`BardExpectedGain`）与 KPI 的原始威力账各算各的，不再经过一个
/// 手写的期望伤害表。所以这里的断言只有两类：乘区叠对、以及**不该进这个乘区的量没进来**。
/// </para>
/// </summary>
public class BardDamageMultiplierTests
{
    // 倍率叠乘与夹取：三个状态各自的乘积，且"加一个 buff 不会降低倍率"。
    [Fact]
    public void TheMultiplierStacksAndClamps()
    {
        var none = State();
        var raging = State(ragingMs: 15_000);
        var ragingSupport = State(ragingMs: 15_000, party: true);
        var full = State(ragingMs: 15_000, party: true, finaleMs: 15_000, finaleStacks: 3, potion: true);

        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(in none), 4);
        Assert.Equal(1.15f, BardDamageModel.CurrentMultiplier(in raging), 4);
        Assert.Equal(1.15f * 1.15f, BardDamageModel.CurrentMultiplier(in ragingSupport), 4);
        // 1.15 × 1.15 × 1.06 × 1.10 = 1.5427（世界表里能叠出来的最高一档）。
        Assert.Equal(1.15f * 1.15f * 1.06f * 1.10f, BardDamageModel.CurrentMultiplier(in full), 4);

        // 单调：每加一条都不降；且永远夹在 [1, 2]。
        var previous = 0f;
        foreach (var value in new[]
                 {
                     BardDamageModel.CurrentMultiplier(in none),
                     BardDamageModel.CurrentMultiplier(in raging),
                     BardDamageModel.CurrentMultiplier(in ragingSupport),
                     BardDamageModel.CurrentMultiplier(in full),
                 })
        {
            Assert.True(value >= previous, $"倍率不该随 buff 增加而下降：{previous} → {value}");
            Assert.InRange(value, 1f, 2f);
            previous = value;
        }

        // 光明神"状态在但层数 0"按没有处理（不留下 1.0 的空乘，也不放大）。
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(State(finaleMs: 15_000, finaleStacks: 0)), 4);
    }

    // DoT 快照锁的是**世界表的增伤乘区**，不含战斗之声与三首歌的率增益：
    // 两者混在一起会让"刷新 DoT 值不值"整体偏一点，而读数上只表现为"刷早/刷晚"。
    [Fact]
    public void CurrentMultiplierStaysTheWorldDamageTable()
    {
        var plain = State();
        var voice = State(voiceMs: 20_000);
        var song = State(song: BardSong.WanderersMinuet, songMs: 30_000);

        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(in plain), 4);
        // 战斗之声与世界表无关（它在世界的发动率修饰里，不在增伤修饰里）。
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(in voice), 4);
        // 放浪神只有率增益；贤者的 ×1.01 仍按原口径排除在快照乘区之外。
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(in song), 4);
    }

    // 完美音调按层数取档：L1 的换歌清算与 DoT 门都读这一个函数，档位不能只在一处对。
    [Theory]
    [InlineData(0, 0f)]
    [InlineData(1, 100f)]
    [InlineData(2, 220f)]
    [InlineData(3, 360f)]
    [InlineData(4, 360f)]
    public void PitchPerfectPotencyFollowsTheStackTable(int repertoire, float expected) =>
        Assert.Equal(expected, BardDamageModel.PitchPerfectPotency(repertoire));

    private static BardState State(
        long ragingMs = 0, long voiceMs = 0, long finaleMs = 0, int finaleStacks = 0,
        bool potion = false, bool party = false, BardSong song = BardSong.None, long songMs = 0) =>
        new(NowMs: 0,
            ElapsedMs: 0,
            Song: song,
            SongRemainingMs: songMs,
            Repertoire: 0,
            SoulVoice: 0,
            CodaCount: 0,
            CausticRemainingMs: 0,
            StormRemainingMs: 0,
            RagingRemainingMs: ragingMs,
            BattleVoiceRemainingMs: voiceMs,
            RadiantFinaleRemainingMs: finaleMs,
            RadiantFinaleStacks: finaleStacks,
            HasHawksEye: false,
            HasBarrage: false,
            HasBlastReady: false,
            HasResonantReady: false,
            HasEncoreReady: false,
            EncoreStacks: 0,
            HostileCount: 1,
            Threat: 0f,
            PlayerHpPercent: 100,
            PartyMinHpPercent: 100,
            GcdRemainingMs: 0,
            RemainingWeaveCapacity: 4,
            InCombat: true)
        {
            HasPotionBuff = potion,
            PartyBuffActive = party,
        };
}
