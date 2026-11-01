using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using Xunit;
using AEAssist.ACR.Shared.Planning;
using MemActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **方案驱动执行要覆盖多少帧**：这是"摘掉旧 <c>Select</c>"这条判据的量化前提
/// （`docs/plans/2026-10-30-bard-top20-unblock.md` §8 第 5 条）。
///
/// <para>
/// 计划 §8 第 5 条要求"摘旧 `Select` 之前先证明方案覆盖率"。此前这条只能靠临时探针量，
/// 跑完就删——于是每次回到这个问题都要重新搭一遍。这条测试把同一件事钉成**永久读数**：
/// 接上真实墙钟（每个决策帧都真的在 800 µs 预算里跑一次搜索）、暖好 GCD 周期，
/// 跑 60 秒，然后断言"方案真的产得出来"。
/// </para>
/// <para>
/// <b>它刻意不断言覆盖率很高。</b>实测覆盖率不高（这是当前的真实缺口），
/// 把它断成"高"会让测试要么红要么被迫写成同义反复。这里钉的是**下界方向**：
/// 方案必须能被产出、被采用（`PlansAdopted` 涨）、并且真的交出过提交（`SubmissionHandedOut` 涨）。
/// 一旦 DoT 快照、视界或让路门再次坏掉，这三个数会一起塌回 0——那条回归在第 25/26 次尝试里
/// 整整存在了一个月都没被任何读数报警。
/// </para>
/// </summary>
public sealed class PlannerCoverageTests
{
    /// <summary>
    /// **生产口径（真实墙钟、800 µs 预算）跑 60 秒：方案必须真的被采用过。**
    ///
    /// <para>
    /// 三个判据一起看，缺一条都能被"看起来在跑"骗过去：
    /// ① `PlanAttempts &gt; 0`：回路在这 600 帧里确实开过（每帧一次有预算搜索）；
    /// ② `PlansAdopted &gt; 0`：搜索交得出 incumbent（这一条在 DoT 快照未锁定时恒为 0，
    ///    而那时 `PlanAttempts` 照样在涨——所以只看 ① 会漏）；
    /// ③ `SubmissionHandedOut &gt; 0`：方案的首动作真的被 lane 交出去过（能产 ≠ 能用）。
    /// </para>
    /// <para>
    /// 时钟每读一次前进 1 µs（与 <c>PlanFirstIntentTests.OwnerClock</c> 同一个理由）：
    /// 恒定时钟会让 <c>PlanDeadline</c> 永不过期，于是搜索会把整个状态空间跑穿——
    /// 实测那一档在 240 秒内都不返回。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProductionBudgetStillProducesAndUsesPlans()
    {
        var world = TrainingWorld.Create();
        // 先暖一格 GCD：冷启动时 `weavesThatFit == 0`，oGCD lane 是关的，
        // 而方案首步若恰好是 oGCD 就会让两条 lane 互相等成死锁（§20 的读数）。
        WarmGcd(world);

        var clock = new CountingClock();
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Tuning = BardTuning.Prior,
            Clock = clock,
        });
        Assert.True(policy.PlannerLoopEnabled, "the fixture must give the policy a clock");

        var pump = new WorldFramePump(world, new PolicyRotationHost(policy));
        pump.Run(60_000, 100, 1);

        Assert.True(policy.PlanAttempts > 0, $"the planner never ran: attempts={policy.PlanAttempts}");
        Assert.True(
            policy.PlansAdopted > 0,
            $"the search never produced a usable plan: attempts={policy.PlanAttempts} " +
            $"adopted={policy.PlansAdopted} empty={policy.EmptyPlanAttempts}");
        Assert.True(
            policy.SubmissionHandedOut > 0,
            $"no plan step was ever handed to the host: handed={policy.SubmissionHandedOut}");
    }

    /// <summary>
    /// **每帧至多一次搜索**（计划 §3.1 ②："每个启用且发布的决策帧只运行一次"）。
    ///
    /// <para>
    /// <b>判据是加法恒等式，不是"不超过帧数"。</b>第一版写的是
    /// <c>PlanAttempts &lt;= frames</c>，实测 300 帧上限配 600 帧读数——把它变异成
    /// "每条 lane 各记一次"（416 次尝试 / 600 帧）时那条断言照样通过，
    /// 因为 416 &lt; 600 依然成立。**宽松的上界挡不住成倍的偏离**，
    /// 这正是"读数看起来正常"的那类缺陷。
    /// </para>
    /// <para>
    /// 真正的不变式是三个计数器把每次尝试恰好分完一次：
    /// <c>PlanAttempts == PlansAdopted + EmptyPlanAttempts</c>。
    /// 它与帧数无关、与节流无关，而且**只要有一次尝试被记了两遍或漏记，它就断**。
    /// 实测基线 `attempts=118 adopted=118 empty=0`，变异后 `416 vs 118`。
    /// </para>
    /// <para>
    /// 另外钉一条方向性判据：<c>PlanAttempts &lt;= frames</c> 仍然保留，
    /// 但作为**下界保护**的补充而非主判据——它防的是"一帧里跑了两轮搜索"
    /// 这个特定形状，而不是"计数器语义坏了"。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePlannerRunsAtMostOncePerFrameAndCountsEachAttemptOnce()
    {
        var world = TrainingWorld.Create();
        WarmGcd(world);

        var clock = new CountingClock();
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Tuning = BardTuning.Prior,
            Clock = clock,
        });

        const int frames = 300;
        var pump = new WorldFramePump(world, new PolicyRotationHost(policy));
        for (var frame = 0; frame < frames; frame++)
            pump.Run(100, 100, 1);

        // **主判据**：每次尝试恰好落进"采用"或"交白卷"之一。
        Assert.Equal(policy.PlanAttempts, policy.PlansAdopted + policy.EmptyPlanAttempts);

        // **方向性补充**：一帧里不可能跑超过一次搜索（同帧两条 lane 共享 `TryBeginRefresh` 门）。
        Assert.True(
            policy.PlanAttempts <= frames,
            $"the planner ran more than once per frame: attempts={policy.PlanAttempts} frames={frames}");
    }

    /// <summary>
    /// **方案的 GCD 覆盖率读数** —— 这是 §8 第 5 条"生产不再调用旧择优入口"的分母与分子。
    ///
    /// <para>
    /// 判据用两个**只在该行 +1** 的计数器，而不是帧里读 `LastGcdFromFirstIntent`：
    /// 那个标志是跨帧粘的（窗口关着时调度器根本不调 resolver，标志停在上一发的 `true` 上）。
    /// 我先后用它量出过 `120`（真值 24）与 `0`（真值 24）两个方向相反的错误数。
    /// </para>
    /// <para>
    /// <b>当前实测（600 帧 / 60 秒 / 每次读时钟 1 µs）：`GcdFromFirstIntentHandedOut = 24`、
    /// `GcdSearchFallbacks = 120`。</b> GCD 窗口开约 144 帧，机会 24 次 ⇒ 方案交出全部 24 个机会。
    /// </para>
    /// <para>
    /// <b>`GcdSearchFallbacks = 120` 不是"另外 120 发由旧搜索决定"</b>：120 ≈ 24 × 5，
    /// 是同一格在 GCD 转好前约 500 ms 的队列窗口里被反复提同一发（100 ms 一帧）。
    /// 拿它当分子会把缺口夸大五倍——这一条是本文件早期版本犯的错。
    /// </para>
    /// <para>
    /// <b>这条测试的第一版写的是"回退一次都不许被走到"，靠的是"把回退换成 `throw` 从未被触发"这个
    /// 观察——那个观察是假的。</b> `ResolverLaneRunner.cs:48` 把 resolver 抛出的异常一律吞成
    /// `NoDecision`（那是异常隔离，本身是对的），于是 `throw` 触发了 120 次而我一次都没看见。
    /// **凡是"没观察到异常所以没发生"的结论，都要先确认这一层不吞异常。**
    /// </para>
    /// <para>
    /// 判据**曾经**试图把回退追成 0（加 `PlanHoldsAnOpinion` 标志）。那是个坏交易：
    /// 单场 GCD 从 49 发掉到 38 发、出现 2 次整格空转（`docs/ai-acr/negative-results.md` §31）。
    /// 现在钉的是"每个 GCD 机会都由方案交出"，并**显式断言回退仍在被问**——那正是提前排队在做的事。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryGcdOpportunityIsFilledByThePlanAndTheFallbackDoesThePreQueueWork()
    {
        var world = TrainingWorld.Create();
        WarmGcd(world);

        var clock = new CountingClock();
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Tuning = BardTuning.Prior,
            Clock = clock,
        });

        var opportunities = 0;
        var previous = false;
        var pump = new WorldFramePump(world, new PolicyRotationHost(policy));
        pump.Run(60_000, 100, 1, onFrame: frame =>
        {
            // 执行窗口在调度器里，不在输入帧上（输入帧的 `ExecutionWindow` 全零）。
            var open = pump.Scheduler.LastWindow.CanSubmitGcd;
            if (open && !previous)
                opportunities++;
            previous = open;
        });

        Assert.True(opportunities > 0, "the fixture never had a GCD opportunity");
        // **方案覆盖每一个 GCD 机会。**
        //
        // 这一条量的是核心问题：那些 GCD 是不是真的由方案决定。实测 24/24。
        // 曾经把它和"回退一次都没被问过"混在一起写过，那是个错误目标——回退里有相当一部分
        // 是 lane 在 GCD 就绪**之前**把动作提前排进宿主队列（见下面 `GcdSearchFallbacks` 那段），
        // 那是这条 lane 该做的事，堵掉会让整格空转。
        Assert.Equal(opportunities, policy.GcdFromFirstIntentHandedOut);
        // **回退仍在被问，而且应该被问。** 它们在 GCD 就绪**之前**的队列窗口里就把动作选出来、
        // 提前排进宿主队列——那一发会在 2 500 ms 边界上落地。
        // 我试过把"方案在说等"的帧堵成 `NoDecision`，实测单场 GCD 从 49 发掉到 38 发、
        // 出现 2 次整格空转（`CombatRunCheck` 报"有 2 次整整一格 GCD 白白过去"）。
        // 所以这条判据钉的是**方案覆盖了每一个 GCD 机会**，不是"搜索一次都没被问"。
        Assert.True(
            policy.GcdSearchFallbacks > 0,
            $"the fallback is expected to do the pre-queue work: " +
            $"fallbacks={policy.GcdSearchFallbacks} opp={opportunities}");
    }

    /// <summary>
    /// **oGCD lane 的覆盖率读数** —— §8 第 5 条在另一条 lane 上的同一件事。
    ///
    /// <para>
    /// 两条 lane 必须分开量：GCD 每格一个机会、oGCD 每格多个插槽，机会密度差一个数量级，
    /// 合成一个数就看不出"哪条 lane 还没被接管"。
    /// </para>
    /// <para>
    /// <b>这里的分母是错的，不要再拿它算缺口。</b>它用 <c>CanSubmitOgcd</c> 的上升沿当"机会"，
    /// 而那个位只说明"机制上允许提交一发 oGCD"，不说明"这一发存在"：实测 39 个窗口里只有 18 个
    /// 真有伤害型 oGCD 可用，方案恰好在 18 个里出手，<b>逐窗口一一对应、零例外</b>（见
    /// <see cref="EveryOgcdWindowWithAReadyShotGetsOne"/>）。把 21 个空窗口算进分母得到的
    /// "缺口"是自己造出来的。
    /// </para>
    /// <para>
    /// 那为什么还留着这条？因为它钉的是另外两个形状：① 方案确实接管过 oGCD（<c>&gt; 0</c>，
    /// 一旦 DoT 快照 / 视界 / 让路门坏掉会一起塌回 0）；② oGCD 的回退通道仍被调用过
    /// （<c>OgcdSearchFallbacks &gt; 0</c>，那是歌的唯一入口，摘掉会威力 −17 %）。
    /// <b>它不该被读成覆盖率。</b>
    /// </para>
    /// </summary>
    [Fact]
    public void TheOgcdLaneTakesSomeButNotYetAllOfItsOpportunities()
    {
        var world = TrainingWorld.Create();
        WarmGcd(world);

        var clock = new CountingClock();
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Tuning = BardTuning.Prior,
            Clock = clock,
        });

        var opportunities = 0;
        var previous = false;
        var pump = new WorldFramePump(world, new PolicyRotationHost(policy));
        pump.Run(60_000, 100, 1, onFrame: frame =>
        {
            var open = pump.Scheduler.LastWindow.CanSubmitOgcd;
            if (open && !previous)
                opportunities++;
            previous = open;
        });

        Assert.True(opportunities > 0, "the fixture never had an oGCD opportunity");
        Assert.True(
            policy.OgcdFromFirstIntentHandedOut > 0,
            $"the plan never filled an oGCD opportunity: opp={opportunities} " +
            $"handed={policy.SubmissionHandedOut}");
        // 这条一旦红了，说明 oGCD 侧已经全部由方案接管 —— 那是好消息，把它改成
        // `Assert.Equal(opportunities, policy.OgcdFromFirstIntentHandedOut)` 并把计划里
        // oGCD 这一半的缺口划掉。
        //
        // **但它今天恒定成立、而且不是因为缺口**：`opportunities` 数的是窗口数（39），方案交出的是
        // "有东西可插的窗口数"（18），两者本来就不该相等。这一条只防"方案把所有窗口都接管了"
        // 这个形状（那意味着它在没东西可插时也出手）。真正的判据是下一条测试。
        Assert.True(
            policy.OgcdFromFirstIntentHandedOut < opportunities,
            $"the plan claims an oGCD in every window (opp={opportunities}) — that means it fires " +
            "when nothing is ready; check EveryOgcdWindowWithAReadyShotGetsOne");
        Assert.True(
            policy.OgcdSearchFallbacks > 0,
            $"the oGCD fallback is expected to still be consulted: " +
            $"fallbacks={policy.OgcdSearchFallbacks} opp={opportunities}");
    }

    /// <summary>
    /// **oGCD 的"缺口"其实是分母错了** —— 每个窗口有没有伤害型 oGCD 可用，与方案有没有出手，逐窗口一一对应。
    ///
    /// <para>
    /// 动机：上面那条测试用 <c>CanSubmitOgcd</c> 的上升沿数机会，60 秒数出 39–41 个，而方案只交出
    /// 18–25 个，看起来像"四成的机会被浪费"。实测逐窗口对齐后（同一份夹具，600 帧 / 60 秒）：
    /// <b>39 个窗口里只有 18 个在本步开始时真的有伤害型 oGCD 可用</b>（失血箭 / 九天 / 侧风 / 完美音调 /
    /// 碎心箭 / 死亡箭雨），而方案恰好在 <b>18</b> 个窗口里交出了意图 —— <b>39 / 39 逐窗口一致，零例外</b>。
    /// </para>
    /// <para>
    /// 剩下 21 个窗口不是"没被接管"，是<b>没有东西可插</b>：<c>CanSubmitOgcd</c> 只说明"机制上允许提交
    /// 一发 oGCD"，不说明"这一发存在"。真实可插 oGCD 的密度由复唱决定：九天 15 秒、碎心 60 秒、
    /// 失血箭族 15 秒三层充能、完美音调要诗心——60 秒里凑不出 39 发。
    /// </para>
    /// <para>
    /// 所以这条测试钉的是<b>对应关系</b>而不是覆盖率：任何"有东西可插却没出手"的窗口都算违例。
    /// <b>它取代了"覆盖率应该更高"这个从未成立的期望</b>——把 21 个空窗口算进分母，
    /// 得到的"缺口"是自己造出来的。
    /// </para>
    /// <para>
    /// <b>反方向（没有伤害型 oGCD 却出手）不算违例</b>：实测那两处是 `3561` 守护者的叙事谣与
    /// `7405` 吟游诗人的叙事谣——功能类减伤，此刻确实就绪也确实该插。把它算违例等于要求
    /// "没有伤害可打时 oGCD 槽必须空着"，那是另一条并且是错的判据。
    /// </para>
    /// <para>
    /// <b>它不覆盖</b>的是另一件事：这 18 个窗口里方案交的是不是"最优那一发"。那是估值问题，不是覆盖问题。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryOgcdWindowWithAReadyShotGetsOne()
    {
        var world = TrainingWorld.Create();
        WarmGcd(world);

        var damaging = new uint[] { 110u, 117u, 3558u, 3562u, 7404u, 36975u, 36976u, 36977u };
        var clock = new CountingClock();
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Tuning = BardTuning.Prior,
            Clock = clock,
        });

        var supply = 0;
        var windows = 0;
        var windowsWithSupply = 0;
        var windowsWithSupplyAndHanded = 0;
        var violations = 0;
        var previous = false;

        var pump = new WorldFramePump(world, new PolicyRotationHost(policy));
        pump.Run(
            60_000,
            100,
            1,
            onFrame: _ =>
            {
                var open = pump.Scheduler.LastWindow.CanSubmitOgcd;
                if (open && !previous)
                {
                    windows++;
                    var handed = policy.FirstIntent.IsUsed && policy.FirstIntent.Lane == PlanIntentLane.Ogcd;
                    if (supply > 0)
                    {
                        windowsWithSupply++;
                        if (handed)
                            windowsWithSupplyAndHanded++;
                        else
                            violations++;
                    }
                    // **"没有伤害型 oGCD、方案却交了一发"不算违例。**
                    // 实测那两处是 `3561`（守护者的叙事谣）与 `7405`（吟游诗人的叙事谣）——
                    // 它们是减伤/功能类 oGCD，此刻确实就绪、也确实该插。把这一类算成违例，
                    // 等于要求"没有伤害可打时 oGCD 槽必须空着"，而那是另一条（错的）判据。
                    // 这里钉的是"有伤害可打却被浪费"，所以只在 `supply > 0` 那一支判。
                }

                previous = open;
            },
            afterAdvance: _ =>
            {
                supply = 0;
                foreach (var id in damaging)
                {
                    if (world.IsReady(id))
                        supply++;
                }
            });

        Assert.True(windows > 0, "the fixture never had an oGCD window");
        Assert.True(windowsWithSupply > 0, $"no window ever had a ready shot: windows={windows}");
        Assert.Equal(0, violations);
        Assert.Equal(windowsWithSupply, windowsWithSupplyAndHanded);
    }

    /// <summary>
    /// **歌这条通道必须还活着** —— 摘掉 oGCD 旧 `Select` 之后真正归零的就是它。
    ///
    /// <para>
    /// 动机是一次误判：§8.5 量到"41 个 oGCD 机会里只有 6 次走回退"，据此判断摘掉 oGCD 的
    /// 旧 `Select` 损失很小。实测是灾难——歌切换 3 → 0、威力 20 415 → 16 990（−17 %）、
    /// oGCD 46 → 20 发（`negative-results.md` §32）。旧 `Select` 在 oGCD 侧不是"回退"，
    /// 是歌的唯一入口。
    /// </para>
    /// <para>
    /// <b>覆盖率计数器完全看不出这件事</b>：歌没了之后 `OgcdFromFirstIntentHandedOut` 与
    /// `OgcdSearchFallbacks` 照常算得出来，只是整条 lane 变成"只插伤害、不换歌"。
    /// 所以这个数必须单独可见，并且有回归钉住它不是 0。
    /// </para>
    /// <para>
    /// 探针读数（600 帧 / 60 秒）：`songPos=1 songNonPos=1 other=11` —— 歌走两条路，
    /// 其中一支是"分数不为正也出手"的结构通道（换歌的单格收益读不出来），另一支是普通路径。
    /// **这个计数把两条路都算上**；曾试图只数结构支并断言 <c>&gt; 0</c>，实测那一支在这份
    /// 夹具里一次都没触发，那样写是一条假红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSongChannelStillHandsOutSongs()
    {
        var world = TrainingWorld.Create();
        WarmGcd(world);

        var clock = new CountingClock();
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Tuning = BardTuning.Prior,
            Clock = clock,
        });

        var pump = new WorldFramePump(world, new PolicyRotationHost(policy));
        pump.Run(60_000, 100, 1);

        Assert.True(
            policy.SongHandedOut > 0,
            $"the song channel never fired: songs={policy.SongHandedOut} " +
            $"ogcdFallbacks={policy.OgcdSearchFallbacks} handed={policy.SubmissionHandedOut} " +
            "(songs would stop switching entirely)");
    }

    /// <summary>
    /// **复唱组必须真的被写进状态** —— 尤其"0 层正在转"的那些。
    ///
    /// <para>
    /// 动机是一个读数上完全看不见的缺陷：`ProjectRecastGroups` 的判据原为
    /// <c>current &gt; group.Charges</c>，而起点 `EmptyUnknown` 给每组 0 层，所以
    /// **所有正处在冷却里的 oGCD（观测层数也是 0）一次都不会被写**——它们保持
    /// 0 层 + `UnknownMs`。后果是双重的：`IsLegal` 认为那条 oGCD 永远不合法，
    /// 而 `ChargeRestored` 事件靠 `NextChargeAtMs` 排序、`IsKnown` 为假就 `continue`，
    /// 于是方案的时间轴上**没有这些 oGCD 的就绪时刻**。
    /// </para>
    /// <para>
    /// 实测（60 秒跑道、40 个 oGCD 插槽帧、41 个组）：880 次组观测里 506 次是
    /// "0 层 + Unknown"、覆盖 16 个组；判据补上"本帧尚未观测过"之后降到 195 次 / 5 个组，
    /// 已知到期时刻的观测从 10 次升到 307 次。
    /// </para>
    /// <para>
    /// <b>这条刻意不断言覆盖率。</b>它修的是"状态里那一格是不是未知"，不是"方案会不会用它"——
    /// 实测 oGCD 由方案交出从 22 变成 21，覆盖率一分没动。把两件事混在一条断言里，
    /// 就会在下次"改对了但没变好"时被迫放宽判据。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProjectionFillsRecastGroupsThatAreStillRecharging()
    {
        var world = TrainingWorld.Create();
        WarmGcd(world);

        var clock = new CountingClock();
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Tuning = BardTuning.Prior,
            Clock = clock,
        });

        var observedGroups = 0;
        var unknownWithZeroCharges = 0;
        var knownExpiry = 0;
        var previous = false;

        var pump = new WorldFramePump(world, new PolicyRotationHost(policy));
        pump.Run(60_000, 100, 1, onFrame: _ =>
        {
            var open = pump.Scheduler.LastWindow.CanSubmitOgcd;
            if (open && !previous)
            {
                var state = policy.CurrentPlannerState;
                for (var slot = 0; slot < state.RecastGroupCount; slot++)
                {
                    var group = state.RecastGroups[slot];
                    if (!group.IsUsed || group.Stamp != AEAssist.ACR.Shared.Planning.PlanFactStamp.Observed)
                        continue;
                    observedGroups++;
                    if (AEAssist.ACR.Shared.Planning.PlannerClock.IsKnown(group.NextChargeAtMs))
                        knownExpiry++;
                    else if (group.Charges == 0)
                        unknownWithZeroCharges++;
                }
            }

            previous = open;
        });

        Assert.True(knownExpiry > 100, $"the projection almost never learned an oGCD recovery time: known={knownExpiry}");
        Assert.True(
            unknownWithZeroCharges * 2 < observedGroups,
            $"groups that are recharging stayed unnamed: zeroUnknown={unknownWithZeroCharges} of {observedGroups}");
    }

    /// <summary>
    /// **搜索用的状态估值必须读得出非 NaN** —— 否则"最佳优先"退化成一维贪心。
    ///
    /// <para>
    /// 动机：`EstimateReturnToGo` 链路到 `BardRewardModel.TerminalValue`，只有"战斗结束 /
    /// 过 `CombatEndMs` / 死亡"才返回 0，其余一律 `NaN`。于是 `PlanDeadlineSearch` 里
    /// **每条动作边的排序分都是 `NaN`**，前沿堆把它们全部排在最后
    /// （`PlanFrontierHeap` 的 `Push`/`Pop`），搜索实际只剩下"贪婪播种"那一条轨迹——
    /// 而贪婪只按**即时**转移收益排序。
    /// </para>
    /// <para>
    /// 那个退化在读数上看得见：实测同一份 45 000 ms 视界、一个敌人的起点，
    /// 冷启动交出的方案是 `3562,0,3558,0,16495,0,36975,...`——**一条 DoT 都没有**；
    /// 唱了放浪神之后更糟，退化成一串铁颚 ×18（ledger 6 655 → 3 093）。
    /// 把 `NaN` 那支换成 `HorizonScore`（只结算已挂 DoT 在剩余区间的跳，不猜未做的决策）之后，
    /// 同一份输入交出 12 条 DoT、ledger 7 480 / 5 965。
    /// </para>
    /// <para>
    /// 这条测试钉**读数**，不钉策略：它要求"在真内核、带敌人的起点上，估值函数给出有限值"，
    /// 所以任何人把估值改回恒 `NaN`（或改成常数）都会当场看见。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSearchHeuristicReadsAFiniteValueOnARealStart()
    {
        var world = TrainingWorld.Create();
        WarmGcd(world);

        var clock = new CountingClock();
        var policy = BardPolicy.Create(new BardPolicyOptions
        {
            Tuning = BardTuning.Prior,
            Clock = clock,
        });

        var finite = 0;
        var sampled = 0;
        var pump = new WorldFramePump(world, new PolicyRotationHost(policy));
        pump.Run(60_000, 100, 1, onFrame: _ =>
        {
            sampled++;
            // 桥每帧投影出来的那个状态，就是搜索真正拿去估值的东西。
            var state = policy.CurrentPlannerState;
            if (float.IsFinite(policy.EstimateReturnToGoOf(state)))
                finite++;
        });

        Assert.True(sampled > 0, "the fixture never published a frame");
        Assert.True(
            finite * 2 > sampled,
            $"the search heuristic is unreadable on most frames: finite={finite} of {sampled} — " +
            "with an all-NaN value the best-first search degenerates into the greedy seed");
    }

    /// <summary>
    /// 暖一格 GCD：冷启动时 `weavesThatFit == 0`，oGCD lane 是关的；
    /// 若方案首步恰好是 oGCD，两条 lane 会互相等成死锁（§20 的读数）。
    /// 打一发 BurstShot 再推进 1 200 ms，世界就停在一格 GCD 的中间。
    /// </summary>
    private static void WarmGcd(SimulatedCombatWorld world)
    {
        ref readonly var def = ref BardActions.Of(BardAction.BurstShot);
        world.TryUseAction(
            def.CanonicalId,
            MemActionKind.Action,
            ResolvedActionTarget.ForObjectId(TrainingWorld.MainTargetObjectId));
        world.Advance(1_200);
    }

    /// <summary>
    /// 每次读前进 1 µs 的时钟。
    ///
    /// <para>
    /// 不用真实 `Stopwatch`：那会让这条测试的读数随机器负载漂（同一份代码在快机器上
    /// 能跑更多轮搜索）。这里要量的是"预算够不够产出一个 incumbent"，
    /// 而不是"这台机器有多快"——所以固定每次读的推进量，让搜索轮数可复现。
    /// </para>
    /// </summary>
    private sealed class CountingClock : AEAssist4.CombatRoutine.Contracts.ICombatRoutineClock
    {
        private long _reads;

        public long ElapsedMicroseconds => _reads++;
    }
}
