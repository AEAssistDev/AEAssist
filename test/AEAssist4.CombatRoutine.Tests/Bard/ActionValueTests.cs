using AEAssist.ACR.BardAI.Ai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// objective v2 §5（owner 第 4 条）：**除了"这个技能完全无法使用"，不做任何战术 mask**。
/// 候选集只剩 <c>view.Ready &amp;&amp; !IsBlocked</c>；"现在不该用这个"只能由
/// <see cref="BardObservation"/> 的估值表（`ExpectedPotency`）表达。
/// <para>
/// 所以每个被删掉的 mask 门都有两条测试：**Inclusion**（候选集里必须有它——这正是 owner 的要求）
/// 与 **Ordering**（估值仍然把它挡在 argmax 之外）。只测其中一条会漏掉两种失败：
/// 候选被 mask 偷偷拿掉（inclusion 红）、或者 mask 删了估值没跟上（ordering 红，退化循环）。
/// </para>
/// <para>
/// 走真实观测链（`WorldFramePump` → `BardObservation` → `BardPolicy`），与生产 `ResolveGcd`/
/// `ResolveOgcd` 同一套 mask 与打分。权重用 **先验**：这里钉的是"估值 + 特征能不能挡住退化选择"，
/// 不是某一份训练快照的行为（内嵌权重每次重训都会变，断言会变成噪声）。
/// </para>
/// </summary>
public class ActionValueTests
{
    static ActionValueTests() => TrainingWorld.Configure(allowResearch: true);

    // ── Inclusion：这些动作必须**在候选集里** ───────────────────────────

    // 旧 mask：伶牙俐齿只在"任一条 DoT 剩余 ≤8s"或"两条都在 + 爆发 buff 在"时进候选，
    // 否则它连被估值的机会都没有。v2：两条 DoT 各剩 30 秒、身上没有任何爆发 buff，它照样是候选。
    [Fact]
    public void IronJawsIsACandidateWithBothDotsHealthyAndNoBurst()
    {
        var frame = Observe(World(causticRemainingMs: 30_000, stormRemainingMs: 30_000));
        var state = State(frame);
        Assert.InRange(state.CausticRemainingMs, 29_000, 30_000);
        Assert.InRange(state.StormRemainingMs, 29_000, 30_000);
        Assert.Equal(0, state.RagingRemainingMs);
        Assert.Equal(0, state.BattleVoiceRemainingMs);
        Assert.Equal(0, state.RadiantFinaleRemainingMs);

        var policy = PriorPolicy();
        policy.ResolveGcd(frame);

        Assert.Contains(BardAction.IronJaws, GcdCandidates(policy));
    }

    // 旧 mask：有歌时只在"当前歌剩 ≤8s / 没歌"时才让三首歌进候选。v2：歌还剩 30 秒，
    // 三首都是候选（当前歌的复唱没有用掉——这里的量谱是直接铺的，不是唱出来的）。
    [Fact]
    public void AllThreeSongsAreCandidatesWhileASongIsActive()
    {
        var frame = Observe(World(song: BardSong.WanderersMinuet, songRemainingMs: 30_000));
        var state = State(frame);
        Assert.Equal(BardSong.WanderersMinuet, state.Song);
        Assert.InRange(state.SongRemainingMs, 29_000, 30_000);

        var policy = PriorPolicy();
        policy.ResolveOgcd(frame);

        var candidates = OgcdCandidates(policy);
        Assert.Contains(BardAction.WanderersMinuet, candidates);
        Assert.Contains(BardAction.MagesBallad, candidates);
        Assert.Contains(BardAction.ArmysPaeon, candidates);
    }

    // 旧 mask：`HostileCount >= 3` 才放 AoE。v2：只有**一个**敌对目标，两个 AoE GCD 都在候选里。
    // 影噬箭的 proc 前提（鹰眼/纷乱箭）是 `PreconditionsMet` 的事，不是 mask——铺鹰眼让它可放。
    [Fact]
    public void AoeGcdsAreCandidatesWithASingleHostileTarget()
    {
        var frame = Observe(World(hawksEye: true));
        Assert.Equal(1, FrameQuery.CountNearTarget(frame, 6f));

        var policy = PriorPolicy();
        policy.ResolveGcd(frame);

        var candidates = GcdCandidates(policy);
        Assert.Contains(BardAction.Ladonsbite, candidates);
        Assert.Contains(BardAction.Shadowbite, candidates);
    }

    // 旧 mask：`Threat <= 0` 时防御技不进候选。v2：威胁恒 0（木桩、无读条、满血），五个都还是候选。
    [Fact]
    public void DefensiveOgcdsAreCandidatesWithZeroThreat()
    {
        var frame = Observe(World());
        var policy = PriorPolicy();
        // 威胁恒 0（木桩、无读条、满血）——先钉住"这一帧真的没有威胁"。
        policy.ResolveGcd(frame);
        Assert.Equal(0f, State(frame).Threat);

        policy.ResolveOgcd(frame);
        var candidates = OgcdCandidates(policy);
        Assert.Contains(BardAction.Troubadour, candidates);
        Assert.Contains(BardAction.NaturesMinne, candidates);
        Assert.Contains(BardAction.WardensPaean, candidates);
        Assert.Contains(BardAction.SecondWind, candidates);
        Assert.Contains(BardAction.ArmsLength, candidates);
    }

    // 旧 mask：`SoulVoice >= 80` 才进候选。v2：灵魂之声 60（世界前提 ≥20 满足）就是候选。
    [Fact]
    public void ApexArrowIsACandidateAtSixtySoulVoice()
    {
        var frame = Observe(World(soulVoice: 60));
        Assert.Equal(60, State(frame).SoulVoice);

        var policy = PriorPolicy();
        policy.ResolveGcd(frame);

        Assert.Contains(BardAction.ApexArrow, GcdCandidates(policy));
    }

    // ── Ordering：估值仍然把它们挡在 argmax 之外 ─────────────────────────

    // 候选放开了，但"两条 DoT 还剩 30 秒"时快照口径的刷新增量为 0：伶牙俐齿只剩 100 基础威力，
    // 打不过 220 的填充（旧 mask 就是替它做了这个判断）。
    [Fact]
    public void PolicyDoesNotChooseIronJawsWhenBothDotsAreHealthyAndNoBurst()
    {
        var frame = Observe(World(causticRemainingMs: 30_000, stormRemainingMs: 30_000));
        var policy = PriorPolicy();
        policy.ResolveGcd(frame);

        Assert.Contains(BardAction.IronJaws, GcdCandidates(policy));
        Assert.True(policy.LastGcdCandidate != BardAction.IronJaws,
            $"the GCD lane picked Iron Jaws: {policy.LastGcdCandidate}");
        Assert.True(policy.HasGcd, "the GCD lane must still have a filler to submit");
    }

    // 候选放开了，但"当前歌还剩 30 秒"时新歌价值被扣掉 500×30/45 ≈ 333：换歌的分数掉到
    // 与普通 oGCD 同一档，argmax 不是任何一首歌（旧 mask 就是替它做了这个判断）。
    [Fact]
    public void PolicyDoesNotSwitchSongsWhileTheCurrentSongHasThirtySecondsLeft()
    {
        var frame = Observe(World(song: BardSong.WanderersMinuet, songRemainingMs: 30_000));
        var policy = PriorPolicy();
        policy.ResolveOgcd(frame);

        var songs = SongCandidates(policy);
        Assert.Equal(3, songs.Count);
        Assert.True(policy.LastOgcdCandidate is not { } picked || !songs.Contains(picked),
            $"the oGCD lane switched songs: {policy.LastOgcdCandidate}");
    }

    // 单目标时 AoE 按命中数折算（1 发 = 140/200），打不过两条 DoT 与 220 的填充。
    [Fact]
    public void PolicyDoesNotChooseAnAoeGcdWithASingleHostileTarget()
    {
        var frame = Observe(World(hawksEye: true));
        var policy = PriorPolicy();
        policy.ResolveGcd(frame);

        var candidates = GcdCandidates(policy);
        Assert.Contains(BardAction.Ladonsbite, candidates);
        Assert.Contains(BardAction.Shadowbite, candidates);
        Assert.True(policy.LastGcdCandidate != BardAction.Ladonsbite,
            $"the GCD lane picked Ladonsbite against a single target: {policy.LastGcdCandidate}");
        Assert.True(policy.LastGcdCandidate != BardAction.Shadowbite,
            $"the GCD lane picked Shadowbite against a single target: {policy.LastGcdCandidate}");
    }

    // 防御技的价值在 `ExpectedPotency` 里是 0（`_ => 0f`），先验的动作偏置也是负的：
    // 威胁 0 时它进候选但拿不到 argmax。
    [Fact]
    public void PolicyDoesNotChooseADefensiveOgcdWithZeroThreat()
    {
        var frame = Observe(World());
        var policy = PriorPolicy();
        policy.ResolveOgcd(frame);

        var defensive = new[]
        {
            BardAction.Troubadour, BardAction.NaturesMinne, BardAction.WardensPaean,
            BardAction.SecondWind, BardAction.ArmsLength,
        };
        Assert.All(defensive, action => Assert.Contains(action, OgcdCandidates(policy)));
        Assert.True(policy.LastOgcdCandidate is not { } picked || Array.IndexOf(defensive, picked) < 0,
            $"the oGCD lane picked a defensive action with zero threat: {policy.LastOgcdCandidate}");
    }

    // ── 估值本身 ────────────────────────────────────────────────────

    // 绝峰箭按线性威力档定价：0/20 灵魂之声 = 140（下限），100 灵魂之声 = 700，中间单调不减。
    // **低灵魂之声是便宜，不是禁止**——旧表在 <80 时给 0，等价于把 mask 挪进了估值。
    [Fact]
    public void ApexArrowValueIsMonotoneInSoulVoice()
    {
        var soulVoices = new byte[] { 0, 10, 20, 40, 60, 80, 100 };
        var values = new float[soulVoices.Length];
        for (var index = 0; index < soulVoices.Length; index++)
        {
            var observation = new BardObservation();
            observation.Refresh(Observe(World(soulVoice: soulVoices[index])));
            Assert.Equal(soulVoices[index], observation.State.SoulVoice);
            values[index] = observation.View(BardAction.ApexArrow).Potency;
        }

        // 0 / 20 / 100 三个锚点：`Math.Clamp(140 + 7×(灵魂之声−20), 140, 700)`。
        Assert.Equal(140f, values[0]);
        Assert.Equal(140f, values[2]);
        Assert.Equal(700f, values[^1]);
        for (var index = 1; index < values.Length; index++)
            Assert.True(values[index] >= values[index - 1],
                $"Apex Arrow value must not fall with Soul Voice: {values[index - 1]} -> {values[index]}");
    }

    // 换歌估值 = max(0, 新歌价值 − 当前歌价值 × 剩余 / 45 秒)。当前是 500 的放浪神、还剩 44 秒，
    // 换到 480 的贤者：480 − 500×44/45 ≈ −9，钳到 0（**远小于 40**）。同歌保持 60 不变。
    [Fact]
    public void SongValuePaysForTheRemainingSongTime()
    {
        var observation = new BardObservation();
        observation.Refresh(Observe(World(song: BardSong.WanderersMinuet, songRemainingMs: 44_000)));
        var state = observation.State;
        Assert.Equal(BardSong.WanderersMinuet, state.Song);
        Assert.InRange(state.SongRemainingMs, 43_000, 44_000);

        Assert.True(observation.View(BardAction.MagesBallad).Potency < 40f,
            $"switching to Mages Ballad with 44s left on Wanderer's must be priced near zero, got {observation.View(BardAction.MagesBallad).Potency}");
        Assert.Equal(60f, observation.View(BardAction.WanderersMinuet).Potency);
    }

    // ── 脚手架 ──────────────────────────────────────────────────────

    // 先验：固定的、不含训练快照。候选/估值行为在这里必须是**估值**的产物，不是某份权重的巧合。
    private static BardPolicy PriorPolicy() => BardPolicy.Create(BardTuning.Prior);

    // 跑道与 `TrainingWorld` 一致（满级、单目标、无歌），只把要考的那几件事铺进去。
    // `songRemainingMs` / 两条 DoT / 鹰眼都是**直接铺状态**（不是打出来的），于是三首歌的复唱全都没用掉
    // ——这正是"有歌在唱时三首都是候选"要考的形状。
    private static SimulatedCombatWorld World(
        BardSong song = BardSong.None,
        long songRemainingMs = 0,
        byte soulVoice = 0,
        byte repertoire = 0,
        long causticRemainingMs = 0,
        long stormRemainingMs = 0,
        bool hawksEye = false)
    {
        var world = TrainingWorld.Create();
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, new BardGauge(
            song, songRemainingMs, repertoire, soulVoice, BardCoda.None, BardCoda.None, BardCoda.None)));
        var statuses = new List<StatusSnapshot>(3);
        if (causticRemainingMs > 0)
            statuses.Add(Status(TrainingWorld.MainTargetObjectId, BardStatusIds.CausticBite, causticRemainingMs));
        if (stormRemainingMs > 0)
            statuses.Add(Status(TrainingWorld.MainTargetObjectId, BardStatusIds.Stormbite, stormRemainingMs));
        if (hawksEye)
            statuses.Add(Status(TrainingWorld.PartyMemberObjectId, BardStatusIds.HawksEye, 30_000));
        if (statuses.Count > 0)
            world.SetStatuses(statuses.ToArray());
        return world;
    }

    // DoT 挂在目标上、鹰眼挂在自己身上；施加者必须是玩家自己（`OwnedStatusRemaining` 的判据）。
    private static StatusSnapshot Status(ulong targetObjectId, uint statusId, long remainingMs) =>
        new(targetObjectId, statusId, TrainingWorld.PartyMemberObjectId, remainingMs, 1);

    private static BardState State(ICombatFrame frame)
    {
        var observation = new BardObservation();
        observation.Refresh(frame);
        return observation.State;
    }

    // 让这一份世界出版一帧，交给真实观测层；策略的首次观测锚点与世界时钟对齐（新开一场）。
    private static ICombatFrame Observe(SimulatedCombatWorld world)
    {
        var host = new FrameCaptureHost();
        new WorldFramePump(world, host).Run(100, 100, 1);
        return Assert.IsAssignableFrom<ICombatFrame>(host.Frame);
    }

    private static List<BardAction> GcdCandidates(BardPolicy policy) => Candidates(policy, BardActionTag.Gcd);

    private static List<BardAction> OgcdCandidates(BardPolicy policy) => Candidates(policy, BardActionTag.Ogcd);

    private static List<BardAction> Candidates(BardPolicy policy, BardActionTag lane)
    {
        Span<BardCandidateScore> buffer = stackalloc BardCandidateScore[BardActions.Count];
        var count = policy.CopyCandidates(lane, buffer);
        var actions = new List<BardAction>(count);
        for (var index = 0; index < count; index++)
            actions.Add(buffer[index].Action);
        return actions;
    }

    private static List<BardAction> SongCandidates(BardPolicy policy) =>
        OgcdCandidates(policy).FindAll(action => (BardActions.Of(action).Tags & BardActionTag.Song) != 0);

    // 只接一帧、不提交任何东西的观察面；必须声明两条 lane，否则调度器一帧都不问。
    private sealed class FrameCaptureHost : IRotationCallbackHost
    {
        private static readonly ResolverRegistration[] Registrations =
        [
            new(PolicyRotationHost.GcdKey, ResolverLane.Gcd),
            new(PolicyRotationHost.OgcdKey, ResolverLane.Ogcd),
        ];

        public ICombatFrame? Frame { get; private set; }

        public string Name => "action-value-capture";

        public string Author => "AEAssist4";

        public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

        public IReadOnlyList<PlanDefinition> Plans => [];

        public ActionCatalog ActionCatalog => BardActions.Catalog;

        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            Frame ??= frame;
            return ResolverResult.NoDecision;
        }

        public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation) =>
            PlanStepResult.Abort(PlanAbortReason.RequestRejected);

        public void Dispose() { }
    }
}
