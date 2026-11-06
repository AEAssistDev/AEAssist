using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **W1 的验收网**：位策略资源真的在包里、真的能往返，以及 <see cref="BardTwoLayerResolver"/>
/// 在真实帧上能给出答复（这一层还是影子，生产装配没接线）。
///
/// <para>
/// 这里的判据都成对：资源"读得出来"必须同时"读到的就是那份产物"（逐字节往返），否则一个把权重
/// 全丢掉、只回零模型的实现也能让前半句通过；resolver"给得出动作"必须同时"没有帧就什么都不给"，
/// 否则一个凭空造动作的实现也能过。
/// </para>
/// </summary>
public sealed class TwoLayerResolverTests
{
    // ── 资源往返 ────────────────────────────────────────────────────────────

    /// <summary>
    /// **嵌入资源解析出来的是 10 头 × 34 维的模型，而且序列化回去逐字节相同。**
    ///
    /// <para>
    /// 往返而不是"能解析"：产物是训练器落盘的纯文本，任何一位权重被读错都意味着线上跑的是
    /// 另一套策略，而读数上只会表现为"R 比验收时低一点"。行尾统一成 `\n` 再比——
    /// 仓库是 CRLF，嵌入时会被原样保留。
    /// </para>
    /// </summary>
    [Fact]
    public void TheEmbeddedDirectivePolicyRoundTrips()
    {
        var text = DirectivePolicyResource.ReadText().Replace("\r\n", "\n");
        Assert.False(string.IsNullOrWhiteSpace(text), "the directive policy must be embedded");

        var net = DirectivePolicyResource.Load();
        Assert.Equal(DirectiveNet.InputCount, DirectiveFeatures.Length);
        Assert.Equal(DirectiveNet.OutputCount, BardDirective.BitCount);
        Assert.Equal(text.TrimEnd('\n'), net.Serialize().TrimEnd('\n'));

        // 解析必须真的读了权重，不是回一个零模型：至少有一行偏置离 0 足够远。
        var biases = net.BiasCopy();
        Assert.Contains(biases, bias => Math.Abs(bias) > 1f);
    }

    /// <summary>维度不符或格式不对的文本必须被拒（否则改错文件只会在线上表现为"打得怪"）。</summary>
    [Fact]
    public void AMalformedDirectivePolicyIsRejected()
    {
        var text = DirectivePolicyResource.ReadText().Replace("\r\n", "\n");
        var lines = text.Split('\n');

        // 维度行改成别的数：解析必须失败而不是"按第一行截断"。
        var wrongHeader = (string[])lines.Clone();
        wrongHeader[1] = $"{DirectiveNet.InputCount + 1} {DirectiveNet.OutputCount}";
        Assert.False(DirectiveNet.TryParse(string.Join('\n', wrongHeader), out _));

        // 版本行不认识：同样必须失败（换了权重含义却不换版本正是要挡的）。
        var wrongTag = (string[])lines.Clone();
        wrongTag[0] = "directive-net-v2";
        Assert.False(DirectiveNet.TryParse(string.Join('\n', wrongTag), out _));
    }

    // ── resolver 在真实帧上的答复 ────────────────────────────────────────────

    /// <summary>
    /// **GCD 转好、目标可打时，新 resolver 会交出一发 GCD，并且它是目录里的合法动作。**
    ///
    /// <para>
    /// 只断言"Execute"太弱：一个永远返回第一发填充 GCD 的实现也能过。这里同时钉住
    /// ①判据来自 L1（候选数 > 0）、②动作在 <see cref="BardActions"/> 目录里、
    /// ③交出的 intent 带的是那条动作自己的目录键。
    /// </para>
    /// </summary>
    [Fact]
    public void TheResolverHandsOutACatalogActionWhenTheGcdIsReady()
    {
        var resolver = NewResolver();
        var result = Resolve(resolver, GcdReadyFrame(), lane: PlanActionKind.Gcd);

        Assert.Equal(ResolverOutcome.Execute, result.Outcome);
        Assert.True(resolver.HasGcd, "the lane must report the submission");
        Assert.True(resolver.LastCandidateCount > 0, "the decision must come from L1 candidates");
        Assert.NotEqual(default, resolver.LastGcd);
        Assert.True(BardActions.TryFindByCanonicalId(BardActions.Of(resolver.LastGcd).CanonicalId, out _));
        Assert.Equal(BardActions.Of(resolver.LastGcd).Key, result.Intent.ActionKey);
        Assert.Equal(1, resolver.SubmissionHandedOut);
        Assert.Equal(0, resolver.SubmissionConsumed);
    }

    /// <summary>**没有可攻击目标时两条车道都不出手**：GCD lane 的每一发都对敌，硬选一发只会被宿主拒。</summary>
    [Fact]
    public void NoAttackableTargetMeansNoDecision()
    {
        var resolver = NewResolver();

        // 把目标从实体表里去掉：`FrameQuery.HasAttackableTarget` 读不到它就返回 false。
        var frame = GcdReadyFrame(attackableTarget: false);
        Assert.Equal(ResolverOutcome.NoDecision, Resolve(resolver, frame, lane: PlanActionKind.Gcd).Outcome);
        Assert.False(resolver.HasGcd);

        // 反向对照：同一帧但目标可打时必须出手（否则"永远不出手"也能让上一句通过）。
        Assert.Equal(
            ResolverOutcome.Execute,
            Resolve(NewResolver(), GcdReadyFrame(), lane: PlanActionKind.Gcd).Outcome);
    }

    /// <summary>
    /// **死亡帧一律不出手**，而且不许把上一帧的选择当成这一帧的（`HasGcd` 必须清掉）。
    ///
    /// <para>
    /// 死亡时 GCD 复唱照常走，玩家却按不了键；调用方读 <see cref="BardTwoLayerResolver.HasGcd"/>
    /// 决定要不要用 `LastGcd`，所以这个标志必须每帧重置。
    /// </para>
    /// </summary>
    [Fact]
    public void ADeadPlayerNeverActs()
    {
        var resolver = NewResolver();
        Assert.Equal(ResolverOutcome.Execute, Resolve(resolver, GcdReadyFrame(), lane: PlanActionKind.Gcd).Outcome);

        // 死亡帧必须换一个时刻：同一帧时刻下 `Refresh` 会整段早退（两条车道共用一次刷新），
        // 那样测到的是"同帧复用"，不是"死亡不出手"。真实帧的时刻总是递增的。
        var dead = Resolve(resolver, GcdReadyFrame(dead: true, nowMs: 3_250), lane: PlanActionKind.Gcd);
        Assert.Equal(ResolverOutcome.NoDecision, dead.Outcome);
        Assert.False(resolver.HasGcd);
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    private static BardTwoLayerResolver NewResolver() => new(
        new BardObservation(),
        new BardControl(),
        new BardSessionMemory(),
        new BardRecoveryController(),
        new BardDiagnostics(),
        new PlanConstraintSet(),
        DirectivePolicyResource.Load());

    // 两条车道共用同一份配置：这里只测执行面，时间轴与安全冗余都用默认值。
    private static BardTwoLayerConfig Config => new()
    {
        Timeline = BardTimeline.Empty,
        IronJawsSafetyMs = BardSafetyPolicy.DefaultIronJawsSafetyMs,
    };

    private static ResolverResult Resolve(BardTwoLayerResolver resolver, ICombatFrame frame, PlanActionKind lane)
    {
        var config = Config;
        return lane is PlanActionKind.Gcd
            ? resolver.ResolveGcd(frame, context: null, in config)
            : resolver.ResolveOgcd(frame, context: null, in config);
    }

    /// <summary>
    /// **一格 GCD 刚好转好的帧**：GCD 剩余 0、动画锁 0、两个织入槽都在。
    ///
    /// <para>
    /// `GcdQueueOpenMs` 必须非 null：投影层用它判断"织入容量到底报没报"，留 null 会让
    /// 所有 oGCD 以"容量未知"被挡（那样测到的是缺值语义，不是决策）。
    /// </para>
    /// </summary>
    private static ICombatFrame GcdReadyFrame(bool attackableTarget = true, bool dead = false, long nowMs = 3_000)
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = nowMs;
        harness.Player = harness.Player!.Value with { IsDead = dead };

        // **动作状态表必须喂进去**：投影层只从 `frame.ActionStates` 才知道复唱组有几层充能，
        // 空表会让每一组的充能都读不到，`IsLegal` 于是以"no charge left"拒掉全部动作
        // ——那样测到的是缺值语义，不是决策。这里把包自己的目录原样冻进采样计划。
        harness.ConfigureActions([.. BardActions.Catalog.Entries.Select(entry => new ActionSamplerEntry(
            entry.Key, entry.CanonicalId, (byte)entry.Kind, (byte)entry.TargetCompatibility, entry.RequiresReplacementResolution))]);

        // **目标实体要显式声明敌对且存活**：脚手架默认那一条的 `IsHostile` 是 null（"读不到"），
        // 而 `FrameQuery.HasAttackableTarget` 要求 `IsHostile == true`，于是默认夹具下
        // GCD 车道一定不出手——测到的是缺值语义，不是决策。
        harness.Entities.Clear();
        if (attackableTarget)
        {
            harness.Entities.Add(new EntitySnapshot(
                7, 1, CombatEntityCategory.Hostile, default, 1, 0, null, null, null, null,
                IsTargetable: true, IsHostile: true, IsDead: false, InCombat: true,
                CurrentHp: 1_000_000, MaxHp: 1_000_000, CurrentMp: 0, MaxMp: 0, CurrentTargetObjectId: null));
        }

        ICombatFrame captured = null!;
        Assert.True(harness.Publish(frame =>
        {
            captured = frame with
            {
                ExecutionWindow = new ExecutionWindow(
                    GcdCycle: 1,
                    GcdDurationMs: 2_500,
                    GcdRemainingMs: 0,
                    GcdQueueOpenMs: 0,
                    AnimationLockRemainingMs: 0,
                    EstimatedLatencyMs: 0,
                    SafetyMarginMs: 0,
                    WeaveLockBudgetMs: 600,
                    WeavesThatFit: 2,
                    AllowedWeaves: 2,
                    ConfirmedWeaveCount: 0,
                    SubmittedWeaveReservations: 0,
                    SubmittedReservations: 0,
                    RemainingWeaveCapacity: 2,
                    CanSubmitGcd: true,
                    OgcdQueueOpen: true,
                    CanSubmitOgcd: true,
                    SecondHalfOpen: false,
                    ClosedForCycle: false),
            };
        }));
        return captured;
    }
}

