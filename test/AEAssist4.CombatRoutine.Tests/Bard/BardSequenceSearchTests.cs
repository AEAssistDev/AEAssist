using AEAssist.ACR.BardAI.Ai;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// <see cref="BardSequenceSearch"/> 的纯函数面：叶子分与 P2 的 DoT 估值终点、歌轴档、
/// oGCD 集合枚举与三道资格门。
///
/// <para>
/// 这里钉的是**算式的形状**（单调、边界、截断口径），不是读数。几条最容易写错的：
/// </para>
/// <list type="number">
/// <item>**`LeafScore` 逐位等于 `Damage + TerminalStock`**：叶子分只有这两项（V 已随 S3b 删除）。</item>
/// <item>**`TerminalStock` 只含 DoT**：资源那四项实测都比只算 DoT 更差，没有接进去——所以这里同时钉
/// "它不含资源"，防的是"某天顺手接进去"。</item>
/// <item>**DoT 跳数按固定终点截断**：刷新不再靠"把尾巴往后推"白赚。</item>
/// </list>
/// </summary>
public class BardSequenceSearchTests
{

    // ── 叶子分 ───────────────────────────────────────────────────────────────

    // 叶子分只有两项：`Damage + TerminalStock`（V 已随 S3b 删除）。终点不截断与带终点两种口径都对一次。
    [Fact]
    public void LeafScoreIsDamagePlusTerminalStock()
    {
        var roll = BardRollout.Start(State(causticMs: 45_000, stormMs: 30_000));
        roll.Damage = 1_234.5;

        Assert.Equal(
            roll.Damage + BardSequenceSearch.TerminalStock(in roll),
            BardSequenceSearch.LeafScore(in roll, long.MaxValue),
            6);
        Assert.Equal(
            roll.Damage + BardSequenceSearch.TerminalStock(in roll, 30_000),
            BardSequenceSearch.LeafScore(in roll, 30_000),
            6);
    }

    // ── P2：DoT 估值终点（刷新不前移终点）─────────────────────────────────────

    // 同一个终点下，"叶子时还剩 25 秒"与"叶子时刚刷新成 45 秒"计价相同：终点之后的那截不计，
    // 所以刷新不再靠把尾巴推远来白赚。
    [Fact]
    public void TheDotTailIsCappedAtTheFixedHorizonEnd()
    {
        var expiring = BardRollout.Start(State(causticMs: 45_000, stormMs: 45_000));
        expiring.Advance(20_000); // 叶子在 20 秒处：两条 DoT 都还剩 25 秒
        var refreshed = BardRollout.Start(State(causticMs: 45_000, stormMs: 45_000));
        refreshed.Advance(20_000);
        refreshed.CausticRemainingMs = 45_000; // 模拟"在这一拍刷新"
        refreshed.StormRemainingMs = 45_000;
        const long horizonEndMs = 45_000; // 根帧 0 + 一个 DoT 周期 → 叶子 20 秒处只剩 25 秒窗口

        // 25 秒窗口 = 8 跳：烈毒 8×20 + 狂风 8×25 = 360。刷新不改变这个数。
        Assert.Equal(360d, BardSequenceSearch.TerminalStock(in expiring, horizonEndMs), 6);
        Assert.Equal(360d, BardSequenceSearch.TerminalStock(in refreshed, horizonEndMs), 6);

        // 不截断的旧口径会按"叶子上的剩余"算成 15 跳 = 675：P2 去掉的正是这 315 的假增量。
        Assert.Equal(675d, BardSequenceSearch.TerminalStock(in refreshed), 6);
    }

    // 根帧上终点还没起约束（DoT 刚好 45 秒）：截断版与不截断版逐位相同。
    [Fact]
    public void TheHorizonDoesNotChangeTheStockAtTheRoot()
    {
        var roll = BardRollout.Start(State(causticMs: 45_000, stormMs: 45_000));

        Assert.Equal(675d, BardSequenceSearch.TerminalStock(in roll, 45_000), 6);
        Assert.Equal(
            BardSequenceSearch.TerminalStock(in roll),
            BardSequenceSearch.TerminalStock(in roll, 45_000),
            6);
    }

    // 终点不是 3 000 的整数倍时按整块下界计（±1 跳/DoT 的已知近似）：23 秒窗口 = 7 跳 = 315。
    [Fact]
    public void TheHorizonUsesWholeTickBlocks()
    {
        var roll = BardRollout.Start(State(causticMs: 45_000, stormMs: 45_000));
        roll.Advance(20_000);

        Assert.Equal(315d, BardSequenceSearch.TerminalStock(in roll, 43_000), 6);
    }

    // 叶子越过终点：TerminalStock 记 0（终点之外只剩 Damage，不再补存量）。
    [Fact]
    public void ALeafPastTheHorizonHasNoStock()
    {
        var roll = BardRollout.Start(State(causticMs: 45_000, stormMs: 45_000));
        roll.Advance(50_000);

        Assert.Equal(0d, BardSequenceSearch.TerminalStock(in roll, 45_000), 6);
    }

    // 另一焦点（off-target）走同一条截断：满覆盖时 15×20 + 15×25 = 675，两条焦点合计 1 350。
    [Fact]
    public void TheOffTargetDotsAreCappedByTheSameHorizon()
    {
        var roll = BardRollout.Start(State(causticMs: 45_000, stormMs: 45_000));
        roll.OffCausticRemainingMs = 45_000;
        roll.OffStormRemainingMs = 45_000;
        roll.OffCausticSnapshotMultiplier = 1f;
        roll.OffStormSnapshotMultiplier = 1f;
        roll.OffTargetRemainingLifeMs = -1; // 寿命不可估 → 按满跳剪（与当前目标同一档）

        Assert.Equal(1_350d, BardSequenceSearch.TerminalStock(in roll, 45_000), 6);
        Assert.Equal(1_350d, BardSequenceSearch.TerminalStock(in roll), 6);
    }

    // `Decide` 把终点钉在"根帧 + 45 秒"，再被战斗结束夹住；非有限值按"不知道"处理。
    [Fact]
    public void DecidePinsTheHorizonToTheRootFrameAndTheFightEnd()
    {
        var frame = State(causticMs: 45_000, stormMs: 45_000);
        var root = BardRollout.Start(in frame);
        var search = new BardSequenceSearch();
        ReadOnlySpan<bool> allowed = default;

        search.Decide(Request(
            in root, in frame, Control(), allowed, depth: 4, beamWidth: 4, windowStartRelativeMs: 20_000));
        Assert.Equal(BardRollout.DotDurationMs, search.LastHorizonEndMs);

        search.Decide(Request(
            in root, in frame, Control(), allowed, depth: 4, beamWidth: 4,
            windowStartRelativeMs: 20_000, fightRemainingSec: 10d));
        Assert.Equal(10_000L, search.LastHorizonEndMs);

        search.Decide(Request(
            in root, in frame, Control(), allowed, depth: 4, beamWidth: 4,
            windowStartRelativeMs: 20_000, fightRemainingSec: double.NaN));
        Assert.Equal(BardRollout.DotDurationMs, search.LastHorizonEndMs);
    }

    // ── 装配与口径 ────────────────────────────────────────────────────────────

    // `TerminalStock` **只含 DoT**：资源再满也不进它（资源那四项实测更差，没接进去）。
    [Fact]
    public void TerminalStockIsDotOnly()
    {
        var roll = BardRollout.Start(State(
            soulVoice: 100, repertoire: 3, causticMs: 45_000, stormMs: 45_000, causticSnapshot: 1f, stormSnapshot: 1f));
        roll.BlastReadyRemainingMs = 10_000;
        roll.ResonantReadyRemainingMs = 30_000;

        // 45 秒满覆盖 = 15 跳：烈毒咬箭 15 × 20 + 狂风蚀箭 15 × 25 = 675。
        Assert.Equal(675d, BardSequenceSearch.TerminalStock(in roll), 4);
    }

    // ── B 的歌轴 ────────────────────────────────────────────────────────────

    // 放浪神重唱档只在 songOnBurst 打开、当前歌不是放浪神、且规划窗落在覆盖范围里时存在：
    // 同一份状态，off 不会在第一槽插放浪神，auto 会；规划窗已经过去（或不做开窗规划）时 auto 也不插。
    // 没歌在唱时新档同样优先（auto 从放浪神开始）；爆发被玩家关掉时整档退化，不提前切歌。
    [Fact]
    public void SongPlanOnlyLiftsMinuetWhenThePlannedWindowIsStillCoverable()
    {
        var frame = State(elapsedMs: 100_000) with
        {
            Song = BardSong.MagesBallad,
            SongRemainingMs = 20_000,
        };
        var root = BardRollout.Start(in frame);
        var search = new BardSequenceSearch();
        ReadOnlySpan<bool> allowed = default;

        var off = search.Decide(Request(
            in root, in frame, Control(), allowed, depth: 4, beamWidth: 4,
            windowStartRelativeMs: 5_000, songOnBurst: false));
        Assert.True(off.FirstOgcd != BardAction.WanderersMinuet);

        var auto = search.Decide(Request(
            in root, in frame, Control(), allowed, depth: 4, beamWidth: 4,
            windowStartRelativeMs: 5_000, songOnBurst: true, songWindowStartRelativeMs: 5_000));
        Assert.Equal(BardAction.WanderersMinuet, auto.FirstOgcd);

        // 规划窗已经过去（t_w = now − 5 000，超出 −1 000 的前视容差）：auto 也不重唱。
        var missed = search.Decide(Request(
            in root, in frame, Control(), allowed, depth: 4, beamWidth: 4,
            windowStartRelativeMs: -5_000, songOnBurst: true, songWindowStartRelativeMs: -5_000));
        Assert.True(missed.FirstOgcd != BardAction.WanderersMinuet);

        // 不做开窗规划（NoWindowGate）时没有 t_w 可判：这一档同样不开。
        var noGate = search.Decide(Request(
            in root, in frame, Control(), allowed, depth: 4, beamWidth: 4,
            windowStartRelativeMs: BardSequenceSearch.NoWindowGate, songOnBurst: true,
            songWindowStartRelativeMs: BardSequenceSearch.NoWindowGate));
        Assert.True(noGate.FirstOgcd != BardAction.WanderersMinuet);

        // 没歌在唱时新档同样优先（它排在"没歌在唱时的歌"之前）：auto 的首发是放浪神，
        // off 仍走原来的"没歌"档（按价值取最高的那首）。
        var noSongFrame = State(elapsedMs: 100_000);
        var noSongRoot = BardRollout.Start(in noSongFrame);
        var noSongOff = search.Decide(Request(
            in noSongRoot, in noSongFrame, Control(), allowed, depth: 4, beamWidth: 4,
            windowStartRelativeMs: 5_000, songOnBurst: false));
        var noSongAuto = search.Decide(Request(
            in noSongRoot, in noSongFrame, Control(), allowed, depth: 4, beamWidth: 4,
            windowStartRelativeMs: 5_000, songOnBurst: true, songWindowStartRelativeMs: 5_000));
        Assert.Equal(BardAction.WanderersMinuet, noSongAuto.FirstOgcd);
        Assert.True(noSongOff.FirstOgcd != BardAction.WanderersMinuet);

        // 爆发被玩家关掉（BardControl.BurstBlocked）时歌轴整档退化：即使窗在范围内、放浪神就绪，
        // 也不把放浪神提前（没有爆发窗要对齐，提前切歌只是白丢当前歌的剩余覆盖）。
        var burstOff = new BardControl();
        burstOff.ApplySettings(burstDisabled: true, dotDisabled: false, banned: 0UL);
        var blocked = search.Decide(Request(
            in root, in frame, burstOff, allowed, depth: 4, beamWidth: 4, windowStartRelativeMs: 5_000,
            songOnBurst: true, songWindowStartRelativeMs: 5_000));
        Assert.True(blocked.FirstOgcd != BardAction.WanderersMinuet);
    }

    // ── B1b：oGCD 集合枚举 ──────────────────────────────────────────────────

    // 没有结构动作时，集合是 ∅ / 最优单发 / 最优双发；纯伤害短名单按**叶分边际**排序
    // （当前数值下侧风诱导箭 400 > 九天连箭 260，与即时伤害同序）。
    [Fact]
    public void OgcdOptionsWithoutStructuralActionsAreEmptySingleAndDouble()
    {
        // 歌在唱（不切）、规划窗在 20 秒后（爆发开关过不了开窗门）⇒ 这一槽没有结构动作。
        var frame = State(song: BardSong.MagesBallad, songMs: 20_000);
        var roll = BardRollout.Start(in frame);
        var search = new BardSequenceSearch();
        Span<BardSequenceSearch.OgcdOption> options = stackalloc BardSequenceSearch.OgcdOption[
            BardSequenceSearch.MaxOgcdOptions];

        var count = search.CollectOgcdOptions(
            in roll, in frame, Control(), BardTuning.Prior, 20_000, songOnBurst: false,
            songWindowStartRelativeMs: BardSequenceSearch.NoWindowGate, capacity: 2, options);

        Assert.Equal(3, count);
        Assert.Equal(0, options[0].Count);
        Assert.Null(options[0].First);
        Assert.Equal(1, options[1].Count);
        Assert.Equal(BardAction.Sidewinder, options[1].First);
        Assert.False(options[1].SongPlanFirst);
        Assert.Equal(2, options[2].Count);
        Assert.Equal(options[1].First, options[2].First);
        Assert.Equal(BardAction.EmpyrealArrow, options[2].Second);

        // 集合分支上限是**收益参数**（`OgcdSetBranches`）：上限 1 时只剩第一个集合（∅），
        // 生成顺序与筛选准则不变，只是不展开后面的分支。
        var single = BardTuning.Prior with { OgcdSetBranches = 1 };
        var limited = search.CollectOgcdOptions(
            in roll, in frame, Control(), in single, 20_000, songOnBurst: false,
            songWindowStartRelativeMs: BardSequenceSearch.NoWindowGate, capacity: 2, options);
        Assert.Equal(1, limited);
        Assert.Equal(0, options[0].Count);
    }

    // 结构动作（这里是歌轴的放浪神重唱）永远排在集合第一位，并且**只生成**"结构本身"与
    // "结构 + 边际最高的纯伤害"两个集合；`SongPlanFirst` 跟着第一发走。
    [Fact]
    public void OgcdOptionsWithAStructuralActionPairItWithTheBestDamage()
    {
        var frame = State(elapsedMs: 100_000) with
        {
            Song = BardSong.MagesBallad,
            SongRemainingMs = 20_000,
        };
        var roll = BardRollout.Start(in frame);
        var search = new BardSequenceSearch();
        Span<BardSequenceSearch.OgcdOption> options = stackalloc BardSequenceSearch.OgcdOption[
            BardSequenceSearch.MaxOgcdOptions];

        var count = search.CollectOgcdOptions(
            in roll, in frame, Control(), BardTuning.Prior, 5_000, songOnBurst: true,
            songWindowStartRelativeMs: 5_000, capacity: 2, options);

        Assert.Equal(2, count);
        Assert.Equal(1, options[0].Count);
        Assert.Equal(BardAction.WanderersMinuet, options[0].First);
        Assert.True(options[0].SongPlanFirst);
        Assert.Equal(2, options[1].Count);
        Assert.Equal(BardAction.WanderersMinuet, options[1].First);
        Assert.NotNull(options[1].Second);
        Assert.True(options[1].SongPlanFirst);
    }

    // 容量 1 时不会生成双发集合；容量 0（GCD 已经在转的那一段）什么都不生成。
    [Fact]
    public void OgcdOptionsRespectTheSlotCapacity()
    {
        var frame = State(song: BardSong.MagesBallad, songMs: 20_000);
        var roll = BardRollout.Start(in frame);
        var search = new BardSequenceSearch();
        Span<BardSequenceSearch.OgcdOption> options = stackalloc BardSequenceSearch.OgcdOption[
            BardSequenceSearch.MaxOgcdOptions];

        var single = search.CollectOgcdOptions(
            in roll, in frame, Control(), BardTuning.Prior, 20_000, songOnBurst: false,
            songWindowStartRelativeMs: BardSequenceSearch.NoWindowGate, capacity: 1, options);
        Assert.Equal(2, single);
        Assert.Equal(0, options[0].Count);
        Assert.Equal(1, options[1].Count);
        Assert.Null(options[1].Second);

        var none = search.CollectOgcdOptions(
            in roll, in frame, Control(), BardTuning.Prior, 20_000, songOnBurst: false,
            songWindowStartRelativeMs: BardSequenceSearch.NoWindowGate, capacity: 0, options);
        Assert.Equal(0, none);
    }

    // 没歌、也没有能过开窗门的爆发开关时，两首歌是结构动作（旧档①）：只出"结构本身"这一个集合，
    // 且第一发不是歌轴档（`SongPlanFirst = false`）。
    [Fact]
    public void OgcdOptionsPickBothSongsWhenNothingElseIsStructural()
    {
        var frame = State();
        var roll = BardRollout.Start(in frame);
        var search = new BardSequenceSearch();
        Span<BardSequenceSearch.OgcdOption> options = stackalloc BardSequenceSearch.OgcdOption[
            BardSequenceSearch.MaxOgcdOptions];

        var count = search.CollectOgcdOptions(
            in roll, in frame, Control(), BardTuning.Prior, 20_000, songOnBurst: false,
            songWindowStartRelativeMs: BardSequenceSearch.NoWindowGate, capacity: 2, options);

        Assert.Equal(1, count);
        Assert.Equal(2, options[0].Count);
        Assert.False(options[0].SongPlanFirst);
        Assert.NotNull(options[0].First);
        Assert.NotNull(options[0].Second);
        Assert.NotEqual(
            0, (int)(BardActions.Of(options[0].First!.Value).Tags & BardActionTag.Song));
        Assert.NotEqual(
            0, (int)(BardActions.Of(options[0].Second!.Value).Tags & BardActionTag.Song));
    }

    // 集合枚举不许改调用方的 rollout：结构动作是在内部克隆上打的，`in` 传来的基准必须原样
    // （B1b 复审点名的边界）。
    [Fact]
    public void CollectOgcdOptionsLeavesItsInputRolloutUntouched()
    {
        var frame = State(song: BardSong.MagesBallad, songMs: 20_000);
        var roll = BardRollout.Start(in frame);
        var damage = roll.Damage;
        var caustic = roll.CausticRemainingMs;
        var storm = roll.StormRemainingMs;
        var song = roll.SongRemainingMs;
        var search = new BardSequenceSearch();
        Span<BardSequenceSearch.OgcdOption> options =
            stackalloc BardSequenceSearch.OgcdOption[BardSequenceSearch.MaxOgcdOptions];

        search.CollectOgcdOptions(
            in roll, in frame, Control(), BardTuning.Prior, 20_000, songOnBurst: false,
            songWindowStartRelativeMs: BardSequenceSearch.NoWindowGate, capacity: 2, options);

        Assert.Equal(damage, roll.Damage);
        Assert.Equal(caustic, roll.CausticRemainingMs);
        Assert.Equal(storm, roll.StormRemainingMs);
        Assert.Equal(song, roll.SongRemainingMs);
    }

    // 束宽比集合数小时（1 < 4）：根节点仍然装得下，搜索照样给出决策，不越界也不崩。
    [Fact]
    public void DecideWithABeamNarrowerThanTheOgcdSetCountStillReturnsADecision()
    {
        var frame = State(song: BardSong.MagesBallad, songMs: 20_000);
        var root = BardRollout.Start(in frame);
        var search = new BardSequenceSearch();
        ReadOnlySpan<bool> allowed = default;

        var decision = search.Decide(Request(
            in root, in frame, Control(), allowed, depth: 4, beamWidth: 1, windowStartRelativeMs: 20_000));

        Assert.NotNull(decision.Gcd);
        Assert.True(decision.Score > 0d);
    }

    // ── 攒满再打（完美音调 / 绝峰箭）─────────────────────────────────────────────

    // 完美音调：满层立刻交；不满层只有"**再落一层诗心已经来不及**"才交——判据是下一跳诗心的
    // 实际相位（`MsToNextDotTick`），不是"还差几层 × 3 秒"。后者把"5.5 秒后切歌、下一跳 3 秒后到"
    // 判成来不及，于是 2 层就打了出去；3 秒后那一层又攒回来，切歌前再补一发 1 层——
    // 真机 2026-10-25 的"两层打出去、切歌前又补一层"就是这么来的。
    [Fact]
    public void PitchPerfectWaitsForAFullStackUnlessNoMoreStacksCanLand()
    {
        // 满层（放浪神上限 3）：任何时刻都该交。
        Assert.True(BardSequenceSearch.PitchPerfectDue(BardRollout.Start(State(
            repertoire: 3, song: BardSong.WanderersMinuet, songMs: 30_000)), BardTuning.Prior));

        // 2 层、放浪神还剩 5.5 秒、下一跳 3 秒后：那一跳赶在切歌之前 ⇒ 等它（旧口径在这里会提前交）。
        Assert.False(BardSequenceSearch.PitchPerfectDue(BardRollout.Start(State(
            repertoire: 2, song: BardSong.WanderersMinuet, songMs: 5_500)), BardTuning.Prior));

        // 2 层、只剩 3 秒：下一跳（3 秒后）落在切歌之后 ⇒ 现在交。
        Assert.True(BardSequenceSearch.PitchPerfectDue(BardRollout.Start(State(
            repertoire: 2, song: BardSong.WanderersMinuet, songMs: 3_000)), BardTuning.Prior));

        // 1 层、只剩 2 秒：来不及攒到 3 层 ⇒ 交。
        Assert.True(BardSequenceSearch.PitchPerfectDue(BardRollout.Start(State(
            repertoire: 1, song: BardSong.WanderersMinuet, songMs: 2_000)), BardTuning.Prior));

        // 层数还够攒、时间还长：不交。
        Assert.False(BardSequenceSearch.PitchPerfectDue(BardRollout.Start(State(
            repertoire: 1, song: BardSong.WanderersMinuet, songMs: 20_000)), BardTuning.Prior));

        // 没层、别的歌、没歌：都不交。
        Assert.False(BardSequenceSearch.PitchPerfectDue(BardRollout.Start(State(
            repertoire: 0, song: BardSong.WanderersMinuet, songMs: 2_000)), BardTuning.Prior));
        Assert.False(BardSequenceSearch.PitchPerfectDue(BardRollout.Start(State(
            repertoire: 3, song: BardSong.ArmysPaeon, songMs: 2_000)), BardTuning.Prior));
        Assert.False(BardSequenceSearch.PitchPerfectDue(BardRollout.Start(State(repertoire: 3)), BardTuning.Prior));
    }

    // 绝峰箭：80 点（爆破箭门槛）之前不交；80–99 只在爆发窗 5 秒内打开时压着；满 100 立刻交。
    // 每个档的"每点灵魂之声值多少"见 `ApexArrowDue` 的注释表（80 点是最高的一档）。
    [Fact]
    public void ApexArrowWaitsForTheBlastThresholdAndHoldsOnlyForAnImminentWindow()
    {
        const long noWindow = BardSequenceSearch.NoWindowGate;

        // 门槛以下：不交（20 点那发是 −80）。
        Assert.False(BardSequenceSearch.ApexArrowDue(BardRollout.Start(State(soulVoice: 40)), noWindow, BardTuning.Prior));
        Assert.False(BardSequenceSearch.ApexArrowDue(BardRollout.Start(State(soulVoice: 79)), noWindow, BardTuning.Prior));

        // 80–99：没有窗可等 → 现在交；窗在 5 秒内 → 压着；窗还远 → 现在交。
        Assert.True(BardSequenceSearch.ApexArrowDue(BardRollout.Start(State(soulVoice: 80)), noWindow, BardTuning.Prior));
        Assert.True(BardSequenceSearch.ApexArrowDue(BardRollout.Start(State(soulVoice: 85)), 20_000, BardTuning.Prior));
        Assert.False(BardSequenceSearch.ApexArrowDue(BardRollout.Start(State(soulVoice: 85)), 3_000, BardTuning.Prior));
        // 窗已经开（相对时刻 ≤ 250 的前视容差）：交。
        Assert.True(BardSequenceSearch.ApexArrowDue(BardRollout.Start(State(soulVoice: 85)), 0, BardTuning.Prior));
        Assert.True(BardSequenceSearch.ApexArrowDue(BardRollout.Start(State(soulVoice: 85)), -5_000, BardTuning.Prior));

        // 满 100：窗口再近也立刻交（再攒就是溢出）。
        Assert.True(BardSequenceSearch.ApexArrowDue(BardRollout.Start(State(soulVoice: 100)), 3_000, BardTuning.Prior));

        // 压窗窗口是**收益参数**：同一帧（85 点、窗在 3 秒后），窗口 0 时"不为窗等"（现在交），
        // 10 秒时"等得起"（压着）——这一维真被读到。
        var near = BardRollout.Start(State(soulVoice: 85));
        var noHold = BardTuning.Prior with { ApexHoldForWindowMs = 0 };
        var longHold = BardTuning.Prior with { ApexHoldForWindowMs = 10_000 };
        Assert.True(BardSequenceSearch.ApexArrowDue(in near, 3_000, in noHold));
        Assert.False(BardSequenceSearch.ApexArrowDue(in near, 3_000, in longHold));

        // 开窗提前量也是同一维：窗刚好落在"提前量"以内时直接放行（不再等）。
        var leadWide = BardTuning.Prior with { WindowGateLeadMs = 3_000 };
        Assert.True(BardSequenceSearch.ApexArrowDue(in near, 3_000, in leadWide));
    }

    // P2 之后伶牙俐齿的候选资格只剩两条：**倍率升级**与**快照保住**（`IronJawsMustRefresh`）。
    // "剩余 ≤ 8 秒"这条窗口已随估值终点一起退场：该不该刷由叶分和别的 GCD 比出来。
    // 历史（2026-10-25 真机日志）：152 937 ms 在 buff 里刷过一次，169 841 ms（猛者只剩 0.1 秒）
    // 又刷了一次、两条 DoT 还剩 28 秒——那次纯亏正是"窗口 + 降级刷新"要挡的；现在降级由倍率比挡，
    // 早刷由估值终点挡（刷新不再把尾巴推远）。
    [Fact]
    public void IronJawsIsACandidateOnlyForASnapshotUpgradeOrASafetyRefresh()
    {
        // 28 秒剩余、没 buff、快照不变：不进候选（也不该进——100 本体比不过 220 填充）。
        Assert.False(BardSequenceSearch.IronJawsDue(
            BardRollout.Start(State(causticMs: 28_000, stormMs: 28_000)), State(), BardSequenceSearch.DefaultIronJawsSafetyMs, BardTuning.Prior));

        // 7 秒剩余、快照不变：同样不进候选——到期由烈毒咬箭/狂风蚀箭补，不靠伶牙俐齿。
        Assert.False(BardSequenceSearch.IronJawsDue(
            BardRollout.Start(State(causticMs: 7_000, stormMs: 30_000)), State(), BardSequenceSearch.DefaultIronJawsSafetyMs, BardTuning.Prior));

        // 缺一条 DoT：伶牙俐齿是 `RefreshOnly`，缺的那条由烈毒咬箭/狂风蚀箭补，这一发不该进候选。
        Assert.False(BardSequenceSearch.IronJawsDue(
            BardRollout.Start(State(causticMs: 0, stormMs: 4_000)), State(), BardSequenceSearch.DefaultIronJawsSafetyMs, BardTuning.Prior));

        // 安全冗余触发（最后一件爆发 buff 只剩 1 秒、身上快照还比此刻低）：放行。
        var safety = State(causticMs: 28_000, stormMs: 28_000, ragingMs: 1_000, causticSnapshot: 0.9f, stormSnapshot: 0.9f);
        Assert.True(BardSequenceSearch.IronJawsDue(
            BardRollout.Start(in safety), in safety, BardSequenceSearch.DefaultIronJawsSafetyMs, BardTuning.Prior));

        // 两条还长，但此刻有猛者（倍率 1.15）而身上快照只有 1.0：比值 1.15 **低于** 1.216 的门槛，
        // 光是猛者不值得重拍（那 120 的填充差价压不回来）。
        var raging = State(causticMs: 28_000, stormMs: 28_000, ragingMs: 15_000);
        Assert.False(BardSequenceSearch.IronJawsDue(BardRollout.Start(in raging), in raging, BardSequenceSearch.DefaultIronJawsSafetyMs, BardTuning.Prior));

        // 同一发猛者、身上快照 0.9：1.15 / 0.9 = 1.28 过线 ⇒ 值得重拍。
        var upgrade = State(
            causticMs: 28_000, stormMs: 28_000, ragingMs: 15_000,
            causticSnapshot: 0.9f, stormSnapshot: 0.9f);
        Assert.True(BardSequenceSearch.IronJawsDue(BardRollout.Start(in upgrade), in upgrade, BardSequenceSearch.DefaultIronJawsSafetyMs, BardTuning.Prior));

        // 反过来：身上快照更高（1.5）而此刻只有 1.15，降级刷新不放行。
        var downgrade = State(
            causticMs: 28_000, stormMs: 28_000, ragingMs: 15_000,
            causticSnapshot: 1.5f, stormSnapshot: 1.5f);
        Assert.False(BardSequenceSearch.IronJawsDue(BardRollout.Start(in downgrade), in downgrade, BardSequenceSearch.DefaultIronJawsSafetyMs, BardTuning.Prior));

        // 倍率比门槛是**收益参数**：同一帧（猛者 1.15 / 快照 1.0），门槛降到 1.01 就值得重拍。
        var relaxed = BardTuning.Prior with { DotRefreshRatio = 1.01f };
        Assert.True(BardSequenceSearch.IronJawsDue(
            BardRollout.Start(in raging), in raging, BardSequenceSearch.DefaultIronJawsSafetyMs, in relaxed));
    }

    // **必须补 DoT**（用户设置项 `iron_jaws_safety`，默认 2 秒）只看两个场景，且都要求双 DoT 在场：
    // ① 三件爆发 buff 里最后掉的那件 ≤ 安全冗余，且身上的快照还不如此刻的倍率（趁窗还在重拍）；
    // ② 军神期间双 DoT 里较短的那条 ≤ 安全冗余。
    [Fact]
    public void IronJawsMustRefreshOnlyAtWindowEndOrDuringThePaeon()
    {
        const long safety = 2_000;

        // ① 爆发窗收尾：猛者只剩 1.5 秒、身上快照 1.0、此刻倍率 1.15 ⇒ 必须补。
        var windowEnd = State(causticMs: 28_000, stormMs: 28_000, ragingMs: 1_500);
        Assert.True(BardSequenceSearch.IronJawsMustRefresh(
            BardRollout.Start(in windowEnd), in windowEnd, safety));

        // 同一刻，但身上的快照已经等于此刻的倍率（本轮已经拍过）⇒ 不补：同倍率重拍是纯亏。
        var alreadySnapped = State(
            causticMs: 28_000, stormMs: 28_000, ragingMs: 1_500,
            causticSnapshot: 1.15f, stormSnapshot: 1.15f);
        Assert.False(BardSequenceSearch.IronJawsMustRefresh(
            BardRollout.Start(in alreadySnapped), in alreadySnapped, safety));

        // 猛者还剩 10 秒（窗还长）⇒ 不补。
        var windowOpen = State(causticMs: 28_000, stormMs: 28_000, ragingMs: 10_000);
        Assert.False(BardSequenceSearch.IronJawsMustRefresh(
            BardRollout.Start(in windowOpen), in windowOpen, safety));

        // ② 军神期间：较短那条只剩 1.5 秒 ⇒ 必须补；剩 3 秒 ⇒ 还没到红线。
        var paeonLow = BardRollout.Start(State(causticMs: 1_500, stormMs: 30_000,
            song: BardSong.ArmysPaeon, songMs: 20_000));
        Assert.True(BardSequenceSearch.IronJawsMustRefresh(in paeonLow, State(
            causticMs: 1_500, stormMs: 30_000, song: BardSong.ArmysPaeon, songMs: 20_000), safety));

        var paeonHealthy = BardRollout.Start(State(causticMs: 3_000, stormMs: 30_000,
            song: BardSong.ArmysPaeon, songMs: 20_000));
        Assert.False(BardSequenceSearch.IronJawsMustRefresh(in paeonHealthy, State(
            causticMs: 3_000, stormMs: 30_000, song: BardSong.ArmysPaeon, songMs: 20_000), safety));

        // 放浪神里 Dot 只剩 1.5 秒不算"必须"：那种情况由刷新窗口（≤ 8 秒）接管，走搜索投票。
        var minuetLow = State(causticMs: 1_500, stormMs: 30_000,
            song: BardSong.WanderersMinuet, songMs: 20_000);
        Assert.False(BardSequenceSearch.IronJawsMustRefresh(
            BardRollout.Start(in minuetLow), in minuetLow, safety));

        // 缺一条 DoT：伶牙俐齿补不了缺的那条，不强制（缺的那条归烈毒咬箭/狂风蚀箭）。
        var missing = State(causticMs: 0, stormMs: 1_500, song: BardSong.ArmysPaeon, songMs: 20_000);
        Assert.False(BardSequenceSearch.IronJawsMustRefresh(
            BardRollout.Start(in missing), in missing, safety));

        // 安全冗余 0 = 关掉这条强制。
        var windowEndZero = State(causticMs: 28_000, stormMs: 28_000, ragingMs: 1_500);
        Assert.False(BardSequenceSearch.IronJawsMustRefresh(
            BardRollout.Start(in windowEndZero), in windowEndZero, 0));
    }


    // ── 夹具 ────────────────────────────────────────────────────────────────

    // A5：一次搜索的请求 = 一帧内不变的设置 + 每次搜索变化的四项。这里沿用拆分前 `Decide` 的可选参数
    // 默认值，所以默认组合与旧调用逐位等价。
    private static BardSearchRequest Request(
        in BardRollout root,
        in BardState frame,
        BardControl control,
        ReadOnlySpan<bool> firstSlotAllowed,
        int depth = BardSequenceSearch.DefaultDepth,
        int beamWidth = BardSequenceSearch.DefaultBeamWidth,
        long windowStartRelativeMs = BardSequenceSearch.NoWindowGate,
        bool songOnBurst = false,
        long songWindowStartRelativeMs = BardSequenceSearch.NoWindowGate,
        double? fightRemainingSec = null) =>
        new(root, frame, control, BardTuning.Prior,
            new BardSearchSettings(
                depth, beamWidth, windowStartRelativeMs, songOnBurst, songWindowStartRelativeMs,
                BardSequenceSearch.DefaultIronJawsSafetyMs),
            firstSlotAllowed, fightRemainingSec);

    private static BardControl Control(ulong banned = 0UL)
    {
        var control = new BardControl();
        control.ApplySettings(burstDisabled: false, dotDisabled: false, banned: banned);
        return control;
    }

    private static BardState State(
        long elapsedMs = 0,
        int soulVoice = 0,
        int repertoire = 0,
        long causticMs = 0,
        long stormMs = 0,
        float causticSnapshot = 1f,
        float stormSnapshot = 1f,
        long ragingMs = 0,
        BardSong song = BardSong.None,
        long songMs = 0) =>
        new BardState(
            NowMs: elapsedMs,
            ElapsedMs: elapsedMs,
            Song: song,
            SongRemainingMs: songMs,
            Repertoire: repertoire,
            SoulVoice: soulVoice,
            CodaCount: 0,
            CausticRemainingMs: causticMs,
            StormRemainingMs: stormMs,
            RagingRemainingMs: ragingMs,
            BattleVoiceRemainingMs: 0,
            RadiantFinaleRemainingMs: 0,
            RadiantFinaleStacks: 0,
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
            RemainingWeaveCapacity: 2,
            InCombat: true)
        {
            CausticSnapshotMultiplier = causticSnapshot,
            StormSnapshotMultiplier = stormSnapshot,
        };
}
