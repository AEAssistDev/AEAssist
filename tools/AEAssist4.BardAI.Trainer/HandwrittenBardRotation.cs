using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **手写诗人 ACR（对照组）**：3G 起手 + 一张固定优先级表。存在的唯一目的是给训练出来的策略一个
/// 同一跑道、同一调度器、同一动作目录下的手写基准——"AI 到底比人写的规则表强还是弱"必须有读数，
/// 不能只跟自己比。
///
/// 规则口径（7.0 诗人通用循环，来源是 NGA `tid=41932841` 与 Wotou 的 3G/5G 谱系）：
///   * **起手**：`3g100` —— 倒计时 1.5 秒预铺狂风蚀箭 → 放浪神歌 → 碎心箭 → 烈毒咬箭 → 药 →
///     猛者（后半）→ 爆发射击 → 战斗之声（前半）+ 光明神（后半）→ 填充一击拿九天的插槽 → 返场余音。
    ///     与 `src/AEAssist.ACR.BardAI/Bard/BardOpeners.cs` 的同一份序列逐条一致（这里是手写 ACR 自己的副本，
    ///     因为训练器不引用 ACR 包，也不能引用 `AEAssist.ACR.BardAI` 的 internal 数据）；**改那一边要同步改这里**，
///     否则"AI vs 手写"的对照会同时量到起手差异。
///   * **歌轴**：放浪神 → 贤者 → 军神，按"当前歌剩 2 / 5 / 8 秒"切（45 秒歌 × 3 首必须压进 120 秒复唱周期，
///     所以总得提前 15 秒切；把提前量全给军神 = 让 120 秒爆发落在军神收尾的 10 秒「军神的加护」上）。
///   * **GCD**：双 DoT（缺就补，任一剩 ≤ 3 秒用伶牙俐齿续）→ 爆破箭 / 共鸣箭 / 返场余音（proc）→
///     绝峰箭（灵魂之声 ≥ 80）→ 辉煌箭（鹰眼/纷乱箭）→ 爆发射击。
///   * **oGCD**：猛者 → 战斗之声 → 光明神（≥ 1 种尾声）→ 纷乱箭 → 九天连箭 → 侧风诱导箭 →
///     碎心箭 → 完美音调（诗心 3 层）。
///
/// 它**不是**生产代码：没有设置面板、没有热键、没有手动控制 UI；场景限制（关爆发/关 DoT/禁用）
/// 走包内同一份 <see cref="BardControl.IsBlockedBy"/>，所以"受限局面下这条规则表崩不崩"也是一条真读数。
/// </summary>
public sealed class HandwrittenBardRotation : IRotationCallbackHost
{
    private const string GcdKey = "Gcd:handwritten";
    private const string OgcdKey = "Ogcd:handwritten";
    private const string OpenerKey = "Always:opener";

    /// <summary>手写 3G 起手的 plan key（训练器报告里用）。</summary>
    public const string OpenerPlanKey = "handwritten.3g100";

    private static readonly ResolverRegistration[] Registrations =
    [
        new(OpenerKey, ResolverLane.Always),
        new(GcdKey, ResolverLane.Gcd),
        new(OgcdKey, ResolverLane.Ogcd),
    ];

    // 歌轴：当前歌剩多少毫秒时切下一首（旅 2 秒 / 贤 5 秒 / 军 8 秒 → 43 + 40 + 37 = 120 秒）。
    private const long MinuetCutMs = 2_000;
    private const long BalladCutMs = 5_000;
    private const long PaeonCutMs = 8_000;

    // 伶牙俐齿的续 DoT 窗口：任一条剩不到 3 秒就续（真机上再晚就掉一跳）。
    private const long IronJawsWindowMs = 3_000;

    // 切歌前给歌轴留出的插槽视野：一个 GCD 周期（2.5 秒）加一点余量。
    private const long SongLookaheadMs = 2_600;

    private readonly BardControl _control;
    private readonly IReadOnlyList<PlanDefinition> _plans;
    private readonly OpenerStep[] _steps = OpenerSteps();
    private bool _openerRequested;

    /// <summary>构造。<paramref name="control"/> 由场景写入（关爆发/关 DoT/禁用），与 AI 包共用同一套判据。</summary>
    public HandwrittenBardRotation(BardControl control)
    {
        _control = control;
        _plans = [BuildOpenerPlan()];
    }

    /// <inheritdoc />
    public string Name => "Handwritten Bard (3G)";

    /// <inheritdoc />
    public string Author => "AEAssist4";

    /// <inheritdoc />
    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];

    /// <inheritdoc />
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => Registrations;

    /// <inheritdoc />
    public IReadOnlyList<PlanDefinition> Plans => _plans;

    /// <inheritdoc />
    public ActionCatalog ActionCatalog => BardActions.Catalog;

    /// <summary>场景控制状态（关爆发/关 DoT/禁用名单）。训练器直接写它，与 AI 包走同一条判据。</summary>
    public BardControl Control => _control;

    /// <inheritdoc />
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
    {
        return resolverKey switch
        {
            OpenerKey => RequestOpener(),
            GcdKey => ResolveGcd(frame),
            _ => ResolveOgcd(frame),
        };
    }

    /// <inheritdoc />
    public PlanStepResult AdvancePlan(ICombatFrame frame, long epoch, PlanInvocation invocation)
    {
        if (invocation.PlanKey != OpenerPlanKey)
            return PlanStepResult.Abort(PlanAbortReason.CallbackFault);
        var index = IndexOfStep(invocation.StepKey);
        if (index < 0)
            return PlanStepResult.Abort(PlanAbortReason.CallbackFault);
        return ExecuteStep(frame, _steps[index]);
    }

    /// <inheritdoc />
    public void Dispose() { }

    // ── 起手 ──────────────────────────────────────────────────────────

    private ResolverResult RequestOpener()
    {
        if (_openerRequested)
            return ResolverResult.NoDecision;
        // 手动控制比起手更硬：序列里有被关掉的动作就整段不跑（与 AI 包的 `BardAiPlans.AllowedBy` 同一条）。
        foreach (var step in _steps)
        {
            if (step.Kind is ActionKind.Potion or ActionKind.Item)
                continue;
            if (BardActions.TryParseKey(step.Key, out var action) && _control.IsBlocked(action))
                return ResolverResult.NoDecision;
        }

        _openerRequested = true;
        return ResolverResult.RequestPlan(new PlanRequest(OpenerPlanKey, "handwritten.opener"));
    }

    private PlanStepResult ExecuteStep(ICombatFrame frame, in OpenerStep step)
    {
        var key = new ActionCatalogKey(step.Key);
        // 药水/道具：作者侧不等待，直接交出去；宿主拿不到物品就跳过本步（`PlanStateMachine` 的既定语义）。
        if (step.Kind is ActionKind.Potion or ActionKind.Item)
            return PlanStepResult.Execute(Intent(step, ActionTarget.Self));

        if (FrameQuery.Action(frame, key) is not { Availability: Availability.Available } state)
            return PlanStepResult.Wait;
        if (state.IsUnlocked == false)
            return step.Failure == PlanFailurePolicy.Skip
                ? PlanStepResult.Skip
                : PlanStepResult.Abort(PlanAbortReason.LiveValidation);
        if (state.IsUsable != true)
            return PlanStepResult.Wait;

        return PlanStepResult.Execute(Intent(step, TargetOf(key)));
    }

    // 目标兼容性以动作目录为准：自身技写 Self，其余打当前目标。目录里每一条都有声明，
    // 查不到就退回当前目标（不会凭空造一个 Self 技出来）。
    private static ActionTarget TargetOf(ActionCatalogKey key)
    {
        foreach (var entry in BardActions.Entries)
            if (entry.Key == key)
                return entry.TargetCompatibility == ActionTargetCompatibility.Self
                    ? ActionTarget.Self
                    : ActionTarget.CurrentTarget;
        return ActionTarget.CurrentTarget;
    }

    // 起手步骤的意图：GCD 步带 HoldGcdCycle（这一拍打完不再插东西），oGCD 按声明决定等不等后半段。
    private static ActionIntent Intent(in OpenerStep step, ActionTarget target) => new(
        new ActionCatalogKey(step.Key),
        step.Kind,
        step.Kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd,
        target,
        step.Weave,
        HoldGcdCycle: step.HoldGcdCycle,
        Source: $"handwritten.plan.{step.Key}");

    private int IndexOfStep(string stepKey)
    {
        for (var index = 0; index < _steps.Length; index++)
            if (_steps[index].Key == stepKey)
                return index;
        return -1;
    }

    private PlanDefinition BuildOpenerPlan()
    {
        var declarations = new PlanStepDeclaration[_steps.Length];
        for (var index = 0; index < _steps.Length; index++)
        {
            var step = _steps[index];
            declarations[index] = new PlanStepDeclaration(
                step.StepKey,
                MaxRetries: 2,
                FailurePolicy: step.Failure,
                CountdownOffsetMs: step.CountdownMs);
        }

        return PlanDefinition.Create(OpenerPlanKey, PlanKind.Opener, PlanActivationPolicy.Explicit, 45_000)
            .WithSteps(declarations)
            .WithCallback((frame, context) =>
            {
                var index = IndexOfStep(context.StepKey);
                return index < 0
                    ? PlanStepResult.Abort(PlanAbortReason.CallbackFault)
                    : ExecuteStep(frame, _steps[index]);
            });
    }

    // 步骤声明：StepKey 是 plan 内的键，Key 是 catalog 键（两者在 3G 里同名前缀）。
    // 100 级形状与 `BardOpeners.ThreeG100` 对齐：同一 GCD 的两发 oGCD 第一发 Asap、第二发 SecondHalf；
    // 填充一拍把九天放在返场余音**之前**（九天不依赖光明神 3863）。
    private static OpenerStep[] OpenerSteps() =>
    [
        new("01.stormbite", "stormbite", ActionKind.Gcd, WeaveTiming.Asap, HoldGcdCycle: true, PlanFailurePolicy.Skip, CountdownMs: 1_500),
        new("02.wanderers-minuet", "wanderers-minuet", ActionKind.Ogcd, WeaveTiming.Asap, HoldGcdCycle: false, PlanFailurePolicy.Retry, null),
        new("03.heartbreak-shot", "heartbreak-shot", ActionKind.Ogcd, WeaveTiming.Asap, HoldGcdCycle: false, PlanFailurePolicy.Skip, null),
        new("04.caustic-bite", "caustic-bite", ActionKind.Gcd, WeaveTiming.Asap, HoldGcdCycle: true, PlanFailurePolicy.Skip, null),
        new("05.potion", "potion", ActionKind.Potion, WeaveTiming.Asap, HoldGcdCycle: false, PlanFailurePolicy.Skip, null),
        new("06.raging-strikes", "raging-strikes", ActionKind.Ogcd, WeaveTiming.SecondHalf, HoldGcdCycle: false, PlanFailurePolicy.Retry, null),
        new("07.burst-shot", "burst-shot", ActionKind.Gcd, WeaveTiming.Asap, HoldGcdCycle: true, PlanFailurePolicy.Skip, null),
        new("08.battle-voice", "battle-voice", ActionKind.Ogcd, WeaveTiming.Asap, HoldGcdCycle: false, PlanFailurePolicy.Retry, null),
        new("09.radiant-finale", "radiant-finale", ActionKind.Ogcd, WeaveTiming.SecondHalf, HoldGcdCycle: false, PlanFailurePolicy.Skip, null),
        new("10.burst-shot", "burst-shot", ActionKind.Gcd, WeaveTiming.Asap, HoldGcdCycle: true, PlanFailurePolicy.Skip, null),
        new("11.empyreal-arrow", "empyreal-arrow", ActionKind.Ogcd, WeaveTiming.Asap, HoldGcdCycle: false, PlanFailurePolicy.Skip, null),
        new("12.radiant-encore", "radiant-encore", ActionKind.Gcd, WeaveTiming.Asap, HoldGcdCycle: true, PlanFailurePolicy.Skip, null),
    ];

    // ── 起手之后：GCD 优先级表 ────────────────────────────────────────

    private ResolverResult ResolveGcd(ICombatFrame frame)
    {
        // 没有可攻击目标时一律不出手（与 AI 包同一条下界）。
        if (!FrameQuery.HasAttackableTarget(frame))
            return ResolverResult.NoDecision;
        var state = ReadState(frame);

        // 1. 双 DoT：缺就补；都在但要掉了就伶牙俐齿一次续两条。
        if (!state.DotBlocked)
        {
            if (state.CausticRemainingMs > 0 && state.StormRemainingMs > 0
                && Math.Min(state.CausticRemainingMs, state.StormRemainingMs) <= IronJawsWindowMs
                && Usable(BardAction.IronJaws, frame))
                return Gcd(BardAction.IronJaws);
            if (state.StormRemainingMs <= 0 && Usable(BardAction.Stormbite, frame))
                return Gcd(BardAction.Stormbite);
            if (state.CausticRemainingMs <= 0 && Usable(BardAction.CausticBite, frame))
                return Gcd(BardAction.CausticBite);
        }

        // 2. proc 与资源 GCD：按"这一发现在值多少威力"排。
        if (state.BlastReady && Usable(BardAction.BlastArrow, frame))
            return Gcd(BardAction.BlastArrow);
        if (state.ResonantReady && Usable(BardAction.ResonantArrow, frame))
            return Gcd(BardAction.ResonantArrow);
        if (state.EncoreReady && Usable(BardAction.RadiantEncore, frame))
            return Gcd(BardAction.RadiantEncore);
        if (state.SoulVoice >= 80 && Usable(BardAction.ApexArrow, frame))
            return Gcd(BardAction.ApexArrow);
        if ((state.HawksEye || state.HasBarrageBuff) && Usable(BardAction.RefulgentArrow, frame))
            return Gcd(BardAction.RefulgentArrow);

        // 3. 保底填充。禁不掉（与包内同一条下界）。
        return Gcd(BardAction.BurstShot);
    }

    // ── 起手之后：oGCD 优先级表 ───────────────────────────────────────

    private ResolverResult ResolveOgcd(ICombatFrame frame)
    {
        var state = ReadState(frame);

        // 1. 歌轴：下一首该唱的歌 + 当前歌的切歌阈值。
        if (NextSong(state.Song) is { } next
            && Usable(SongAction(next), frame)
            && (state.Song == BardSong.None || state.SongRemainingMs <= CutMsFor(state.Song)))
            return Ogcd(SongAction(next));

        // 1.5 歌轴留插槽：切歌窗口按 NGA 的 2/5/8 秒，可一个 GCD 周期就是 2.5 秒——如果这一拍把仅剩的
        // 插槽花在碎心/侧风上，切歌就要等下一个周期，而那时歌已经到期（诗心清零 + 空等 120 秒复唱，
        // 实测代价是整场丢 8%）。所以"离切歌不到一个 GCD 周期"时，非歌 oGCD 一律让路。
        if (state.Song != BardSong.None && state.SongRemainingMs <= CutMsFor(state.Song) + SongLookaheadMs)
            return ResolverResult.NoDecision;

        // 2. 爆发四件：有就交（与 AI 包的先验同一个顺序：猛者 → 战斗之声 → 光明神 → 纷乱箭）。
        if (!state.BurstBlocked)
        {
            if (Usable(BardAction.RagingStrikes, frame))
                return Ogcd(BardAction.RagingStrikes);
            if (Usable(BardAction.BattleVoice, frame))
                return Ogcd(BardAction.BattleVoice);
            if (state.CodaCount >= 1 && Usable(BardAction.RadiantFinale, frame))
                return Ogcd(BardAction.RadiantFinale);
            if (Usable(BardAction.Barrage, frame))
                return Ogcd(BardAction.Barrage);
        }

        // 3. 常规 oGCD：九天（15 秒）最值钱，其次侧风（60 秒）与碎心（3 层 × 15 秒）。
        if (Usable(BardAction.EmpyrealArrow, frame))
            return Ogcd(BardAction.EmpyrealArrow);
        if (Usable(BardAction.Sidewinder, frame))
            return Ogcd(BardAction.Sidewinder);
        if (Usable(BardAction.HeartbreakShot, frame))
            return Ogcd(BardAction.HeartbreakShot);
        // 4. 完美音调只打 3 层（1/2 层的威力远低于把这一插留给别的）。
        if (state.Song == BardSong.WanderersMinuet && state.Repertoire >= 3 && Usable(BardAction.PitchPerfect, frame))
            return Ogcd(BardAction.PitchPerfect);
        return ResolverResult.NoDecision;
    }

    private static BardSong NextSong(BardSong song) => song switch
    {
        BardSong.None => BardSong.WanderersMinuet,
        BardSong.WanderersMinuet => BardSong.MagesBallad,
        BardSong.MagesBallad => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet
    };

    // 歌 → 唱它那个动作。歌的文件名（`BardSong`）与动作枚举（`BardAction`）是两套值，
    // 这里只在"下一首是谁"这一处做一次翻译。
    private static BardAction SongAction(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardAction.WanderersMinuet,
        BardSong.MagesBallad => BardAction.MagesBallad,
        _ => BardAction.ArmysPaeon
    };

    private static long CutMsFor(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => MinuetCutMs,
        BardSong.MagesBallad => BalladCutMs,
        _ => PaeonCutMs
    };

    // 可用 = 帧里说就绪 + 没有被场景/玩家关掉。**两个判据分别来自帧与包内 mask**，
    // 与 AI 包的顺序一致（先问玩家禁用，再问就绪不需要——这里只做合取）。
    private bool Usable(BardAction action, ICombatFrame frame) =>
        !_control.IsBlocked(action) && FrameQuery.ActionReady(frame, BardActions.Of(action).Key);

    private static ResolverResult Gcd(BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        return ResolverResult.Execute(new ActionIntent(
            def.Key,
            ActionKind.Gcd,
            ActionLane.Gcd,
            def.Target == ActionTargetCompatibility.Hostile ? ActionTarget.CurrentTarget : ActionTarget.Self,
            WeaveTiming.Asap,
            Source: $"handwritten.gcd.{def.Key.Value}"));
    }

    private static ResolverResult Ogcd(BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        return ResolverResult.Execute(new ActionIntent(
            def.Key,
            ActionKind.Ogcd,
            ActionLane.Ogcd,
            def.Target == ActionTargetCompatibility.Hostile ? ActionTarget.CurrentTarget : ActionTarget.Self,
            WeaveTiming.Asap,
            Source: $"handwritten.ogcd.{def.Key.Value}"));
    }

    // ── 读帧 ──────────────────────────────────────────────────────────

    private readonly record struct FightState(
        BardSong Song,
        long SongRemainingMs,
        int Repertoire,
        int SoulVoice,
        int CodaCount,
        long CausticRemainingMs,
        long StormRemainingMs,
        bool HawksEye,
        bool HasBarrageBuff,
        bool BlastReady,
        bool ResonantReady,
        bool EncoreReady,
        bool BurstBlocked,
        bool DotBlocked);

    private FightState ReadState(ICombatFrame frame)
    {
        var gauge = frame.JobGauge?.Bard ?? default;
        var targetId = frame.CurrentTarget.ObjectId ?? 0;
        var playerId = frame.Player.ObjectId;
        return new FightState(
            gauge.ActiveSong,
            gauge.SongRemainingMs,
            gauge.Repertoire,
            gauge.SoulVoice,
            FrameQuery.CodaCount(gauge),
            targetId == 0 ? 0 : FrameQuery.OwnedStatusRemaining(frame, targetId, BardStatusIds.CausticBite) ?? 0,
            targetId == 0 ? 0 : FrameQuery.OwnedStatusRemaining(frame, targetId, BardStatusIds.Stormbite) ?? 0,
            FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.HawksEye) is not null,
            FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.Barrage) is not null,
            FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.BlastArrowReady) is not null,
            FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.ResonantArrowReady) is not null,
            FrameQuery.OwnedStatusRemaining(frame, playerId, BardStatusIds.RadiantEncoreReady) is not null,
            _control.BurstBlocked,
            _control.DotBlocked);
    }

    // 一条起手步骤的纯值声明。
    private readonly record struct OpenerStep(
        string StepKey,
        string Key,
        ActionKind Kind,
        WeaveTiming Weave,
        bool HoldGcdCycle,
        PlanFailurePolicy Failure,
        long? CountdownMs);
}

