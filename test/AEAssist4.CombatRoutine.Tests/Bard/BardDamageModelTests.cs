using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Training;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 模型-世界一致性网：
/// <see cref="BardDamageModel.ExpectedDamage"/> 对世界伤害的预言逐动作钉住。
///
/// <para>
/// 两层：
/// </para>
/// <list type="number">
/// <item>纯函数层：倍率叠乘与夹取、每条动作的定性（DoT 在窗内更贵、绝峰箭随灵魂之声单调、
/// 歌的机会成本随剩余时长上升、纷乱箭只在有纷争箭时 840）、以及两条 DoT 口径之间的恒等式。</item>
/// <item>世界一致性层：用 `TrainingWorld` 的跑道铺三个代表性状态，对每条动作单独打一发，
/// 读世界实际 `TotalExpectedDamage + RemainingDotExpectedDamage` 的增量，与模型预言的比值比。</item>
/// </list>
///
/// <para>
/// 比较对象（不含糊的定义）：每个状态先用爆发射击标定一个公共因子
/// <c>K = Δ(BurstShot) / D(BurstShot)</c>——它就是"信念 × E[暴击] × E[直击]"，与增伤倍率无关，
/// 所以拿掉它之后剩下的全是模型误差：
/// </para>
/// <code>
/// error(a) = Δ(a) / (K × D(a)) − 1
/// </code>
/// <para>
/// 两道硬门：
/// </para>
/// <list type="bullet">
/// <item>逐动作预言误差 ≤ 2.5 %（对每个 `D(a) &gt; 0` 的动作）。取 2.5 % 而不是 5 %，是因为
/// 任意两条动作的比值误差 ≤ `(1 + 2.5 %) / (1 − 2.5 %) − 1 ≈ 5.1 %`，即"逐动作 2.5 %"已经蕴含
/// "两两比值 ≤ 5 %"。</item>
/// <item>排序一致 100 %，但定义域排除世界的平手：只对 `Δ(a)/Δ(b) ≥ 1.10` 的配对要求
/// `D(a) &gt; D(b)`。这不是放水：两条动作的世界值只差 1 % 时，"排序 100 %"与"比值 ≤ 5 %"
/// 在算术上不可能同时成立（任意 5 % 容差都会在 1 % 的间隔上翻序）。</item>
/// </list>
///
/// <para>
/// 变异对照（确认门会失败）：把 `BattleVoice` 的 `0.20f` 临时改成 `0.10f`，
/// `TheModelMatchesTheWorld` 当场红：
/// `S0 无 buff：battle-voice 的预言误差 100.000% 超过 ±2.5%（模型 44，世界 89.76，K 1.02）`；
/// 改回 `0.20f` 后 14 条全绿。把 `RagingStrikes` 的 1.15 改成 1.05 同样会红（模型 88 / 世界 269.28）。
/// 不要在没有重跑这两条变异对照的情况下相信这组门——一组从不失败的断言等于没有断言。
/// </para>
///
/// <para>
/// 探针的口径说明（为什么这些数是这么铺的）：
/// </para>
/// <list type="bullet">
/// <item>读取窗口的 M 必须恒定：爆发开关与歌的价值是"窗内增量"，模型用 `M_now × 窗内 GCD 数`。
/// 所以 S1/S2 的 20 秒臂整个落在支援窗 `[5 000, 25 000)` 里（从 5 700 / 6 300 起，8 发 GCD 最晚
/// 23 200 / 23 800），S0 与歌臂则用"没有支援窗"的平手世界（`SimulatedPartySpec.CycleMs = 0`）
/// ——45 秒的歌臂只能这样量。</item>
/// <item>DoT 相位钉在 0：世界的跳数走目标身上一条全局 3 秒时钟，模型看不到相位；探针把所有推进
/// 都凑成 3 000 的整数倍，于是世界跳数 = `floor(remaining/3000)` = 模型的
/// <see cref="BardDotValuation.TicksLeftForDamage"/>，这一项逐位可对账。</item>
/// <item>状态用真实提交铺（猛者/光明神/药水真的交一遍），只有 proc 与量谱直接铺
/// （`SetStatuses` / `SetGauge`）：那两样是"手上有什么"的场面设定，不是伤害路径，
/// 而且真的去凑（打三次武器技能等鹰眼）会把时钟推得离窗口太远。</item>
/// <item>军神不进世界门（报告里打在 `excluded:` 行）：世界的歌会自己攒诗心
/// （`BardGaugeModel.JudgeRepertoire`，歌自己的 3 秒计时器），军神的 4 %/层 GCD 加速于是真的把 45 秒里的 GCD 数
/// 从 18 推到 21——那是 2.5 秒网格该算的东西，当前 GCD 只有 2 500 ms 一档。
/// 它的 +0.75 % 直击率与换歌账仍在纯函数层钉着。</item>
/// </list>
/// </summary>
public class BardDamageModelTests
{
    // catalog 里的规范 id（与 `BardActions.Defs` 同一份事实；`ProbeIdsMatchTheCatalog` 钉着这层对应）。
    private const uint BurstShot = 16495;
    private const uint RefulgentArrow = 7409;
    private const uint CausticBite = 7406;
    private const uint Stormbite = 7407;
    private const uint IronJaws = 3560;
    private const uint ApexArrow = 16496;
    private const uint BlastArrow = 25784;
    private const uint ResonantArrow = 36976;
    private const uint RadiantEncore = 36977;
    private const uint Ladonsbite = 25783;
    private const uint Shadowbite = 16494;
    private const uint RagingStrikes = 101;
    private const uint BattleVoice = 118;
    private const uint RadiantFinale = 25785;
    private const uint Barrage = 107;
    private const uint EmpyrealArrow = 3558;
    private const uint HeartbreakShot = 36975;
    private const uint RainOfDeath = 117;
    private const uint Sidewinder = 3562;
    private const uint PitchPerfect = 7404;
    private const uint WanderersMinuet = 3559;
    private const uint MagesBallad = 114;
    private const uint ArmysPaeon = 116;
    private const uint Troubadour = 7405;
    private const uint NaturesMinne = 7408;
    private const uint WardensPaean = 3561;
    private const uint SecondWind = 7541;
    private const uint ArmsLength = 7548;
    private const uint PotionItemId = SimulatedActionSpecs.BardPotionItemId;

    private const ulong Dummy = TrainingWorld.MainTargetObjectId;
    private const ulong Self = TrainingWorld.PartyMemberObjectId;

    // 探针推进粒度：与世界「GCD 好了就打」的提交检测同频（2 500 是它的整数倍）。
    private const int StepMs = 100;

    // 逐动作预言误差的硬门（见类注释：2.5 % 蕴含两两比值 ≤ 5 %）。
    private const double PredictionTolerance = 0.025;

    // 排序门的"世界平手"门槛：世界比值小于它的一对不参与排序断言。
    private const double OrderingSeparation = 1.10;

    private readonly ITestOutputHelper _output;

    static BardDamageModelTests() => TrainingWorld.Configure(allowResearch: true);

    public BardDamageModelTests(ITestOutputHelper output) => _output = output;

    // ── 纯函数层 ────────────────────────────────────────────────────────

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

    // **同一条 buff 必须只有一个答案**（handoff §40.9-1 的验收条件）。
    //
    // 战斗之声自己那一发说"窗内每发多打 5 %"（`ExpectedDamage(BattleVoice)` 除以窗内总威力），
    // 那么挂上它之后**每一发**的期望伤害也必须真的高 5 %。两条通道各算一遍时，前者有、
    // 后者没有——症状是"爆发开了，可模型认为前后一样值"，而任何单条断言都看不出来。
    [Fact]
    public void BattleVoicePaysTheSameInBothChannels()
    {
        var without = State();
        var with = State(voiceMs: 20_000);
        var schedule = BardWindowSchedule.FromState(in without);

        var mWithout = BardDamageModel.ExpectedMultiplier(in without);
        var mWith = BardDamageModel.ExpectedMultiplier(in with);

        // 通道一：每一发的期望伤害涨了多少（相对）。
        var perHitGain = (mWith / mWithout) - 1f;
        // 通道二：开关自己那一发说的"窗内增量"折成相对比例。
        var windowGain = BardDamageModel.ExpectedDamage(in without, BardAction.BattleVoice)
                         / (mWithout * schedule.WindowPotency);

        Assert.Equal(perHitGain, windowGain, 4);
        // 裸装面板（5 % 暴击 / 0 % 直击）下它恰好是 +20 % × (1.25 − 1) = +5 %。
        Assert.Equal(0.05f, perHitGain, 4);
    }

    // 三首歌的增益同样两条通道一致：贤者是伤害 ×1.01，放浪神/军神改的是发动率。
    [Theory]
    [InlineData(BardSong.MagesBallad, 0.01f)]
    [InlineData(BardSong.WanderersMinuet, 0.02f * 0.4f / 1.02f)]
    [InlineData(BardSong.ArmysPaeon, 0.03f * 0.25f)]
    public void SongBuffsRaiseTheExpectedDamageByTheirPublishedShare(BardSong song, float expected)
    {
        var without = State();
        var with = State(song: song, songMs: 30_000);

        var gain = (BardDamageModel.ExpectedMultiplier(in with)
                    / BardDamageModel.ExpectedMultiplier(in without)) - 1f;

        Assert.Equal(expected, gain, 4);
        // 通道二：`SwitchValue` 的 `RelativeGain` 报的就是同一个数。
        Assert.Equal(expected, BardSongCoverage.RelativeGain(song), 4);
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
        // 战斗之声与世界表无关（它在 `_rateModifiers` 里，不在 `_damageModifiers` 里）。
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(in voice), 4);
        // 放浪神只有率增益；贤者的 ×1.01 仍按原口径排除在快照乘区之外。
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(in song), 4);

        // 但定价通道必须看见它们。
        Assert.True(BardDamageModel.ExpectedMultiplier(in voice) > 1f);
        Assert.True(BardDamageModel.ExpectedMultiplier(in song) > 1f);
    }

    // 28 条动作全部有值，且两条通道不是同一个函数换了个名字（至少 20 条不相等）。
    [Fact]
    public void EveryCatalogActionHasAValueAndTheChannelIsNew()
    {
        Assert.Equal(28, Enum.GetValues<BardAction>().Length);
        Assert.Equal(28, BardActions.Defs.Length);

        var state = State(causticMs: 20_000, stormMs: 20_000, soulVoice: 80, repertoire: 2, hostileCount: 2,
            codas: 2, encoreStacks: 2, song: BardSong.WanderersMinuet, songMs: 30_000);
        var differing = 0;
        foreach (var action in Enum.GetValues<BardAction>())
        {
            var damage = BardDamageModel.ExpectedDamage(in state, action);
            Assert.True(float.IsFinite(damage), $"{Key(action)} 的伤害值不是有限数：{damage}");
            // 伤害通道的口径是"这次出手的边际价值"，允许为负：往更好的快照里重拍 DoT 是亏的；
            // 换歌也是（当前歌剩下的覆盖比新歌多）。所以只有"纯直伤/资源"那几条断言非负。
            if (action is not (BardAction.IronJaws or BardAction.CausticBite or BardAction.Stormbite
                or BardAction.WanderersMinuet or BardAction.MagesBallad or BardAction.ArmysPaeon))
                Assert.True(damage >= 0f, $"{Key(action)} 的伤害值不该为负：{damage}");
        }

        // 与旧通道（`ExpectedPotency`，等价威力口径）比：两条通道必须真的不同。
        // 拿有倍率的状态比（M = 1.3225）：无 buff 时两者的直伤项本来就相等（都是 220），
        // 那样比不出"这是新的一条通道"。
        var observation = Observe(RagingWindowStage());
        foreach (var action in Enum.GetValues<BardAction>())
        {
            var old = observation.View(action).Potency;
            var fresh = BardDamageModel.ExpectedDamage(observation.State, action);
            if (Math.Abs(old - fresh) > 1e-3f)
                differing++;
        }

        Assert.True(differing >= 20, $"新通道与 ExpectedPotency 只差 {differing} 条动作，这不像是新的一条通道");
    }

    // `ExpectedPotency` 的 28 个值逐位不变：P1 一个字都不该动线上口径。
    // 谁把新算式接进旧函数，这条立刻红。状态 = 无 buff / 无 DoT / 无歌 / 灵魂之声 0 / 诗心 0 / 无 proc。
    [Fact]
    public void TheLegacyExpectedPotencyTableIsUnchanged()
    {
        float[] expected =
        [
            220f, 280f, 450f, 475f, 100f, 140f, 700f, 640f, 700f, 140f, 200f, 750f, 400f, 250f,
            560f, 260f, 180f, 100f, 400f, 100f, 500f, 480f, 460f, 0f, 0f, 0f, 0f, 0f,
        ];

        var observation = Observe(NoBuffStage());
        for (var index = 0; index < expected.Length; index++)
        {
            var action = (BardAction)index;
            Assert.Equal(expected[index], observation.View(action).Potency, 3);
        }
    }

    // DoT 在窗内更贵：M 越高这一发越贵；旧快照越好它越不值。
    // P2fix 起伤害通道与等价威力口径同源（都含 `−(15 − n)` 那条重挂基线），所以窗外 M = M_old
    // 时伶牙俐齿恰为 100·M，打不过 220 的填充——这正是 P1 留下的"伤害通道恒高于填充"缺口的收口。
    [Fact]
    public void DotRefreshIsWorthMoreInsideTheWindow()
    {
        // M 越高越贵（旧快照固定 1.0，剩 4 跳）。
        var previous = 0f;
        foreach (var (expectedMultiplier, state) in new (float, BardState)[]
                 {
                     (1f, State(causticMs: 12_000, stormMs: 12_000)),
                     (1.15f, State(causticMs: 12_000, stormMs: 12_000, ragingMs: 15_000)),
                     (1.3225f, State(causticMs: 12_000, stormMs: 12_000, ragingMs: 15_000, party: true)),
                     (1.542f, State(causticMs: 12_000, stormMs: 12_000, ragingMs: 15_000, party: true,
                         finaleMs: 15_000, finaleStacks: 3, potion: true)),
                 })
        {
            Assert.Equal(expectedMultiplier, BardDamageModel.CurrentMultiplier(state), 3);
            var jaws = BardDamageModel.ExpectedDamage(state, BardAction.IronJaws);
            Assert.True(jaws > previous, $"倍率越高伶牙俐齿越贵：{previous} → {jaws}");
            previous = jaws;
        }

        // 旧快照越好越不值（当前倍率固定 1.3225、剩 4 跳）。
        var betterSnapshot = 0f;
        foreach (var old in new[] { 1.5427f, 1.3225f, 1.15f, 1f })
        {
            var state = State(causticMs: 12_000, stormMs: 12_000, ragingMs: 15_000, party: true,
                mCausticOld: old, mStormOld: old);
            var jaws = BardDamageModel.ExpectedDamage(state, BardAction.IronJaws);
            Assert.True(jaws > betterSnapshot, $"旧快照越差越该刷：{betterSnapshot} → {jaws}");
            betterSnapshot = jaws;
        }

        // 两条口径在这里合流：窗外 M = M_old = 1、剩 4 跳时伤害通道也只给 100（打不过 220）。
        // P2fix 之前它给 595——因为"12 秒后到期还得重挂"这件事不在它里面，于是模型臂 `iron-jaws 9 → 36`。
        var flatState = State(causticMs: 12_000, stormMs: 12_000);
        var damage = BardDamageModel.ExpectedDamage(flatState, BardAction.IronJaws);
        var equivalent = BardDotValuation.RefreshEquivalentPotency(4, 4, 1f, 1f, 1f);
        Assert.Equal(equivalent, damage, 3);
        Assert.True(damage < BardDamageModel.ExpectedDamage(flatState, BardAction.BurstShot),
            $"窗外刷新必须打不过填充（重挂基线已计入）：{damage} vs 220");
        Assert.True(equivalent < 220f, $"等价威力口径里窗外刷新打不过填充：{equivalent}");
    }

    // 两个性质自检：
    //   * `M = M_old = 1`（窗前/无 buff 的常态）时伶牙俐齿 = `100·M`——它不是一个"白赚"的 GCD；
    //   * `M / M_old = 1.5`、`n = 11` 时 = 487.5（对应等价威力 325，正好比 220 的填充高 105）。
    [Fact]
    public void IronJawsPaysTheReapplyBaseline()
    {
        // 1) M = M_old = 1：两条 DoT 都满覆盖时它退化成 100。
        var flat = State(causticMs: 45_000, stormMs: 45_000);
        Assert.Equal(100f, BardDamageModel.ExpectedDamage(flat, BardAction.IronJaws), 3);

        // 2) M = 1.5、M_old = 1、n = 11：100×1.5 + 45×[15×1.5 − 11 − 4] = 487.5。
        //    倍率用 `ExpectedDamageAtMultiplier` 直接代入——世界表里叠不出 1.5 这个倍率
        //    （1.15 / 1.06 / 1.15 / 1.10 的乘积是 1.15 / 1.265 / 1.3225 / 1.402 / 1.5427），
        //    而这条性质要钉的是公式而不是某个可达状态。
        var dotState = State(causticMs: 33_000, stormMs: 33_000, mCausticOld: 1f, mStormOld: 1f);
        Assert.Equal(11, BardDotValuation.TicksLeftForDamage(dotState.CausticRemainingMs));
        Assert.Equal(1f, BardDamageModel.CurrentMultiplier(in dotState), 4);
        Assert.Equal(487.5f, BardDamageModel.ExpectedDamageAtMultiplier(in dotState, BardAction.IronJaws, 1.5f), 2);

        // 3) 与等价威力口径的恒等式：`D = M × RefreshEquivalentPotency(n, n, M, M_old, M_old)`。
        Assert.Equal(
            1.5f * BardDotValuation.RefreshEquivalentPotency(11, 11, 1.5f, 1f, 1f),
            BardDamageModel.ExpectedDamageAtMultiplier(in dotState, BardAction.IronJaws, 1.5f), 2);
        // 等价威力 325 = 比 220 的填充高 105（计划里那张手算表的结论）。
        Assert.Equal(325f, BardDotValuation.RefreshEquivalentPotency(11, 11, 1.5f, 1f, 1f), 3);

        // 4) 世界口径 = 决策口径 + 重挂基线（`DotReapplyBaseline`）：这一条让世界一致性门仍可对账。
        var world = BardDamageModel.ExpectedDamageAtMultiplier(in dotState, BardAction.IronJaws, 1.5f)
                    + BardDamageModel.DotReapplyBaseline(in dotState, BardAction.IronJaws);
        Assert.Equal(100f * 1.5f + (45f * ((15f * 1.5f) - (11f * 1f))), world, 2);
    }

    // 施加型两条 DoT 也走同一口径：在场 = 本体 + 重挂基线后的刷新增益；不在场仍是"重新铺满 15 跳"。
    [Fact]
    public void TheDotAppliersPriceTheReapplyBaseline()
    {
        // 在场、M = M_old = 1、n = 11：烈毒咬箭 = 150 + 20×(15 − 11 − 4) = 150，狂风蚀箭 = 100 + 25×0 = 100。
        var present = State(causticMs: 33_000, stormMs: 33_000);
        Assert.Equal(150f, BardDamageModel.ExpectedDamage(in present, BardAction.CausticBite), 3);
        Assert.Equal(100f, BardDamageModel.ExpectedDamage(in present, BardAction.Stormbite), 3);

        // 不在场：重新铺满 15 跳（450 / 475），与 P1 之前逐位相同。
        var absent = State();
        Assert.Equal(450f, BardDamageModel.ExpectedDamage(in absent, BardAction.CausticBite), 3);
        Assert.Equal(475f, BardDamageModel.ExpectedDamage(in absent, BardAction.Stormbite), 3);

        // 世界口径 = 决策口径 + 基线；不在场时基线为 0（两条通道在"重新铺"上本来就一致）。
        Assert.Equal(
            450f,
            BardDamageModel.ExpectedDamage(in absent, BardAction.CausticBite)
            + BardDamageModel.DotReapplyBaseline(in absent, BardAction.CausticBite), 3);
        Assert.Equal(
            150f + (20f * (15f - 11f)),
            BardDamageModel.ExpectedDamage(in present, BardAction.CausticBite)
            + BardDamageModel.DotReapplyBaseline(in present, BardAction.CausticBite), 3);
    }

    // P2fix 修正 2：团辅的队伍增量权重 θ 只乘给那五个 `PartyWide` 动作，且只乘在目标口径上。
    // 名单来自技能表：战斗之声 141、光明神 2964、三首歌 2216/2217/2218；猛者 125 与药水 49 是自身。
    [Fact]
    public void PartyBuffActionsCarryTheObjectiveWeight()
    {
        // P3：θ 从 P2fix 的 0.35 改成 2.0（队伍 / 自身的量级下界，理由见 `BardTuning.PartyBuffWeight`）。
        // 它是收益参数的一维（`BardTuning`），不是 `BardDamageModel` 里的常量。
        Assert.Equal(2.0f, BardTuning.Prior.PartyBuffWeight, 4);

        var tuning = BardTuning.Prior;
        var state = State(ragingMs: 15_000, codas: 3, song: BardSong.WanderersMinuet, songMs: 30_000, potion: true);
        var partyBuffs = new[]
        {
            BardAction.BattleVoice, BardAction.RadiantFinale,
            BardAction.WanderersMinuet, BardAction.MagesBallad, BardAction.ArmysPaeon,
        };
        foreach (var action in partyBuffs)
        {
            Assert.True(BardDamageModel.IsPartyBuffAction(action), $"{action} 应该在 `PartyWide` 名单里");
            Assert.Equal(
                BardDamageModel.ExpectedDamage(in state, action) * 3.0f,
                BardDamageModel.ObjectiveDamage(in state, action, in tuning), 3);
        }

        // 猛者 / 药水 / 其它动作不许乘：它们是自身倍率，队伍那 3 倍不在这里。
        foreach (var action in new[]
                 {
                     BardAction.RagingStrikes, BardAction.BurstShot, BardAction.Sidewinder,
                     BardAction.RadiantEncore, BardAction.Troubadour,
                 })
        {
            Assert.False(BardDamageModel.IsPartyBuffAction(action), $"{action} 不在 `PartyWide` 名单里");
            Assert.Equal(1f, BardDamageModel.PartyBuffFactor(action, in tuning), 4);
            Assert.Equal(
                BardDamageModel.ExpectedDamage(in state, action),
                BardDamageModel.ObjectiveDamage(in state, action, in tuning), 4);
        }

        // θ 是真的被读的：把这一维拉开，团辅动作的目标口径分按 (1 + θ) 变，非团辅动作不动。
        var higher = tuning with { PartyBuffWeight = 3.5f };
        Assert.Equal(
            BardDamageModel.ExpectedDamage(in state, BardAction.BattleVoice) * 4.5f,
            BardDamageModel.ObjectiveDamage(in state, BardAction.BattleVoice, in higher), 3);
        Assert.Equal(
            BardDamageModel.ObjectiveDamage(in state, BardAction.BurstShot, in tuning),
            BardDamageModel.ObjectiveDamage(in state, BardAction.BurstShot, in higher), 4);
    }

    // 快照比现在更好、而且剩得还多时，刷新是负收益：模型不夹 0（世界同样会给负的存量差）。
    [Fact]
    public void DotRefreshGoesNegativeWhenTheSnapshotIsBetter()
    {
        // 剩 14 跳（43 000 ms → floor(14.33) = 14），快照 1.54 而当前只有 1.0。
        var state = State(causticMs: 43_000, stormMs: 43_000, mCausticOld: 1.54f, mStormOld: 1.54f);
        var jaws = BardDamageModel.ExpectedDamage(in state, BardAction.IronJaws);
        // P2fix 的口径：本体 + Σ tick·[15·M − n·M_old − (15 − n)]（M = 1、n = 14、M_old = 1.54）。
        var expected = 100f + (BardDotValuation.CausticTickPotency + BardDotValuation.StormTickPotency)
            * (BardDotValuation.DotFullTicks - (14 * 1.54f) - (BardDotValuation.DotFullTicks - 14));
        Assert.Equal(expected, jaws, 3);
        Assert.True(jaws < 0f, $"往更好的快照里重拍必须是亏的（而且能亏到负）：{jaws}");
    }

    // 绝峰箭随灵魂之声严格单调，且两端是技能表的 140 / 700。
    [Fact]
    public void ApexArrowIsMonotoneInSoulVoice()
    {
        var previous = 0f;
        for (var soulVoice = 20; soulVoice <= 100; soulVoice++)
        {
            var value = BardDamageModel.ExpectedDamage(State(soulVoice: soulVoice), BardAction.ApexArrow);
            Assert.True(value > previous, $"绝峰箭在灵魂之声 {soulVoice} 处没有变贵：{previous} → {value}");
            previous = value;
        }

        Assert.Equal(140f, BardDamageModel.ExpectedDamage(State(soulVoice: 20), BardAction.ApexArrow), 3);
        Assert.Equal(700f, BardDamageModel.ExpectedDamage(State(soulVoice: 100), BardAction.ApexArrow), 3);
    }

    // 歌的机会成本随剩余时长上升；同歌（未到期）重唱 = 0；到期后再唱恢复满额。
    [Fact]
    public void SongsCostMoreToLeaveWithMoreTimeLeft()
    {
        var expiring = BardDamageModel.ExpectedDamage(
            State(song: BardSong.WanderersMinuet, songMs: 2_000), BardAction.MagesBallad);
        var fresh = BardDamageModel.ExpectedDamage(
            State(song: BardSong.WanderersMinuet, songMs: 40_000), BardAction.MagesBallad);

        Assert.True(fresh <= expiring + 1e-3f,
            $"剩余越长换歌越不值：fresh={fresh} expiring={expiring}");
        Assert.True(expiring <= 0f + 1e-3f, $"只剩 2 秒时换歌也不该赚：{expiring}");

        // 同歌重唱（还没到期）= 0：这是"不许来回切歌"的算术来源。
        Assert.Equal(0f, BardDamageModel.ExpectedDamage(
            State(song: BardSong.MagesBallad, songMs: 20_000), BardAction.MagesBallad), 4);
        // 已经到期（剩余 0）时同歌可以再唱，而且值满额覆盖。
        var expired = BardDamageModel.ExpectedDamage(
            State(song: BardSong.MagesBallad, songMs: 0), BardAction.MagesBallad);
        Assert.True(expired > 30f, $"歌到期后再唱应该是满额覆盖价值：{expired}");

        // 没有歌时唱贤者 = 覆盖 45 秒 × 18 个 GCD × 220 × 1 %。
        Assert.Equal(18f * 220f * 0.01f, BardDamageModel.ExpectedDamage(State(), BardAction.MagesBallad), 3);
    }

    // 「覆盖秒数 × 单位秒价值」的两种写法在 GCD 整数倍上逐位相等（45 秒 = 18 个 GCD）。
    [Fact]
    public void CoverageValueIsSecondsTimesPerSecond()
    {
        var state = State(ragingMs: 15_000);
        foreach (var song in new[] { BardSong.MagesBallad, BardSong.WanderersMinuet, BardSong.ArmysPaeon })
        {
            var bySlots = BardSongCoverage.CoverageValue(song, BardSongCoverage.SongDurationMs, in state);
            var bySeconds = BardSongCoverage.CoveragePerSecond(song, in state)
                            * (BardSongCoverage.SongDurationMs / 1_000f);
            // 两种写法只差浮点结合律，相对误差 1e-5 以内（45 秒 = 18 个 GCD，整数化误差为 0）。
            Assert.True(Math.Abs(bySeconds - bySlots) <= bySlots * 1e-5f,
                $"{song}：覆盖值两种写法不一致 {bySlots} vs {bySeconds}");
        }

        // 三条增益按世界状态表：贤者 +1 %、放浪神 +0.784 %、军神 +0.75 %。
        Assert.Equal(0.01f, BardSongCoverage.RelativeGain(BardSong.MagesBallad), 5);
        Assert.Equal(0.008f / 1.02f, BardSongCoverage.RelativeGain(BardSong.WanderersMinuet), 5);
        Assert.Equal(0.0075f, BardSongCoverage.RelativeGain(BardSong.ArmysPaeon), 5);
        Assert.Equal(0f, BardSongCoverage.RelativeGain(BardSong.None), 5);
    }

    // 两条 DoT 口径的恒等式（符号是加）：
    //   边际伤害 = M × Δ等价威力 + (15 − n) × 单跳威力
    // 因为等价口径把"到期后按基准倍率 1.0 重挂"那条反事实基线扣掉了，折回伤害时要加回来。
    [Fact]
    public void TheDamageDeltaAndTheEquivalentPotencyAgree()
    {
        float[] mNowValues = [1f, 1.15f, 1.3225f, 1.5427f];
        float[] mOldValues = [1f, 1.1f, 1.3225f];
        int[] tickValues = [1, 7, 11, 14, 15];
        foreach (var mNow in mNowValues)
        foreach (var mOld in mOldValues)
        foreach (var ticks in tickValues)
        {
            foreach (var (tickPotency, isCaustic) in new[]
                     {
                         (BardDotValuation.CausticTickPotency, true),
                         (BardDotValuation.StormTickPotency, false),
                     })
            {
                var delta = isCaustic
                    ? BardDotValuation.RefreshDamageDelta(ticks, 0, mNow, mOld, 1f)
                    : BardDotValuation.RefreshDamageDelta(0, ticks, mNow, 1f, mOld);
                // 等价威力口径在 `M/M_old < 1` 时夹 0，恒等式只在未夹取的那一侧逐位成立，所以这里
                // 自己算未夹取的那一支（`Δ_unclamped = 单跳威力 × (15M − n·M_old − (15 − n)) / M`）。
                var equivalent = tickPotency
                                 * ((BardDotValuation.DotFullTicks * mNow) - (ticks * mOld)
                                    - (BardDotValuation.DotFullTicks - ticks)) / mNow;
                var identity = (mNow * equivalent)
                               + ((BardDotValuation.DotFullTicks - ticks) * tickPotency);
                Assert.Equal(identity, delta, 2);
            }
        }

        // 世界在相位 0 时的跳数 = floor(remaining / 3000)，与 `ceil` 版本是两个端点。
        Assert.Equal(11, BardDotValuation.TicksLeftForDamage(33_000));
        Assert.Equal(11, BardDotValuation.TicksLeftForDamage(35_500));
        Assert.Equal(12, BardDotValuation.TicksLeft(35_500));
        Assert.Equal(0, BardDotValuation.TicksLeftForDamage(0));
        Assert.Equal(15, BardDotValuation.TicksLeftForDamage(45_000));
        Assert.Equal(15, BardDotValuation.TicksLeftForDamage(1_000_000));
    }

    // 纷乱箭只在真有纷乱箭时值 840；Barrage 自己只算它开出来的那 2 段额外（每笔价值只计一次）。
    [Fact]
    public void BarrageOnlyPaysWhenItIsUp()
    {
        var plain = State(hawksEye: true);
        var barrage = State(hawksEye: true, barrage: true);

        Assert.Equal(840f, BardDamageModel.ExpectedDamage(in barrage, BardAction.RefulgentArrow), 3);
        Assert.Equal(280f, BardDamageModel.ExpectedDamage(in plain, BardAction.RefulgentArrow), 3);
        Assert.Equal(2f * 280f, BardDamageModel.ExpectedDamage(in plain, BardAction.Barrage), 3);
        // 已经在身上时它不叠：值 0（世界的复唱也不允许再交）。
        Assert.Equal(0f, BardDamageModel.ExpectedDamage(in barrage, BardAction.Barrage), 4);
        // 返场余音三档。
        Assert.Equal(700f, BardDamageModel.ExpectedDamage(State(encoreStacks: 1), BardAction.RadiantEncore), 3);
        Assert.Equal(800f, BardDamageModel.ExpectedDamage(State(encoreStacks: 2), BardAction.RadiantEncore), 3);
        Assert.Equal(1_100f, BardDamageModel.ExpectedDamage(State(encoreStacks: 3), BardAction.RadiantEncore), 3);
        // 完美音调三档。
        Assert.Equal(100f, BardDamageModel.ExpectedDamage(State(repertoire: 1), BardAction.PitchPerfect), 3);
        Assert.Equal(220f, BardDamageModel.ExpectedDamage(State(repertoire: 2), BardAction.PitchPerfect), 3);
        Assert.Equal(360f, BardDamageModel.ExpectedDamage(State(repertoire: 3), BardAction.PitchPerfect), 3);
    }

    // AoE 倍率随命中数线性（世界是单目标，这条只能在纯函数层钉）。
    [Fact]
    public void AoeValueScalesWithHostileCount()
    {
        for (var hostile = 1; hostile <= 4; hostile++)
        {
            var state = State(hostileCount: hostile, barrage: hostile % 2 == 0, hawksEye: true);
            Assert.Equal(140f * hostile, BardDamageModel.ExpectedDamage(in state, BardAction.Ladonsbite), 3);
            Assert.Equal((hostile % 2 == 0 ? 300f : 200f) * hostile,
                BardDamageModel.ExpectedDamage(in state, BardAction.Shadowbite), 3);
            Assert.Equal(100f * hostile, BardDamageModel.ExpectedDamage(in state, BardAction.RainOfDeath), 3);
        }
    }

    // 五个防御动作在木桩上恒 0（它们的价只在第一层相位判定该防御时才有）。
    [Fact]
    public void TheDefensiveActionsAreWorthNothingOnADummy()
    {
        var state = State(ragingMs: 15_000, party: true, potion: true);
        foreach (var action in new[]
                 {
                     BardAction.Troubadour, BardAction.NaturesMinne, BardAction.WardensPaean,
                     BardAction.SecondWind, BardAction.ArmsLength,
                 })
            Assert.Equal(0f, BardDamageModel.ExpectedDamage(in state, action), 4);
    }

    // 探针用的规范 id 必须与 catalog 同一份事实（漂了的话下面所有世界读数都会静默错位）。
    [Fact]
    public void ProbeIdsMatchTheCatalog()
    {
        var pairs = new (BardAction Action, uint CanonicalId)[]
        {
            (BardAction.BurstShot, BurstShot), (BardAction.RefulgentArrow, RefulgentArrow),
            (BardAction.CausticBite, CausticBite), (BardAction.Stormbite, Stormbite),
            (BardAction.IronJaws, IronJaws), (BardAction.ApexArrow, ApexArrow),
            (BardAction.BlastArrow, BlastArrow), (BardAction.ResonantArrow, ResonantArrow),
            (BardAction.RadiantEncore, RadiantEncore), (BardAction.Ladonsbite, Ladonsbite),
            (BardAction.Shadowbite, Shadowbite), (BardAction.RagingStrikes, RagingStrikes),
            (BardAction.BattleVoice, BattleVoice), (BardAction.RadiantFinale, RadiantFinale),
            (BardAction.Barrage, Barrage), (BardAction.EmpyrealArrow, EmpyrealArrow),
            (BardAction.HeartbreakShot, HeartbreakShot), (BardAction.RainOfDeath, RainOfDeath),
            (BardAction.Sidewinder, Sidewinder), (BardAction.PitchPerfect, PitchPerfect),
            (BardAction.WanderersMinuet, WanderersMinuet), (BardAction.MagesBallad, MagesBallad),
            (BardAction.ArmysPaeon, ArmysPaeon), (BardAction.Troubadour, Troubadour),
            (BardAction.NaturesMinne, NaturesMinne), (BardAction.WardensPaean, WardensPaean),
            (BardAction.SecondWind, SecondWind), (BardAction.ArmsLength, ArmsLength),
        };

        Assert.Equal(28, pairs.Length);
        foreach (var (action, canonicalId) in pairs)
            Assert.Equal(canonicalId, BardActions.Of(action).CanonicalId);
    }

    // ── 世界一致性层 ────────────────────────────────────────────────────

    /// <summary>
    /// 三个状态 × 逐动作探针。报告会打印每个状态的标定因子 <c>K</c>、`max|error|`、参与排序断言的
    /// 配对数量、误差最大的三个动作——看的是余量有多宽，不只是过没过。
    /// </summary>
    [Fact]
    public void TheModelMatchesTheWorld()
    {
        var noBuff = ProbeNoBuffState();
        var raging = ProbeRagingWindowState();
        var full = ProbeFullWindowState();

        // 先跑门（它会把 `MaxError` / `OrderingPairs` / `Worst` 填好），再打报告——否则报告里
        // 永远是 0 配对、0 误差，看起来像"门没跑"。
        foreach (var readings in new[] { noBuff, raging, full })
            AssertGates(readings);

        Report(noBuff);
        Report(raging);
        Report(full);
    }

    // S0：无 buff（M ≡ 1.0）。整条跑道都不声明支援窗（`SimulatedPartySpec.CycleMs = 0`）：
    // 20 秒的开关臂与 45 秒的歌臂都必须让 M 恒定，否则"窗内增量"就变成 M(t) 的积分，
    // 而那是 P2 的 M_next 才该做的事（P1 的 `M_now × GCD 数` 会系统偏小）。支援窗本身由 S1/S2 覆盖。
    private Readings ProbeNoBuffState()
    {
        var readings = new Readings("S0 无 buff", K: 0);
        readings.Add(BardAction.BurstShot, FlatNoBuffStage, BurstShot);

        // 直伤与 proc
        readings.Add(BardAction.RefulgentArrow, FlatNoBuffStage, RefulgentArrow, pre: WithHawksEye, note: "鹰眼 280");
        readings.Add(BardAction.RefulgentArrow, FlatNoBuffStage, RefulgentArrow,
            pre: stage => WithStatus(stage, BardStatusIds.Barrage, Self, 10_000), note: "纷乱箭 840");
        readings.Add(BardAction.CausticBite, FlatNoBuffStage, CausticBite);
        readings.Add(BardAction.Stormbite, FlatNoBuffStage, Stormbite);
        readings.Add(BardAction.IronJaws, DotStageNoBuff, IronJaws, note: "烈毒咬箭已在、狂风蚀箭不在（RefreshOnly）");
        readings.Add(BardAction.ApexArrow, FlatNoBuffStage, ApexArrow,
            pre: stage => WithGauge(stage, soulVoice: 20), note: "灵魂之声 20");
        readings.Add(BardAction.ApexArrow, FlatNoBuffStage, ApexArrow,
            pre: stage => WithGauge(stage, soulVoice: 100), note: "灵魂之声 100");
        readings.Add(BardAction.BlastArrow, FlatNoBuffStage, BlastArrow,
            pre: stage => WithStatus(stage, BardStatusIds.BlastArrowReady, Self, 10_000));
        readings.Add(BardAction.ResonantArrow, FlatNoBuffStage, ResonantArrow,
            pre: stage => WithStatus(stage, BardStatusIds.ResonantArrowReady, Self, 30_000));
        readings.Add(BardAction.Ladonsbite, FlatNoBuffStage, Ladonsbite);
        readings.Add(BardAction.Shadowbite, FlatNoBuffStage, Shadowbite, pre: WithHawksEye, note: "200");
        readings.Add(BardAction.Shadowbite, FlatNoBuffStage, Shadowbite,
            pre: stage => WithStatus(stage, BardStatusIds.Barrage, Self, 10_000), note: "纷乱箭 300");
        readings.Add(BardAction.EmpyrealArrow, FlatNoBuffStage, EmpyrealArrow);
        readings.Add(BardAction.HeartbreakShot, FlatNoBuffStage, HeartbreakShot);
        readings.Add(BardAction.RainOfDeath, FlatNoBuffStage, RainOfDeath);
        readings.Add(BardAction.Sidewinder, FlatNoBuffStage, Sidewinder);
        readings.Add(BardAction.PitchPerfect, FlatNoBuffStage, PitchPerfect,
            pre: stage => WithGauge(stage, song: BardSong.WanderersMinuet, songMs: 40_000, repertoire: 1), note: "诗心 1");
        readings.Add(BardAction.PitchPerfect, FlatNoBuffStage, PitchPerfect,
            pre: stage => WithGauge(stage, song: BardSong.WanderersMinuet, songMs: 40_000, repertoire: 2), note: "诗心 2");
        readings.Add(BardAction.PitchPerfect, FlatNoBuffStage, PitchPerfect,
            pre: stage => WithGauge(stage, song: BardSong.WanderersMinuet, songMs: 40_000, repertoire: 3), note: "诗心 3");
        readings.Add(BardAction.RadiantEncore, FlatNoBuffStage, RadiantEncore,
            pre: stage => WithStatus(stage, BardStatusIds.RadiantEncoreReady, Self, 30_000, stacks: 1), note: "1 层尾声");
        readings.Add(BardAction.RadiantEncore, FlatNoBuffStage, RadiantEncore,
            pre: stage => WithStatus(stage, BardStatusIds.RadiantEncoreReady, Self, 30_000, stacks: 2), note: "2 层尾声");

        // 爆发开关（窗内 8 发爆发射击的臂）
        readings.AddSwitch(BardAction.RagingStrikes, FlatNoBuffStage, RagingStrikes);
        readings.AddSwitch(BardAction.BattleVoice, FlatNoBuffStage, BattleVoice);
        readings.AddSwitch(BardAction.RadiantFinale, FlatNoBuffStage, RadiantFinale,
            pre: stage => WithGauge(stage, codas: 2), note: "两枚尾声");
        // 尾声 0 时它开不了：模型 0、世界也 0（提交失败）。
        readings.AddZero(BardAction.RadiantFinale, FlatNoBuffStage, RadiantFinale, "尾声 0");
        // 只比较首发的两段额外伤害。长臂会把保留下来的鹰眼再打一发，混入后续资源收益。
        readings.AddSwitch(BardAction.Barrage, FlatNoBuffStage, Barrage, windowMs: 600, pre: WithHawksEye, filler: RefulgentArrow);

        // 歌：45 秒覆盖臂。
        readings.AddSwitch(BardAction.WanderersMinuet, FlatNoBuffStage, WanderersMinuet, windowMs: 45_000);
        readings.AddSwitch(BardAction.MagesBallad, FlatNoBuffStage, MagesBallad, windowMs: 45_000);
        // 军神不进世界门：世界在唱歌期间靠歌自己的诗心判定（`BardGaugeModel.JudgeRepertoire`，
        // 每 3 秒 4/5 概率）攒诗心，军神的 4 %/层 GCD 加速于是真的把 45 秒里的 GCD 数从 18 推到 21。
        // P1 的 GCD 只有 2 500 ms 一档（P2b 才按 2.5 秒网格算实际 GCD 数），所以它的世界读数
        // 与模型（只算 +0.75 % 直击率）不同量纲。纯函数层仍然钉它的 +0.75 % 与换歌账。
        readings.Exclude("armys-paeon（军神：世界的歌自带诗心→GCD 加速 18→21 发，P1 不建模，见注释）");

        readings.Calibrate();
        return readings;
    }

    // S1：猛者 + 支援窗（M = 1.3225），两枚尾声预置（让光明神可交）。读数在 t = 5 700。
    private Readings ProbeRagingWindowState()
    {
        var readings = new Readings("S1 猛者+支援窗", K: 0);
        readings.Add(BardAction.BurstShot, RagingWindowStage, BurstShot);
        readings.Add(BardAction.CausticBite, RagingWindowStage, CausticBite, note: "窗内重新铺");
        readings.Add(BardAction.Stormbite, RagingWindowStage, Stormbite, note: "窗内重新铺");
        readings.Add(BardAction.IronJaws, DotStageRagingWindow, IronJaws, note: "快照 1.0 → 窗内 1.3225");
        readings.Add(BardAction.RefulgentArrow, RagingWindowStage, RefulgentArrow, pre: WithHawksEye, note: "鹰眼 280");
        readings.Add(BardAction.ApexArrow, RagingWindowStage, ApexArrow,
            pre: stage => WithGauge(stage, soulVoice: 100), note: "灵魂之声 100");
        readings.Add(BardAction.EmpyrealArrow, RagingWindowStage, EmpyrealArrow);
        readings.Add(BardAction.Sidewinder, RagingWindowStage, Sidewinder);
        readings.Add(BardAction.RadiantEncore, RagingWindowStage, RadiantEncore,
            pre: stage => WithStatus(stage, BardStatusIds.RadiantEncoreReady, Self, 30_000, stacks: 1), note: "1 层尾声");
        readings.Add(BardAction.PitchPerfect, RagingWindowStage, PitchPerfect,
            pre: stage => WithGauge(stage, song: BardSong.WanderersMinuet, songMs: 40_000, repertoire: 3), note: "诗心 3");

        // 猛者已经在身上：模型 0，世界也 0（复唱没转好，提交失败）。
        readings.AddZero(BardAction.RagingStrikes, RagingWindowStage, RagingStrikes, "已在窗内");
        readings.AddSwitch(BardAction.BattleVoice, RagingWindowStage, BattleVoice);
        readings.AddSwitch(BardAction.RadiantFinale, RagingWindowStage, RadiantFinale, note: "两枚尾声");
        readings.AddSwitch(BardAction.Barrage, RagingWindowStage, Barrage, windowMs: 600, pre: WithHawksEye, filler: RefulgentArrow);

        readings.Calibrate();
        return readings;
    }

    // S2：猛者 + 光明神（3 枚尾声）+ 支援窗 + 药水（M = 1.5420）。读数在 t = 6 300。
    private Readings ProbeFullWindowState()
    {
        var readings = new Readings("S2 满窗叠药", K: 0);
        readings.Add(BardAction.BurstShot, FullWindowStage, BurstShot);
        readings.Add(BardAction.CausticBite, FullWindowStage, CausticBite, note: "窗内重新铺");
        readings.Add(BardAction.IronJaws, DotStageFullWindow, IronJaws, note: "快照 1.10 → 窗内 1.5420");
        readings.Add(BardAction.RefulgentArrow, FullWindowStage, RefulgentArrow, pre: WithHawksEye, note: "鹰眼 280");
        readings.Add(BardAction.RadiantEncore, FullWindowStage, RadiantEncore, note: "光明神留下的 3 层");
        readings.Add(BardAction.BlastArrow, FullWindowStage, BlastArrow,
            pre: stage => WithStatus(stage, BardStatusIds.BlastArrowReady, Self, 10_000));
        readings.Add(BardAction.HeartbreakShot, FullWindowStage, HeartbreakShot);

        // 猛者与光明神都在身上：模型 0，世界也 0（复唱没转好）。
        readings.AddZero(BardAction.RagingStrikes, FullWindowStage, RagingStrikes, "已在窗内");
        readings.AddZero(BardAction.RadiantFinale, FullWindowStage, RadiantFinale, "已在窗内");
        readings.AddSwitch(BardAction.BattleVoice, FullWindowStage, BattleVoice);
        readings.AddSwitch(BardAction.Barrage, FullWindowStage, Barrage, windowMs: 600, pre: WithHawksEye, filler: RefulgentArrow);

        readings.Calibrate();
        return readings;
    }

    // ── 断言门 ──────────────────────────────────────────────────────────

    private static void AssertGates(Readings readings)
    {
        Assert.True(readings.K > 0, $"{readings.Name}：标定因子 K 没有被算出来");
        // K 只由面板属性决定（信念 1.0 × (1 + 5 % 暴击 × 0.4) × (1 + 0 % 直击 × 0.25) = 1.02）。
        // 逐状态钉它：任何"倍率被算进 K"或"面板假设漂了"的错都会在这里先红，而不是让 28 条误差集体平移。
        Assert.Equal(1.02, readings.K, 3);

        // 门 1：逐动作预言误差。
        var worst = new List<(string Action, double Error)>();
        foreach (var reading in readings.Items)
        {
            var scale = readings.K * reading.Model;
            if (Math.Abs(reading.Model) < 1e-4f)
            {
                Assert.True(Math.Abs(reading.World) < 1e-6,
                    $"{readings.Name}：模型认为 {reading.Label} 一文不值，世界却打出 {reading.World:0.###}");
                continue;
            }

            if (Math.Abs(scale) < 1e-6)
                continue;
            var error = (reading.World / scale) - 1.0;
            worst.Add((reading.Label, error));
            Assert.True(Math.Abs(error) <= PredictionTolerance,
                $"{readings.Name}：{reading.Label} 的预言误差 {error:P3} 超过 ±{PredictionTolerance:P1}"
                + $"（模型 {reading.Model:0.##}，世界 {reading.World:0.##}，K {readings.K:0.####}）");
        }

        // 门 2：排序一致（定义域 = 世界比值 ≥ 1.10 的配对）。
        var pairs = 0;
        var values = readings.Items.FindAll(item => Math.Abs(item.Model) > 1e-4f && Math.Abs(item.World) > 1e-9);
        for (var first = 0; first < values.Count; first++)
        for (var second = first + 1; second < values.Count; second++)
        {
            var left = values[first];
            var right = values[second];
            var worldRatio = Math.Abs(left.World) / Math.Abs(right.World);
            if (worldRatio < OrderingSeparation && worldRatio > 1.0 / OrderingSeparation)
                continue;
            pairs++;
            var modelSaysLeft = left.Model > right.Model;
            var worldSaysLeft = Math.Abs(left.World) > Math.Abs(right.World);
            Assert.True(modelSaysLeft == worldSaysLeft,
                $"{readings.Name}：排序不一致——模型认为 {(modelSaysLeft ? left.Label : right.Label)} 更值钱，"
                + $"世界认为 {(worldSaysLeft ? left.Label : right.Label)} 更值钱"
                + $"（{left.Label} {left.Model:0.##}/{left.World:0.##}，{right.Label} {right.Model:0.##}/{right.World:0.##}）");
        }

        readings.OrderingPairs = pairs;
        readings.MaxError = worst.Count == 0 ? 0 : worst.Max(item => Math.Abs(item.Error));
        readings.Worst = [.. worst.OrderByDescending(item => Math.Abs(item.Error)).Take(3)];
    }

    private void Report(Readings readings)
    {
        _output.WriteLine($"[{readings.Name}] K = {readings.K:0.#####}  动作 {readings.Items.Count} 条  "
                          + $"max|error| = {readings.MaxError:P3}  排序配对 {readings.OrderingPairs}");
        foreach (var (action, error) in readings.Worst)
            _output.WriteLine($"    worst: {action}  error {error:P3}");
        foreach (var note in readings.Exclusions)
            _output.WriteLine($"    excluded: {note}");
        foreach (var item in readings.Items)
        {
            var scale = readings.K * item.Model;
            var error = Math.Abs(scale) < 1e-9 ? double.NaN : (item.World / scale) - 1.0;
            _output.WriteLine($"    {item.Label,-34} model {item.Model,10:0.###}  world {item.World,10:0.###}"
                              + $"  error {error,9:P3}");
        }
    }

    // ── 探针脚手架 ──────────────────────────────────────────────────────

    // 有支援窗的跑道（S1/S2 用；S0 不用它跑臂，只在纯函数层当"有队伍"的世界）。
    private static Stage NoBuffStage() => Stage.Begin(flatParty: false);

    // 平手世界（`CycleMs = 0`）：臂里 M 必须恒为 1.0，所以 S0 的所有探针都在这条跑道上。
    private static Stage FlatNoBuffStage() => Stage.Begin(flatParty: true);

    // S1：t = 5 700（支援窗开着，读数前把猛者的动画锁推掉），两枚尾声，交猛者。
    private static Stage RagingWindowStage()
    {
        var stage = Stage.Begin(flatParty: false);
        stage.Advance(5_000);              // t = 5 100
        stage.SetGauge(codas: 2);
        stage.Cast(RagingStrikes);
        stage.Advance(600);                // t = 5 700（动画锁 600 ms）
        stage.SnapshotOld = 1f;
        return stage;
    }

    // S2：药水 → 光明神（3 枚尾声）→ 猛者，读数在 t = 6 300（动画锁推掉之后）。
    private static Stage FullWindowStage()
    {
        var stage = Stage.Begin(flatParty: false);
        stage.Advance(2_000);                                        // 2 100
        stage.Cast(PotionItemId, MemActionKind.Item, target: Self);
        stage.Advance(1_500);                                        // 3 600（动画锁 1 500 清掉）
        stage.Advance(1_500);                                        // 5 100
        stage.SetGauge(codas: 3);
        stage.Cast(RadiantFinale);
        stage.Advance(600);                                          // 5 700（光明神的动画锁）
        stage.Cast(RagingStrikes);
        stage.Advance(600);                                          // 6 300（猛者的动画锁）
        stage.SnapshotOld = 1.10f;                                   // 两条 DoT 是在药水里铺的
        return stage;
    }

    // S0 的伶牙俐齿：只有烈毒咬箭在 M = 1.0 下铺好，t = 3 000（世界 DoT 相位 = 0、GCD 已好）。
    // 狂风蚀箭不在场，于是这一发同时钉住 `RefreshOnly` 的另一半：伶牙俐齿不铺不存在的 DoT。
    private static Stage DotStageNoBuff()
    {
        var stage = Stage.Begin(flatParty: true);     // t = 100
        stage.Cast(CausticBite);                      // t = 100，M = 1
        stage.Advance(2_900);                         // t = 3 000（相位 0，GCD 2 500 ms 已好）
        stage.SnapshotOld = 1f;
        return stage;
    }

    // S1 的伶牙俐齿：两条 DoT 在 M = 1 下铺好，猛者在 3 200 交，读数在 t = 12 000（相位 0、窗内）。
    private static Stage DotStageRagingWindow()
    {
        var stage = Stage.Begin(flatParty: false);    // t = 100
        stage.Cast(CausticBite);                      // M = 1
        stage.Advance(2_500);                         // t = 2 600（GCD 之后）
        stage.Cast(Stormbite);                        // M = 1（支援窗 5 000 才开）
        stage.Advance(600);                           // t = 3 200
        stage.Cast(RagingStrikes);
        stage.Advance(8_800);                         // t = 12 000，相位 0
        stage.SnapshotOld = 1f;
        return stage;
    }

    // S2 的伶牙俐齿：药水下铺两条 DoT（M_old = 1.10），光明神 + 猛者，读数在 t = 12 000。
    private static Stage DotStageFullWindow()
    {
        var stage = Stage.Begin(flatParty: false);    // t = 100
        stage.Cast(PotionItemId, MemActionKind.Item, target: Self);
        stage.Advance(1_500);                         // t = 1 600（药水状态 49 已挂）
        stage.Cast(CausticBite);                      // M = 1.10
        stage.Advance(2_500);                         // t = 4 100
        stage.Cast(Stormbite);                        // M = 1.10（支援窗 5 000 还没开）
        stage.Advance(600);                           // t = 4 700
        stage.SetGauge(codas: 3);
        stage.Cast(RadiantFinale);
        stage.Advance(600);                           // t = 5 300
        stage.Cast(RagingStrikes);
        stage.Advance(6_700);                         // t = 12 000，相位 0
        stage.SnapshotOld = 1.10f;
        return stage;
    }

    private static Stage WithHawksEye(Stage stage) =>
        WithStatus(stage, BardStatusIds.HawksEye, Self, 30_000);

    private static Stage WithStatus(Stage stage, uint statusId, ulong target, long remainingMs, byte stacks = 1)
    {
        stage.AddStatus(target, statusId, remainingMs, stacks);
        return stage;
    }

    private static Stage WithGauge(Stage stage, BardSong song = BardSong.None, long songMs = 0,
        byte repertoire = 0, byte soulVoice = 0, int codas = 0)
    {
        stage.SetGauge(song, songMs, repertoire, soulVoice, codas);
        return stage;
    }

    // 一发直伤/DoT 的读数：`TotalExpectedDamage + RemainingDotExpectedDamage` 的差（世界自己就有这两项）。
    // 探针的读数一律走 `Readings.Add`，这里只留 `Book` 的定义在 `Stage` 上，不再有第二个入口。

    // `D_next` 与 `D_now` 必须是同一个 switch：代入当前**定价倍率**时逐位相等，28 条动作全部成立。
    // 这条来自已删的 `BardLookaheadTests`；`BardLookahead` 删除后仍要守住 `ExpectedDamageAtMultiplier` 的恒等式。
    // **代入的是 `ExpectedMultiplier` 而不是 `CurrentMultiplier`**：后者只是世界表的增伤乘区，
    // 定价还乘了发动率因子（战斗之声 / 三首歌），两者不是同一个数（见那一对函数的注释）。
    [Fact]
    public void DamageAtTheCurrentMultiplierIsExactlyTheCurrentDamage()
    {
        var state = State(causticMs: 20_000, stormMs: 30_000, ragingMs: 15_000, finaleMs: 10_000,
            finaleStacks: 3, codas: 2, soulVoice: 60, repertoire: 2, party: true, potion: true,
            song: BardSong.WanderersMinuet, songMs: 30_000, encoreStacks: 2);
        var mNow = BardDamageModel.ExpectedMultiplier(in state);
        foreach (var action in Enum.GetValues<BardAction>())
        {
            Assert.Equal(
                BardDamageModel.ExpectedDamage(in state, action),
                BardDamageModel.ExpectedDamageAtMultiplier(in state, action, mNow),
                4);
        }
    }

    // ── 纯函数的 BardState 构造（只给纯函数层用；世界一致性层的状态一律从帧里读）──────

    private static BardState State(
        long causticMs = 0, long stormMs = 0, int soulVoice = 0, int repertoire = 0,
        bool hawksEye = false, bool barrage = false, int hostileCount = 1,
        long ragingMs = 0, long voiceMs = 0, long finaleMs = 0, int finaleStacks = 0,
        int codas = 0, int encoreStacks = 0, bool potion = false, bool party = false,
        BardSong song = BardSong.None, long songMs = 0,
        float mCausticOld = 1f, float mStormOld = 1f, long gcdRemaining = 0) =>
        new(NowMs: 0,
            ElapsedMs: 0,
            Song: song,
            SongRemainingMs: songMs,
            Repertoire: repertoire,
            SoulVoice: soulVoice,
            CodaCount: codas,
            CausticRemainingMs: causticMs,
            StormRemainingMs: stormMs,
            RagingRemainingMs: ragingMs,
            BattleVoiceRemainingMs: voiceMs,
            RadiantFinaleRemainingMs: finaleMs,
            RadiantFinaleStacks: finaleStacks,
            HasHawksEye: hawksEye,
            HasBarrage: barrage,
            HasBlastReady: false,
            HasResonantReady: false,
            HasEncoreReady: encoreStacks > 0,
            EncoreStacks: encoreStacks,
            HostileCount: hostileCount,
            Threat: 0f,
            PlayerHpPercent: 100,
            PartyMinHpPercent: 100,
            GcdRemainingMs: gcdRemaining,
            RemainingWeaveCapacity: 4,
            InCombat: true)
        {
            CausticSnapshotMultiplier = mCausticOld,
            StormSnapshotMultiplier = mStormOld,
            HasPotionBuff = potion,
            PartyBuffActive = party,
            NextPartyBuffMs = 0,
        };

    private static BardObservation Observe(Stage stage)
    {
        var observation = new BardObservation();
        observation.Refresh(stage.Frame);
        observation.SetDotSnapshotMultipliers(stage.SnapshotOld, stage.SnapshotOld);
        return observation;
    }

    private static string Key(BardAction action) => BardActions.Of(action).Key.Value;

    private sealed record Reading(string Label, float Model, double World);

    private sealed class Readings
    {
        private readonly string _name;

        public Readings(string name, double K)
        {
            _name = name;
            this.K = K;
        }

        public string Name => _name;

        // 一个状态的公共因子（信念 × E[暴击] × E[直击]），由爆发射击标定。
        public double K { get; private set; }

        public double MaxError { get; set; }

        public int OrderingPairs { get; set; }

        public List<(string Action, double Error)> Worst { get; set; } = [];

        public List<Reading> Items { get; } = [];

        // 明确排除在世界门之外的动作（报告里打出来，免得"少了一条"看起来像漏写）。
        public List<string> Exclusions { get; } = [];

        public void Exclude(string note) => Exclusions.Add(note);

        // 读模型（同一个世界的同一帧）→ 打一发 → 读世界增量。
        // `pre` 是"铺场面"（proc 状态 / 量谱），必须在读模型之前生效；铺完之后要再发布一帧，
        // 否则观察层给的是铺之前那一帧的事实，而世界已经是新的了（这条差过一次，症状是模型少算一半）。
        //
        // P2fix 起模型预言要加回 `DotReapplyBaseline`：决策口径扣掉了 `−(15 − n)`（"反正到期也要
        // 重挂"那一条），而世界的 45 秒读数里没有它（不续就是断档）。所以
        // `worldPrediction = ExpectedDamage + DotReapplyBaseline`；非 DoT 动作那一项恒 0，逐位不变。
        public void Add(BardAction action, Func<Stage> setup, uint actionId,
            Func<Stage, Stage>? pre = null, string? note = null)
        {
            var stage = Apply(setup(), pre);
            var state = stage.State;
            var model = BardDamageModel.ExpectedDamage(in state, action)
                        + BardDamageModel.DotReapplyBaseline(in state, action);
            var before = stage.Book;
            stage.Cast(actionId);
            Items.Add(new Reading(Label(action, note), model, stage.Book - before));
        }

        // 爆发开关：世界增量 = "有这一发"臂 − "没有这一发"臂（两条臂同一个起点结构）。
        // `filler` 是臂内的填充动作：默认爆发射击（20 秒 8 发）；纷乱箭的臂用辉煌箭
        // ——世界表只在 98 / 7409 上声明了 128 的 3 段，用爆发射击做臂量不到那 2 段额外。
        public void AddSwitch(BardAction action, Func<Stage> setup, uint actionId,
            long windowMs = 20_000, Func<Stage, Stage>? pre = null, string? note = null, uint filler = BurstShot)
        {
            var with = Apply(setup(), pre);
            var state = with.State;
            var model = BardDamageModel.ExpectedDamage(in state, action);
            var withDamage = FillArm(with, actionId, windowMs, filler);
            var baseline = Apply(setup(), pre);
            var withoutDamage = FillArm(baseline, switchAction: null, windowMs, filler);
            Items.Add(new Reading(Label(action, note), model, withDamage - withoutDamage));
        }

        // "这一发现在根本交不出去"：模型必须是 0，世界的臂也就是 0。
        public void AddZero(BardAction action, Func<Stage> setup, uint actionId, string? note = null)
        {
            var stage = setup();
            var state = stage.State;
            var model = BardDamageModel.ExpectedDamage(in state, action);
            // 交不出去就不存在"窗内增量"：世界侧只断言提交失败（= 0 增量）。
            Assert.False(stage.TryCast(actionId), $"这个状态下 {actionId} 不该能提交");
            Items.Add(new Reading(Label(action, note), model, 0));
        }

        public void Calibrate()
        {
            var reference = Items.Find(item => item.Label.StartsWith("burst-shot", StringComparison.Ordinal))
                            ?? throw new InvalidOperationException("探针表里没有爆发射击的参考读数");
            K = reference.World / reference.Model;
        }

        // 铺场面 + 再发布一帧（1 ms 的推进对 M 与跳数都不敏感，只为了让观察层看到新的 proc/量谱）。
        private static Stage Apply(Stage stage, Func<Stage, Stage>? pre)
        {
            if (pre is null)
                return stage;
            var applied = pre(stage);
            applied.Advance(1);
            return applied;
        }

        private static string Label(BardAction action, string? note)
        {
            var key = BardActions.Of(action).Key.Value;
            return note is null ? key : $"{key}（{note}）";
        }
    }

    // 窗内"打满填充"的一条臂：先（可选）交开关，再在 windowMs 内 GCD 一好就打填充动作。
    // 两条臂提交的 GCD 数必须一样（`BardWindowSchedule.GcdSlots` 就是那个数）。
    private static double FillArm(Stage stage, uint? switchAction, long windowMs, uint filler = BurstShot)
    {
        var before = stage.Book;
        if (switchAction is { } actionId)
        {
            stage.Cast(actionId);
            // 动画锁：让下一个 GCD 真的能提交。两条臂都推同样的 600，所以 GCD 数不受影响。
            stage.Advance(600);
        }

        for (var elapsed = 0L; elapsed < windowMs; elapsed += StepMs)
        {
            if (stage.World.IsReady(filler))
                stage.Cast(filler);
            stage.Advance(StepMs);
        }

        return stage.Book - before;
    }

    // ── 世界 + 生产调度器的探针跑道 ─────────────────────────────────────

    private sealed class Stage
    {
        private readonly WorldFramePump _pump;
        private readonly CaptureHost _host;

        private Stage(SimulatedCombatWorld world, CaptureHost host, WorldFramePump pump)
        {
            World = world;
            _host = host;
            _pump = pump;
        }

        public SimulatedCombatWorld World { get; }

        // 两条 DoT 身上那份快照的倍率（由探针显式写出，喂给模型；世界侧的快照是它自己拍的）。
        public float SnapshotOld { get; set; } = 1f;

        public double Book => World.TotalExpectedDamage + World.RemainingDotExpectedDamage;

        public ICombatFrame Frame => _host.LastFrame ?? throw new InvalidOperationException("还没有发布过帧");

        public BardState State
        {
            get
            {
                _host.Observation.SetDotSnapshotMultipliers(SnapshotOld, SnapshotOld);
                return _host.Observation.State;
            }
        }

        // 与 `TrainingWorld.Create` 同一条跑道；`flatParty` = 不声明支援窗（45 秒的歌臂要用）。
        public static Stage Begin(bool flatParty)
        {
            var world = TrainingWorld.Create();
            if (flatParty)
                world.DeclareParty(SimulatedPartySpec.Default with { CycleMs = 0 });
            var host = new CaptureHost();
            var pump = new WorldFramePump(world, host);
            var stage = new Stage(world, host, pump);
            // 先发布一帧：观察层的 `ElapsedMs` 从 t = 100 起算，后面的时间都以这个锚为准。
            stage.Advance(StepMs);
            return stage;
        }

        // 推一段时钟并发布一帧（观察层随之前进，`ElapsedMs` 跟得上战斗时钟）。
        public void Advance(long ms) => _pump.Run((int)ms, (int)ms, evaluationsPerStep: 1);

        public void Cast(uint actionId, MemActionKind kind = MemActionKind.Action, ulong target = Dummy)
        {
            Assert.True(TryCast(actionId, kind, target), $"提交动作 {actionId} 失败");
        }

        public bool TryCast(uint actionId, MemActionKind kind = MemActionKind.Action, ulong target = Dummy) =>
            World.TryUseAction(actionId, kind, ResolvedActionTarget.ForObjectId(target)).Succeeded;

        public void SetGauge(BardSong song = BardSong.None, long songMs = 0, byte repertoire = 0,
            byte soulVoice = 0, int codas = 0)
        {
            var gauge = new BardGauge(song, songMs, repertoire, soulVoice,
                codas >= 1 ? BardCoda.Mage : BardCoda.None,
                codas >= 2 ? BardCoda.Army : BardCoda.None,
                codas >= 3 ? BardCoda.Wanderer : BardCoda.None);
            World.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, gauge));
        }

        public void AddStatus(ulong target, uint statusId, long remainingMs, byte stacks = 1)
        {
            Span<StatusSnapshot> buffer = stackalloc StatusSnapshot[16];
            Assert.True(World.TryCopyStatuses(buffer, out var count), "读不到世界状态表");
            var statuses = new List<StatusSnapshot>(count + 1);
            for (var index = 0; index < count; index++)
                statuses.Add(buffer[index]);
            statuses.Add(new StatusSnapshot(target, statusId, Self, remainingMs, stacks));
            World.SetStatuses(statuses.ToArray());
        }
    }

    // 只观察、不决策：每帧刷新观察层，两条 lane 都返回 `NoDecision`（探针自己提交动作）。
    private sealed class CaptureHost : IRotationCallbackHost
    {
        private static readonly ResolverRegistration[] Registrations =
        [
            new(PolicyRotationHost.GcdKey, ResolverLane.Gcd),
            new(PolicyRotationHost.OgcdKey, ResolverLane.Ogcd),
        ];

        public BardObservation Observation { get; } = new();

        public ICombatFrame? LastFrame { get; private set; }

        public string Name => "bard-damage-model-probe";

        public string Author => "AEAssist4";

        public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

        public IReadOnlyList<PlanDefinition> Plans => [];

        public ActionCatalog ActionCatalog => BardActions.Catalog;

        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            Observation.Refresh(frame);
            LastFrame = frame;
            return ResolverResult.NoDecision;
        }

        public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) =>
            PlanStepResult.Abort(PlanAbortReason.RequestRejected);

        public void Dispose() { }
    }
}

