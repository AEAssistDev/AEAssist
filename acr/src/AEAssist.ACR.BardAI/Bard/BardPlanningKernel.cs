using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 诗人机制内核：把 <see cref="BardKernelActionTable"/> 与 <see cref="BardMechanics"/> 组合成 <see cref="IPlanningKernel"/>。
/// </summary>
/// <para>时间口径：生效时刻 = 提交时刻 + 读条（瞬发不加动画锁）；GCD 从生效时刻起算；连投两发 oGCD 的生效时刻相隔一个动画锁。</para>
/// <para>机制约束全部判在生效时刻上；<c>pruneCandidateDomain</c> 关掉时只去掉被替换的低级形态，不剪决策形状。</para>
public sealed class BardPlanningKernel : IPlanningKernel
{
    private readonly long _horizonMs;
    private readonly long _animationLockMs;
    private readonly PlanConstraintSet? _constraints;

    /// <summary>候选域上的战术剪枝开关；离线求上界时关掉，见构造器文档。</summary>
    private readonly bool _pruneCandidateDomain;

    /// <summary>铺 DoT 的最低跳数（4 跳 = 12 秒）：取两条 DoT 里更宽的下限，只否掉明显跳不完的情形。</summary>
    private const int MinimumDotTicks = 4;

    /// <summary>预拉保护期：会命中目标的动作，伤害落地不得早于开怪前这么多毫秒。</summary>
    private const long PrePullLandingGuardMs = 300;

    /// <summary>按下技能 → 伤害真正生效的延迟（约 1 200 ms）；预拉落地时刻 = 生效时刻 + 它。</summary>
    /// <para>事实表里诗人 GCD 的 CastMs 都是 0，少了这一段就表达不出「提前按下去、让伤害卡在开怪那一瞬落地」。</para>
    private const long PrePullLandingDelayMs = 1_200;

    /// <summary>构造诗人内核。</summary>
    /// <param name="horizonMs">搜索视界。</param>
    /// <param name="animationLockMs">默认动画锁（事实表里每个动作自带，这个只是兜底）。</param>
    /// <param name="constraints">可选约束集；给了就真的生效。</param>
    /// <param name="pruneCandidateDomain">是否启用候选域上的启发式剪枝；离线求上界时必须关掉（被剪掉的域再搜也不是上界）。</param>
    public BardPlanningKernel(
        long horizonMs,
        long animationLockMs = 600,
        PlanConstraintSet? constraints = null,
        bool pruneCandidateDomain = true)
    {
        if (horizonMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(horizonMs), horizonMs, "The horizon must be positive.");
        if (animationLockMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(animationLockMs), animationLockMs, "The animation lock must be positive, otherwise time would not advance.");
        _horizonMs = horizonMs;
        _animationLockMs = animationLockMs;
        _constraints = constraints;
        _pruneCandidateDomain = pruneCandidateDomain;
    }

    /// <inheritdoc />
    public PlanConstraintSet? Constraints => _constraints;

    /// <summary>队伍伤害模板（支援窗系数），默认 <see cref="PlanPartyProfile.Baseline"/>；训练器并行跑多个 episode，所以是实例属性。</summary>
    /// <para>同一内核上的直伤、DoT 快照、转移收益必须看到同一份模板。</para>
    public PlanPartyProfile PartyProfile { get; set; } = PlanPartyProfile.Baseline;

    /// <summary>此刻是否挂着爆发药；药水是道具不是动作，进不了事实表，所以由 <c>BardResolver.Refresh</c> 每帧把它推进来。</summary>
    /// <para>只有「此刻」的 DoT 快照倍率用它：到期时刻与 T+45 的估值不能假设药水还在（它 30 秒就到期）。地址与 <see cref="PartyProfile"/> 相同——运行时事实当参数，
    /// 不往 <see cref="PlannerState"/> 加字段。</para>
    public bool PotionActive { get; set; }

    /// <summary>本内核的机制模型哈希，直接取自 <see cref="BardModelHash.Current"/>。</summary>
    public ulong ModelHash => BardModelHash.Current;
    /// <summary>环境哈希的静态基底：只折构造期常量（视界、动画锁），返回非 0 表示「已计算」。</summary>
    /// <para>不折 constraints.ConstraintVersion：那一位由 <see cref="PlanStateVersions.WithConstraints"/> 独占，折两次会让 ConstraintsChanged 抢先命中。</para>
    /// <para>不折 NowMs：那是进度不是环境，折进去会让每帧都「变了」。</para>
    public ulong EnvironmentHash
    {
        get
        {
            // FNV-1a 起手值；非 0，因此「算过」与「没算」可分。
            var hash = 2166136261UL;

            hash = Fold(hash, (ulong)_horizonMs);
            hash = Fold(hash, (ulong)_animationLockMs);

            return hash;
        }
    }

    /// <summary>这一帧的环境哈希：在 <see cref="EnvironmentHash"/> 上再折敌人数量、时间轴内容与来源/置信度、阶段、每个敌人的身份与可打性。</summary>
    /// <para>只折可打性不折血量（血量归 StateVersion）；时间轴折内容不折条数，生命周期序号必须一起折（ObjectId 会被重生复用）。</para>
    public ulong EnvironmentHashAt(in PlannerState state)
    {
        var hash = EnvironmentHash;

        hash = Fold(hash, (ulong)state.EnemyCount);

        // 时间轴折内容而不只是条数：把"伤害 @600"改成"击退 @600"条数不变、决策会变。
        // 这与 `PlannerState.ValueEquals`/`ComputeCheapKey` 的口径一致，那两处同样按逐格比较。
        hash = Fold(hash, (ulong)state.TimelineEventCount);
        for (var index = 0; index < state.TimelineEventCount; index++)
        {
            var scheduled = state.TimelineEvents[index];
            hash = Fold(hash, (ulong)scheduled.Kind);
            hash = Fold(hash, (ulong)scheduled.AtMs);
            hash = Fold(hash, (ulong)scheduled.EndMs);
            hash = Fold(hash, scheduled.Subject.ObjectId);
            hash = Fold(hash, (ulong)scheduled.Subject.LifecycleOrdinal);

            // 来源与置信度也进：`ValueEquals` 把"观测到的窗口"与"推断出来的窗口"当成不同状态，
            // 而判定层只让可靠戳的窗口否决动作（估计窗口照常放行）。同一时刻、同一区间，
            // 观测 vs 估计一个是硬事实一个是猜测——折成同一个环境就是把猜测当成了证据。
            hash = Fold(hash, (ulong)scheduled.Stamp.Origin);
            hash = Fold(hash, (ulong)scheduled.Stamp.Confidence);
        }

        // 阶段没有生产写入点（见 `PlannerState.Phase` 的注释），折它恒等于折 0。
        // 留着是因为契约把"阶段"算进环境：有写入点之后这里自动就对。
        hash = Fold(hash, (ulong)state.Phase);

        for (var index = 0; index < state.EnemyCount; index++)
        {
            var enemy = state.Enemies[index];
            hash = Fold(hash, enemy.Identity.ObjectId);

            // 生命周期序号必须一起折。契约（`PlanTargetId` 的文档）说得很清楚：
            // 同一个 `ObjectId` 会被游戏复用给重生后的敌人，身份是"对象 + 第几次生命周期"。
            // 只折 `ObjectId` 会把"旧身体"与"新身体"折成同一个环境——而旧身体身上的 DoT 快照
            // 与义务必须随重生作废，这正是这个序号存在的全部理由。
            // 时间轴主体那一支折了它，`ValueEquals` 与 `ComputeCheapKey` 也比了它；
            // 保持环境哈希口径一致。
            hash = Fold(hash, (ulong)enemy.Identity.LifecycleOrdinal);
            hash = Fold(hash, (ulong)(enemy.IsTargetable ? 1 : 0));
            hash = Fold(hash, (ulong)(enemy.IsInvulnerable ? 1 : 0));
        }

        return hash;
    }

    /// <summary>FNV-1a 逐字节折叠，供两份环境哈希共用。</summary>
    private static ulong Fold(ulong current, ulong value)
    {
        for (var shift = 0; shift < 64; shift += 8)
        {
            current ^= (value >> shift) & 0xFFUL;
            current *= 1099511628211UL;
        }

        return current;
    }

    /// <summary>动作 id → 种类查询器，供 <see cref="PlanConstraintSet.DetectConflicts"/> 比较类别禁令与动作义务。</summary>
    /// <para>两者主体数值永不相等，只比数值必然漏检。</para>
    public PlanActionKindResolver ActionKinds => ResolveActionKind;

    // 查不到返回 null（不猜默认值）：猜会把不相干的两条约束报成冲突。
    // 而假冲突会把可行方案说成不可行，比漏检更糟。
    /// <summary>风险预算：只用状态里已有的读数；HP 为 0 才判 <see cref="PlanRiskVerdict.Dies"/>。</summary>
    /// <para>伤害与治疗投影不在 <see cref="PlannerState"/> 里，其余情况一律 <see cref="PlanRiskBudget.Unknown"/>——猜一个会把「不知道」报成「会死」。</para>
    public PlanRiskBudget RiskBudget(in PlannerState state)
    {
        // HP 为 0 ⇒ 最好情况也活不下来（剩余血量必然 ≤ 0）。这是确定的。
        if (state.Hp == 0)
        {
            return PlanRiskBudget.Create(
                hp: 0,
                incomingDamage: 1,
                declaredHealing: 0,
                envelope: 0);
        }

        return PlanRiskBudget.Unknown;
    }

    /// <summary>状态覆盖查询：查动作事实表的 AppliedStatuses，EffectObligation 判定依赖它。</summary>
    public bool AppliesStatus(in PlanAction action, int statusId)
    {
        if (BardKernelActionTable.Find(action.ActionId) is not { } spec)
            return false;
        foreach (var applied in spec.AppliedStatuses)
        {
            if (applied.StatusId == (uint)statusId)
                return true;
        }

        return false;
    }

    private static PlanActionKind? ResolveActionKind(int actionId) =>
        BardKernelActionTable.Find(actionId) is { } spec ? spec.Kind : null;

    /// <summary>给起点状态填一个可攻击的敌人（当前目标与最多两个 focus 由调用方给）。</summary>
    /// <para>Stamp 用 <see cref="PlanFactStamp.Observed"/>：IsActionable 要求可靠戳，用 Estimated 会让这个敌人不可攻击。</para>
    public static void AddTarget(ref PlannerState state, PlanTargetId identity, uint hp = 1_000_000, uint maxHp = 1_000_000)
    {
        if (state.EnemyCount >= PlanCapacity.Enemies)
            throw new InvalidOperationException(
                $"PlanCapacity.Enemies is {PlanCapacity.Enemies}; extra targets must not be silently dropped.");

        state.Enemies[state.EnemyCount++] = new PlanEnemySlot
        {
            Identity = identity,
            Hp = hp,
            MaxHp = maxHp,
            HasKnownHp = true,
            IsTargetable = true,
            IsInvulnerable = false,
            Stamp = PlanFactStamp.Observed
        };
    }

    /// <summary>造一个起点状态：时间 0、GCD 就绪、没在唱歌、时间按事实表的歌时长。</summary>
    public PlannerState CreateStart()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdRemainingMs = 0;
        state.GcdDurationMs = GeneratedFacts.GcdSlotMs;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.Mp = 10_000;
        // 起点状态取内核视界作为战斗终点（夹具/求解器用；生产投影写 UnknownMs）。
        state.CombatEndMs = _horizonMs;
        state.Versions = PlanStateVersions.Initial.WithModelHash(BardModelHash.Current);

        // 量谱初值全部写成「已知的 0」：战斗开始时这些量确实是 0。
        // 留成未知会让所有依赖量谱的动作一律不合法，搜索域直接空掉。
        SetKnown(ref state, PlanGaugeField.ActiveSong, 0);
        SetKnown(ref state, PlanGaugeField.SongRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.Repertoire, 0);
        SetKnown(ref state, PlanGaugeField.SoulVoice, 0);
        SetKnown(ref state, PlanGaugeField.MuseStacks, 0);
        SetKnown(ref state, PlanGaugeField.MuseRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.EthosStacks, 0);
        SetKnown(ref state, PlanGaugeField.EthosRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.CodaMage, 0);
        SetKnown(ref state, PlanGaugeField.CodaArmy, 0);
        SetKnown(ref state, PlanGaugeField.CodaWanderer, 0);

        // 4/5 节拍的全局相位从 0 起算（世界侧的全局相位同样从 0 起）。
        SetKnown(ref state, PlanGaugeField.GlobalProcTicks, 0);

        BuildRecastGroups(ref state, charged: true);

        return state;
    }

/// <summary>显式「什么都不知道」的起点：每个字段留未知，一个都不猜。</summary>
/// <para>与 <see cref="CreateStart"/> 的差别：量谱一个槽都不写（GaugeSlotCount = 0）、复唱层数为 0 且戳未知、
/// CombatEndMs 为 UnknownMs、Hp/MaxHp/Mp 全为 0。</para>
    /// <summary>不保证产出可用的状态：投影负责把它读得到的字段填进去，读不到的留在这里并记进 ProjectionGaps。</summary>
    public PlannerState EmptyUnknown()
    {
        var state = default(PlannerState);
        InitEmptyUnknown(ref state);
        return state;
    }

    /// <summary>就地把 <paramref name="state"/> 重置为「什么都不知道」的起点，消除按值返回 7 KB 拷贝。</summary>
    public void InitEmptyUnknown(ref PlannerState state)
    {
        state = default;
        state.NowMs = 0;
        state.GcdRemainingMs = 0;
        state.GcdDurationMs = GeneratedFacts.GcdSlotMs;
        state.CombatEndMs = PlannerClock.UnknownMs;
        state.Versions = PlanStateVersions.Initial.WithModelHash(BardModelHash.Current);

        BuildRecastGroups(ref state, charged: false);
    }

    /// <summary>按事实表把复唱组建出来。</summary>
    /// <para>容量不够时必须抛，不能 break：少一个组等于那条动作没有冷却，而状态/收益/事件三类断言都不会红。</para>
    /// <para>charged 只为两个起点服务：true = 夹具假设满层可用，false = 投影的「不知道有没有层」；上限与单层时长是模型常数。</para>
    private static void BuildRecastGroups(ref PlannerState state, bool charged)
    {
        // 栈上收集：投影每帧都会走到这里，`new List<int>` 是 368 B/帧的固定账单。
        // 容量上限就是 PlanCapacity.RecastGroups，超了本来就要抛。
        Span<int> seen = stackalloc int[PlanCapacity.RecastGroups];
        var seenCount = 0;
        foreach (var spec in BardKernelActionTable.Actions)
        {
            var groupKey = BardKernelActionTable.GroupKeyOf(spec);
            if (seen[..seenCount].Contains(groupKey))
                continue;
            if (seenCount == seen.Length)
            {
                throw new InvalidOperationException(
                    $"PlanCapacity.RecastGroups is {PlanCapacity.RecastGroups} but the facts table declares "
                    + $"at least {seenCount + 1} distinct recast group keys; the state would silently lose cooldowns.");
            }
            seen[seenCount++] = groupKey;
            var index = state.RecastGroupCount++;
            state.RecastGroups[index] = new PlanRecastSlot
            {
                GroupKey = groupKey,
                Charges = charged ? (byte)Math.Max(1, spec.Charges) : (byte)0,
                MaxCharges = (byte)Math.Max(1, spec.Charges),
                PerChargeMs = spec.RecastMs,
                NextChargeAtMs = PlannerClock.UnknownMs,
                Stamp = charged ? PlanFactStamp.Applied : PlanFactStamp.Unknown
            };
        }
    }

    private static void SetKnown(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);

    /// <summary>合法性：终止态之外，按 硬禁令 → GCD/织入/动画锁 → 预拉落地 → 锁窗 → 目标形状/射程/DoT 跳数 → 复唱 → 量谱前提 逐道判。</summary>
    /// <para>不合法时 <paramref name="reason"/> 给英文原因（进审计与死路记录）；未知读数一律按不合法处理，不放行。</para>
    public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
    {
        var legal = IsLegalCore(in state, in action, out var rejection, checkConstraints: true);
        reason = legal ? null : rejection.Describe();
        return legal;
    }

    /// <summary>与 <see cref="IsLegal"/> 同一条机制判据，但跳过约束集那一道。</summary>
    /// <para>约束只在候选生成处判一次；允许用它的地方只有候选域展开（那里的约束判定紧跟其后、读同一个集合）。</para>
    public bool IsLegalIgnoringConstraints(in PlannerState state, in PlanAction action, out string? reason)
    {
        var legal = IsLegalCore(in state, in action, out var rejection, checkConstraints: false);
        reason = legal ? null : rejection.Describe();
        return legal;
    }

    private bool IsLegalCore(
        in PlannerState state,
        in PlanAction action,
        out PlanRejection rejection,
        bool checkConstraints)
    {
        // 终止状态没有任何合法动作（与 IsTerminal 同一判据）。
        if (IsTerminal(state, _horizonMs))
        {
            rejection = new(PlanRejectionKind.TerminalState);
            return false;
        }

        // 约束集先判：硬禁令是外部意图，机制层没有资格放行。
        if (checkConstraints
            && _constraints is { } constraints
            && constraints.IsProhibited(state.NowMs, action.ActionId, action.Kind, action.Target.Enemy))
        {
            rejection = new(PlanRejectionKind.HardConstraint);
            return false;
        }

        if (action.IsWait)
        {
            if (action.WaitUntilMs <= state.NowMs)
            {
                rejection = new(PlanRejectionKind.WaitNotForward);
                return false;
            }

            if (action.WaitUntilMs > _horizonMs)
            {
                rejection = new(PlanRejectionKind.WaitPastHorizon);
                return false;
            }

            // 等待占的是整段区间，不是一瞬间：点查询会漏掉"在锁开始前发起、整段跨过锁"的情形。
            if (checkConstraints
                && _constraints is { } overConstraints
                && overConstraints.IsProhibitedOver(state.NowMs, action.WaitUntilMs, action.ActionId, action.Kind, action.Target.Enemy))
            {
                rejection = new(PlanRejectionKind.WaitSpansHardLock);
                return false;
            }

            // 时间轴上的锁行动窗口对等待同样是区间判定：整段落在锁之外才合法，端点口径与 IsProhibitedOver 一致。
            if (SpansDeclaredActionLock(state, state.NowMs, action.WaitUntilMs))
            {
                rejection = new(PlanRejectionKind.WaitSpansDeclaredLock);
                return false;
            }

            rejection = PlanRejection.None;
            return true;
        }

        var spec = BardKernelActionTable.Find(action.ActionId);
        if (spec is null)
        {
            rejection = new(PlanRejectionKind.UnknownAction);
            return false;
        }

        if (spec.IsGcd && !state.IsGcdReady)
        {
            // IsGcdReady 对「剩余未知」也返回 false，这里把两种原因分开说。
            rejection = new(state.GcdRemainingUnknown ? PlanRejectionKind.GcdRemainderUnknown : PlanRejectionKind.GcdSlotRunning);
            return false;
        }

        // 织入容量是状态里的读数（WeaveSlotsAvailable + WeaveCapacityKnown）：宿主这一格接不住时把动作排到下一格，
        // 未知（夹具/教师/离线标签）时这条门完全不参与。
        if (!spec.IsGcd && state.WeaveCapacityKnown && state.WeaveSlotsAvailable <= 0)
        {
            rejection = new(PlanRejectionKind.NoWeaveSlot);
            return false;
        }

        // 动画锁挡所有动作，GCD 也挡（世界侧 UseAction 对三种 kind 一视同仁地抬高它）。
        if (state.AnimationLockUnknown)
        {
            // 剩余未知时不许当成「没有动画锁」：UnknownMs 是 long.MinValue，裸比 > 0 会放行每一发。
            rejection = new(PlanRejectionKind.AnimationLockUnknown);
            return false;
        }

        if (state.AnimationLockRemainingMs > 0)
        {
            rejection = new(PlanRejectionKind.AnimationLockRunning);
            return false;
        }

        // 时间轴按生效时刻判，不按发起时刻判：EffectiveInstantOf 与 ApplyAction 结算复唱/跳伤是同一个算式。
        var effectiveMs = EffectiveInstantOf(state.NowMs, spec);

        // 预拉：会命中目标（Potency > 0 或 RequiresHostileTarget）的动作，落地时刻 = 生效时刻 + PrePullLandingDelayMs，
        // 不得早于开怪前 PrePullLandingGuardMs：剩 1 500 ms 按下恰好踩线，剩 1 600 ms 按下就被拒。
        // 自身 buff、药水、位移在开怪前生效没有副作用，不受这条门约束。
        if (state.InCountdown)
        {
            var pullAtMs = state.PullAtMs;
            if (PlannerClock.IsKnown(pullAtMs))
            {
                var hitsTarget = spec.Potency > 0f || BardKernelActionTable.RequiresHostileTarget(spec);
                if (hitsTarget)
                {
                    var landingMs = effectiveMs + PrePullLandingDelayMs;
                    var earliestAllowedMs = pullAtMs - PrePullLandingGuardMs;
                    if (landingMs < earliestAllowedMs)
                    {
                        rejection = new(PlanRejectionKind.PrePullTooEarly, Value: landingMs, Limit: earliestAllowedMs, Extra: pullAtMs);
                        return false;
                    }
                }
            }
        }

        if (state.IsInsideDeclaredActionLockWindow(effectiveMs))
        {
            rejection = new(PlanRejectionKind.DeclaredActionLockWindow);
            return false;
        }

        // 目标形状：声明「挂到目标身上」的动作必须指向一个此刻可行的敌人，其余动作不接受敌对目标。
        var requiresHostile = BardKernelActionTable.RequiresHostileTarget(spec);
        if (requiresHostile != action.Target.IsEnemy)
        {
            rejection = new(requiresHostile ? PlanRejectionKind.NeedsHostileTarget : PlanRejectionKind.HostileTargetNotAccepted);
            return false;
        }

        if (requiresHostile)
        {
            var enemyIndex = state.IndexOfEnemy(action.Target.Enemy);
            if (enemyIndex < 0)
            {
                rejection = new(PlanRejectionKind.TargetNotInEnemyTable);
                return false;
            }

            if (!state.Enemies[enemyIndex].IsActionable)
            {
                rejection = new(PlanRejectionKind.TargetNotActionable);
                return false;
            }

            // 已声明的可攻击区间比槽位读数更窄时以区间为准；null（时间轴什么都没说）时放行。
            // 按生效时刻与目标一起判：只按时刻判会让给 A 声明的窗口把打 B 的动作也挡掉。
            if (state.IsInsideDeclaredTargetableWindow(effectiveMs, action.Target.Enemy) == false)
            {
                rejection = new(PlanRejectionKind.OutsideDeclaredTargetableWindow);
                return false;
            }

            // 时间轴宣布的不可选中区间，按生效时刻否决：槽位管「现在能不能打」，这条管「这一发落地时能不能打」。
            if (state.IsInsideDeclaredUntargetableWindow(effectiveMs, action.Target.Enemy))
            {
                rejection = new(PlanRejectionKind.InsideDeclaredUntargetableWindow);
                return false;
            }

            // 射程：距离未知时不判（不知道就不要据此拒绝，但也不当成在射程内）。
            var distance = state.Enemies[enemyIndex].DistanceMilliYalms;
            if (distance >= 0 && spec.RangeYalms > 0f && distance > spec.RangeYalms * 1_000f)
            {
                rejection = new(PlanRejectionKind.OutOfRange, Value: distance, Limit: (long)(spec.RangeYalms * 1_000f));
                return false;
            }

            // DoT 要跳得完才铺：寿命未知时放行，低于 MinimumDotTicks 判不合法。
            // 估值按 ExpiresAtMs 算满跳、不知道目标会先走，不拦就会优先挑快死的目标。
            if (BardKernelActionTable.IsDotAction(spec))
            {
                var ticks = state.Enemies[enemyIndex].DotTicksWithin(GeneratedFacts.DotDurationMs, GeneratedFacts.DotTickMs);
                if (ticks < MinimumDotTicks)
                {
                    rejection = new(PlanRejectionKind.TooFewDotTicks, Value: ticks, Limit: MinimumDotTicks);
                    return false;
                }
            }
        }

        // 复唱组：至少一层可用。
        var groupKey = BardKernelActionTable.GroupKeyOf(spec);
        var groupIndex = state.IndexOfRecastGroup(groupKey);
        if (groupIndex >= 0 && state.RecastGroups[groupIndex].Charges == 0)
        {
            rejection = new(PlanRejectionKind.NoRecastCharge);
            return false;
        }

        // 量谱前提。读不到的量按不合法处理（未知不可当成满足）。
        foreach (var condition in spec.Preconditions)
        {
            if (!BardMechanics.Satisfies(state, condition))
            {
                rejection = new(PlanRejectionKind.GaugePrecondition, Detail: condition.Kind);
                return false;
            }
        }

        rejection = PlanRejection.None;
        return true;
    }

    /// <inheritdoc />
    public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
    {
        // 终止状态没有任何合法延续，直接委托 IsTerminal 统一判据。
        if (IsTerminal(state, _horizonMs))
        {
            truncated = false;
            return 0;
        }

        // 义务已经错过 ⇒ 这一刻起没有任何合法延续，返回 0 让搜索记成死路。
        if (state.MissedObligationCount > 0)
        {
            truncated = false;
            return 0;
        }
        var written = 0;
        var total = 0;

        // 归属门：玩家/外部按住的动作不进候选——玩家自己会打，规划器再挑一次等于把同一发算两次。
        // 它仍然合法（IsLegal 已放行），所以冲突时照样是可行性证据。
        var ownershipConstraints = _constraints;

        // 敌对目标的候选：每个可行的敌人各一发。没有可用敌人时，需要目标的动作整类缺席——
        // 那是真实的域收缩，不是截断，所以不置 truncated。
        Span<PlanTargetId> targets = stackalloc PlanTargetId[PlanCapacity.Enemies];
        var targetCount = 0;
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].IsActionable)
                targets[targetCount++] = state.Enemies[index].Identity;
        }

        foreach (var spec in BardKernelActionTable.Actions)
        {
            // 被替换掉的低级形态不进候选域：事实表里 97 与 16495 是同一槽位的两种形态，包的动作目录只认后者。
            if (BardKernelActionTable.IsSuperseded(spec.ActionId))
                continue;

            // oGCD 不因「GCD 已就绪」被排除：这判的不是能不能打，而是这一格接不接得住。
            // 放进 IsLegal 会让内核与世界分叉；放进候选域会让 CandidateDomainCoversEveryActionKind 看不到 Ogcd。

            // 候选域只过三种判据：被替换的低级形态、IsLegal、归属门；决策形状的剪枝由时间轴与约束集表达。
            if (BardKernelActionTable.RequiresHostileTarget(spec))
            {
                for (var index = 0; index < targetCount; index++)
                {
                    var aimed = PlanAction.Of(spec.ActionId, spec.Kind, PlanTarget.EnemyOf(targets[index]));
                    if (!IsLegalCore(in state, in aimed, out _, checkConstraints: true))
                        continue;

                    if (ownershipConstraints is { } aimedOwners && aimedOwners.IsHeldByPlayerOrExternal(
                        state.NowMs, aimed.ActionId, aimed.Kind, aimed.Target.Enemy))
                    {
                        continue;
                    }

                    total++;
                    if (written < destination.Length)
                        destination[written++] = aimed;
                }

                continue;
            }

            var action = PlanAction.Of(spec.ActionId, spec.Kind, PlanTarget.Self);
            if (!IsLegalCore(in state, in action, out _, checkConstraints: true))
                continue;

            if (ownershipConstraints is { } selfOwners && selfOwners.IsHeldByPlayerOrExternal(
                state.NowMs, action.ActionId, action.Kind, action.Target.Enemy))
            {
                continue;
            }

            total++;
            if (written < destination.Length)
                destination[written++] = action;
        }

        // 等待也是一等动作：等到下一个 GCD 就绪。剩余未知时按最保守的整轮 GCD 时长等一次，
        // 不凭空宣布「再等一个动画锁就好了」。
        var gcdReadyAt = state.GcdRemainingUnknown
            ? state.NowMs + Math.Max(_animationLockMs, state.GcdDurationMs)
            : state.NextGcdAtMs;
        var waitAt = gcdReadyAt > state.NowMs ? gcdReadyAt : state.NowMs + _animationLockMs;
        var wait = PlanAction.Wait(waitAt);
        if (wait.WaitUntilMs <= _horizonMs && IsLegalCore(in state, in wait, out _, checkConstraints: true))
        {
            total++;
            if (written < destination.Length)
                destination[written++] = wait;
        }

        // 「写满了」与「域正好这么大」必须可分辨：不报告截断就是让一次缩水的搜索自称穷举。
        truncated = total > destination.Length;
        return written;
    }

    /// <summary>求积路径的动作转移：结算与 <see cref="ApplyAction"/> 是同一份 <c>ApplyCore</c>，差异只在随机裁决方式；返回 <c>false</c> 表示这一发无效。</summary>
    public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
    {
        // 求积路径：结算规则与 ApplyAction 是同一份 ApplyCore。
        var emitter = new PlanEventEmitter(
            sink: null,
            epoch: 0,
            PlanRandomPolicy.Quadrature,
            PlanRandomOutcome.None);

        return ApplyCore(state, action, ref emitter, out nextState, out effectiveAtMs);
    }

    /// <summary>动作结算的唯一实现处：Apply（求积、无事件）与 ApplyAction（可裁决、可发事件）都走这里。</summary>
    private bool ApplyCore(
        in PlannerState state,
        in PlanAction action,
        ref PlanEventEmitter emitter,
        out PlannerState nextState,
        out long effectiveAtMs)
    {
        // 热路径只拷贝一次 7 KB：之后全部在 nextState 上原址修改，消除 Clone / conditionState / 出口回写 3 次整结构拷贝。
        nextState = state;
        effectiveAtMs = state.NowMs;

        if (action.IsWait)
        {
            BardMechanics.AdvanceTo(ref nextState, action.WaitUntilMs, ref emitter);
            effectiveAtMs = action.WaitUntilMs;
            return !emitter.Stopped;
        }

        var spec = BardKernelActionTable.Find(action.ActionId);
        if (spec is null)
            return false;

        // 生效时刻：读条动作加读条时长，瞬发动作就在提交时刻。
        var effective = EffectiveInstantOf(state.NowMs, spec);
        effectiveAtMs = effective;

        // 先把时间推进到生效时刻：到期、恢复、跳伤都在这一段里结算，且可能跨过诗心边界。
        BardMechanics.AdvanceTo(ref nextState, effective, ref emitter);
        if (emitter.Stopped)
        {
            nextState = state;
            return false;
        }

        // 复唱组：用掉一层，并让这一发的单次复唱跟着此刻的动作速度走（动作速度唯一的落点）。
        var groupKey = BardKernelActionTable.GroupKeyOf(spec);
        var groupIndex = nextState.IndexOfRecastGroup(groupKey);
        if (groupIndex >= 0)
        {
            var perCharge = spec.RecastMs;
            if (spec.IsGcd)
            {
                // 基准档读 GeneratedFacts.GcdSlotMs，不是 state.GcdDurationMs：后者是上一发算出来的结果，
                // 拿它再乘一次速度就是二次缩放。
                var baseline = GeneratedFacts.GcdSlotMs;
                perCharge = (long)Math.Round(baseline * BardMechanics.ActionSpeedMultiplier(in nextState));
            }

            nextState.RecastGroups[groupIndex].ConsumeCharge(effective, perCharge);
        }

        // GCD 的剩余量从复唱槽派生，不另存一份算术。
        if (spec.IsGcd && groupIndex >= 0)
        {
            var group = nextState.RecastGroups[groupIndex];
            nextState.GcdDurationMs = group.PerChargeMs;
            nextState.GcdRemainingMs = group.RemainingToNextChargeMs(effective);
        }
        else if (spec.IsGcd)
        {
            // 没有 GCD 复唱组（事实表没给 GCD 分组时）：退回基准档乘速度。
            var gcd = (long)Math.Round(GeneratedFacts.GcdSlotMs * BardMechanics.ActionSpeedMultiplier(in nextState));
            nextState.GcdDurationMs = gcd;
            nextState.GcdRemainingMs = gcd;
        }

        // 动画锁每一发都要设，GCD 也一样：它挡的是「这一发之后还能不能马上再按」。
        nextState.AnimationLockRemainingMs = Math.Max(nextState.AnimationLockRemainingMs, spec.AnimationLockMs);

        // 条件快照：世界侧在改量谱之前拍下 castGauge，这里仅拍 20 B 标量快照（而非 7 KB 整状态拷贝）。
        // 唯一消费者是 empyreal-arrow 的 active-song != 0 与 apex-arrow 的「灵魂之声 ≥ 80 才授予爆破箭预备」。
        var conditionSnapshot = BardMechanics.CastConditionSnapshot.Capture(in nextState);

        // 量谱效果：换歌、加减诗心/灵魂之声、清尾声。
        ApplyGaugeEffects(ref nextState, spec, effective, in conditionSnapshot);

        // 状态施加：按世界的三段顺序——量谱效果 → 状态；量谱条件读的是上面的前置快照。
        if (!ApplyStatuses(ref nextState, spec, action, effective, in conditionSnapshot, ref emitter, PartyProfile, PotionActive))
        {
            nextState = state;
            return false;
        }

        // 与世界相同：二选一资源按声明顺序消耗首个存在项，不双吃。
        foreach (var consumed in spec.ConsumedStatuses)
        {
            if (BardMechanics.IndexOfSelfStatus(in nextState, consumed) < 0)
                continue;
            BardMechanics.ConsumeSelfStatus(ref nextState, consumed);
            if (spec.ConsumeOnlyFirstAvailableStatus)
                break;
        }

        // 义务推进：这一发的生效效果可能完成一条动作义务 / 效果义务 / 触发要求。
        // 放在状态定稿之前（义务进度是状态的一部分），判的是生效时刻。
        BardMechanics.AdvanceObligations(ref nextState, spec.ActionId, effective, effective, action.Target.Enemy);

        return true;
    }

    /// <summary>施加本动作声明的状态；返回 <c>false</c> 表示状态表满了——那是一次失败，不是静默跳过。</summary>
    /// <para>proc 节拍里的「第几次提交」读 <see cref="PlannerState.ActionUseCounts"/>：按动作 id 记成功提交次数（世界侧 _usedActionCounts 同口径）。</para>
    /// <para>计数对所有动作生效，未声明状态的动作同样记一次。</para>
    private static bool ApplyStatuses(
        ref PlannerState state,
        in BardActionSpec spec,
        in PlanAction action,
        long effectiveAtMs,
        in BardMechanics.CastConditionSnapshot conditionSnapshot,
        ref PlanEventEmitter emitter,
        PlanPartyProfile partyProfile,
        bool potionActive)
    {
        var useOrdinal = state.ActionUseCountOf(spec.ActionId) + 1;
        var target = action.Target.IsEnemy ? action.Target.Enemy : PlanTargetId.None;
        var bonus = BardMechanics.PlanStatusBonus.At(in state, effectiveAtMs, partyProfile, potionActive);

        if (spec.AppliedStatuses.Length == 0)
        {
            // 没有状态要挂，但这一发确实发生了：次数照记。
            state.RecordActionUse(spec.ActionId);
            return true;
        }

        // proc 裁决只算一次、两个循环共用：判据是随机的，两处各判一次会抽到两个不同结果。
        Span<int> applied = stackalloc int[spec.AppliedStatuses.Length];
        var appliedCount = 0;
        for (var index = 0; index < spec.AppliedStatuses.Length; index++)
        {
            var status = spec.AppliedStatuses[index];
            var procAllowed = BardMechanics.JudgeProcForStatus(status, effectiveAtMs, useOrdinal, ref emitter);
            if (!BardMechanics.ShouldApplyStatus(in state, in conditionSnapshot, status, procAllowed, target))
                continue;
            applied[appliedCount++] = index;
        }

        // 这一发里有判定没被裁决：整发不提交（连"次数"也不记——那一发没有发生）。
        if (emitter.Stopped)
            return false;

        for (var index = 0; index < appliedCount; index++)
        {
            if (!BardMechanics.TryApplyStatus(ref state, spec.AppliedStatuses[applied[index]], effectiveAtMs, target, bonus))
                return false;
        }

        // 成功提交之后才推进次数；失败路径（那一发没有发生）不推进。
        state.RecordActionUse(spec.ActionId);
        return true;
    }

    /// <summary>动作从提交时刻开始何时生效：读条动作加读条时长，瞬发动作就在提交时刻生效。</summary>
    /// <para>瞬发动作不加动画锁：动画锁是「这一发之后还要占多久手」，世界侧 UseAction 就在提交那一毫秒落效果、再抬高锁。</para>
    public static long EffectiveInstantOf(long nowMs, in BardActionSpec spec) => nowMs + spec.CastMs;

    /// <summary><c>(fromMs, toMs]</c> 这一段里有没有任何一刻落在已声明的锁行动区间内。</summary>
    /// <para>端点口径跟 <see cref="PlanConstraintSet.IsProhibitedOver"/> 一致：等待是 (from, to]，锁是 [start, end)，相接不相交时合法。</para>
    /// <para>对每条锁区间判一次相交即可，条数是个位数；点查询 <see cref="PlannerState.IsInsideDeclaredActionLockWindow"/> 判不了区间。</para>
    private static bool SpansDeclaredActionLock(in PlannerState state, long fromMs, long toMs)
    {
        if (toMs <= fromMs)
            return false;

        for (var index = 0; index < state.TimelineEventCount; index++)
        {
            var slot = state.TimelineEvents[index];
            if (slot.Kind != PlanTimelineEventKind.ActionLockWindow || !slot.Stamp.IsReliable)
                continue;

            // 终点不可用时按"一直锁着"读，与点查询那边同口径。
            var start = slot.AtMs;
            var end = PlannerClock.IsKnown(slot.EndMs) && slot.EndMs > slot.AtMs
                ? slot.EndMs
                : long.MaxValue;

            // 半开区间相交：max(start, from + 1) <= min(end - 1, to)；拆成两个比较以免在极端值上溢出。
            if (start > toMs)
                continue;
            if (fromMs >= end)
                continue;

            // 排掉唯一合法的相接情形：等待正好结束在锁开始那一刻（toMs == start）。
            if (toMs == start)
                continue;

            return true;
        }

        return false;
    }

    private static void ApplyGaugeEffects(
        ref PlannerState state,
        in BardActionSpec spec,
        long effectiveAtMs,
        in BardMechanics.CastConditionSnapshot conditionSnapshot)
    {
        foreach (var effect in spec.GaugeEffects)
        {
            // 条件读改量谱之前的快照（世界侧同一个 castGauge）：empyreal-arrow 的「诗心 +1」条件是 active-song != 0。
            if (effect.Condition is { } condition && !BardMechanics.Satisfies(in state, in conditionSnapshot, in condition))
                continue;

            switch (effect.Kind)
            {
                case "set" when effect.Field == "active-song":
                    BardMechanics.SingSong(ref state, effect.Value, effectiveAtMs);
                    break;
                case "add" when effect.Field == "soul-voice":
                    var soulVoice = BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice);
                    var nextSoulVoice = Math.Clamp(soulVoice + effect.Delta, 0, BardMechanics.MaxSoulVoice);
                    state.SetGauge(PlanGaugeField.SoulVoice, nextSoulVoice, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    break;
                case "add" when effect.Field == "repertoire":
                    if (effect.Delta > 0)
                        BardMechanics.GrantRepertoire(ref state, effect.Delta, effectiveAtMs);
                    else
                        BardMechanics.ConsumeRepertoire(ref state, effect.Delta, effectiveAtMs);
                    break;
                case "clear-codas":
                    state.SetGauge(PlanGaugeField.CodaMage, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    state.SetGauge(PlanGaugeField.CodaArmy, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    state.SetGauge(PlanGaugeField.CodaWanderer, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    break;
                default:
                    // 本职业没有这个字段：不改（与"效果不发生"同义）。
                    break;
            }
        }
    }

    /// <summary>一段区间的收益 = 动作自身效果 + 区间内的被动累积；算式集中在 <see cref="BardRewardModel"/>。</summary>
    /// <para>after 不参与结算：动作改变的存量由后续区间兑现，这里再折一次就是重复计数。</para>
    public float RewardOfTransition(in PlannerState before, in PlanAction action, in PlannerState after, long fromMs, long toMs) =>
        BardRewardModel.TransitionReward(before, action, fromMs, toMs, PartyProfile);

    /// <summary>搜索区间剩余部分的收益。算不出就是 <see cref="float.NaN"/>，不是 0（0 表示确实没有未来了）。</summary>
    public float HorizonScore(in PlannerState state, long horizonMs) =>
        BardRewardModel.HorizonScore(state, horizonMs);

    /// <summary>终止：已死、战斗结束、越过视界、或时间轴声明的战斗终点已过。</summary>
    public bool IsTerminal(in PlannerState state, long horizonMs) =>
        state.IsDead || state.IsCombatEnded || state.NowMs >= horizonMs || state.HasCombatEndedBy(state.NowMs);

    /// <summary>推进到下一个有意义事件（读条/动画锁/GCD/复唱/到期/终止/视界），<paramref name="atMs"/> 给出它的时刻与种类。</summary>
    /// <para>只在事件确实晚于当前时刻时推进；推不动返回 <c>false</c>，调用方据此把状态记成无延伸。</para>
    public bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs)
    {
        if (!BardEventSchedule.TryResolve(state, horizonMs, out atMs))
        {
            nextState = state;
            return false;
        }

        // 双保险：事件表只收严格未来的候选，这里再挡一次零推进。
        if (atMs.DueAtMs <= state.NowMs)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        // GCD 已经是好的时候这里不挡：那道门属于搜索层（PlanDeadlineSearch 的推进边），不属于机制原语。
        // AdvanceToNextEvent 要负责复唱恢复、义务截止、读条与动画锁结束，这些推进与「这段时间里能不能出 GCD」无关。
        nextState = state;
        BardMechanics.AdvanceTo(ref nextState, atMs.DueAtMs);
        return nextState.NowMs > state.NowMs;
    }

    /// <summary>按场景枚举的推进：跨过的机会节点（诗心边界、鹰眼判定）交给 <paramref name="source"/> 裁决。</summary>
    /// <para><paramref name="source"/> 为 <c>null</c> 时与无场景那条逐位一致。</para>
    public bool AdvanceToNextEvent(
        in PlannerState state,
        long horizonMs,
        IPlanRandomSource? source,
        out PlannerState nextState,
        out PlanEventKey atMs)
    {
        if (source is null)
            return AdvanceToNextEvent(state, horizonMs, out nextState, out atMs);

        if (!BardEventSchedule.TryResolve(state, horizonMs, out atMs))
        {
            nextState = state;
            return false;
        }

        if (atMs.DueAtMs <= state.NowMs)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        var emitter = new PlanEventEmitter(sink: null, epoch: 0, source);
        nextState = state;
        BardMechanics.AdvanceTo(ref nextState, atMs.DueAtMs, ref emitter);

        // 来源答不了这一段的裁决时停下并报告没有推进，不拿混合口径的状态继续算。
        if (emitter.Stopped)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        return nextState.NowMs > state.NowMs;
    }

    /// <summary>视界截断补偿：只有「确实没有未来」（战斗结束、越过已知终点、已死）时返回 0，其余一律 <see cref="float.NaN"/>。</summary>
    public float EstimateTerminalValue(in PlannerState state, long horizonMs) =>
        BardRewardModel.TerminalValue(state, horizonMs);

    /// <summary>训练标签 <c>ReturnToGo</c>：与 <see cref="EstimateTerminalValue"/> 是同一个函数作用在不同的参上。</summary>
    /// <para>硬编码 NaN 会与「战斗已结束时 TerminalValue = 0」矛盾；需要解 MDP 的状态两侧一致返回 NaN。</para>
    /// <para>实现方式是直接委托：不是再写一遍算式，而是让它们真的是同一个函数。</para>
    public float EstimateReturnToGo(in PlannerState state, long horizonMs) =>
        EstimateTerminalValue(state, horizonMs);

    /// <summary>动作转移的唯一入口，带事件与显式随机裁决。</summary>
    /// <para>随机策略由 <paramref name="outcome"/> 是否声明决定：给了裁决走 Explicit，没给走 Quadrature。</para>
    /// <para>命中未裁决的判定时返回 <see cref="PlanTransitionResult.Pending"/>，半条转移不提交。</para>
    public PlanTransitionResult ApplyAction(
        in PlannerState state,
        in PlanAction action,
        in PlanRandomOutcome outcome,
        IPlanEventSink? events)
    {
        var emitter = new PlanEventEmitter(events, epoch: 1, PolicyFor(outcome), outcome);

        if (!ApplyCore(state, action, ref emitter, out var nextState, out var effectiveAtMs))
        {
            // 停下来等裁决与「这一发没效果」是两件不同的事：前者不是死路。
            return emitter.Stopped
                ? PlanTransitionResult.Pending(state, emitter.RandomRequest)
                : PlanTransitionResult.Invalid(state, "action produced no effect");
        }

        var reward = RewardOfTransition(state, action, nextState, state.NowMs, effectiveAtMs);
        return new PlanTransitionResult(nextState, effectiveAtMs, reward, emitter.RandomRequest);
    }

    /// <summary>按场景枚举的动作转移：机会节点交给 <paramref name="source"/> 裁决。</summary>
    /// <para>与 Explicit 档不同：前者是「世界告诉我发生了什么」，这里是「我假设发生了这条世界线上的事」。认证与重放只许用 Explicit。</para>
    /// <para><paramref name="source"/> 为 <c>null</c> 时与 <see cref="Apply"/> 逐位一致。</para>
    public bool Apply(
        in PlannerState state,
        in PlanAction action,
        IPlanRandomSource? source,
        out PlannerState nextState,
        out long effectiveAtMs)
    {
        if (source is null)
            return Apply(state, action, out nextState, out effectiveAtMs);

        var emitter = new PlanEventEmitter(sink: null, epoch: 0, source);
        return ApplyCore(state, action, ref emitter, out nextState, out effectiveAtMs);
    }

    /// <summary>时间推进的唯一入口，带事件：逐段走 <see cref="BardEventSchedule"/>，每段用同一个 <see cref="RewardOfTransition"/> 计价。</summary>
    public PlanTransitionResult AdvanceTo(
        in PlannerState state,
        long toMs,
        in PlanRandomOutcome outcome,
        IPlanEventSink? events)
    {
        if (!PlannerClock.IsKnown(toMs))
            return PlanTransitionResult.Invalid(state, "advance target time is unknown");

        if (toMs <= state.NowMs)
            return PlanTransitionResult.Invalid(state, "advance must move strictly forward");

        var emitter = new PlanEventEmitter(events, epoch: 1, PolicyFor(outcome), outcome);
        var current = state;
        var reward = 0f;

        while (current.NowMs < toMs)
        {
            var stepToMs = toMs;
            if (BardEventSchedule.TryResolve(current, toMs, out var at) && at.DueAtMs > current.NowMs)
                stepToMs = at.DueAtMs;

            var before = current;
            var next = current;
            BardMechanics.AdvanceTo(ref next, stepToMs, ref emitter);

            // 这一段里有判定没被裁决：整段作废，不提交半段。
            if (emitter.Stopped)
                return PlanTransitionResult.Pending(state, emitter.RandomRequest);

            if (next.NowMs <= before.NowMs)
                return PlanTransitionResult.Invalid(current, "advance did not move forward");

            var segment = RewardOfTransition(before, default, next, before.NowMs, next.NowMs);
            if (float.IsNaN(segment))
                return PlanTransitionResult.Invalid(state, "advance reward is unreadable");

            reward += segment;
            current = next;
        }

        return new PlanTransitionResult(current, toMs, reward, emitter.RandomRequest);
    }

    /// <summary>按场景枚举的时间推进：循环结构与求积那条相同，裁决来源换成这条世界线。</summary>
    /// <para><paramref name="source"/> 为 <c>null</c> 时与 <see cref="AdvanceTo(in PlannerState, long, in PlanRandomOutcome, IPlanEventSink?)"/> 逐位一致。</para>
    public PlanTransitionResult AdvanceTo(
        in PlannerState state,
        long toMs,
        IPlanRandomSource? source,
        IPlanEventSink? events)
    {
        if (source is null)
            return AdvanceTo(state, toMs, PlanRandomOutcome.None, events);

        if (!PlannerClock.IsKnown(toMs))
            return PlanTransitionResult.Invalid(state, "advance target time is unknown");

        if (toMs <= state.NowMs)
            return PlanTransitionResult.Invalid(state, "advance must move strictly forward");

        var emitter = new PlanEventEmitter(events, epoch: 1, source);
        var current = state;
        var reward = 0f;

        while (current.NowMs < toMs)
        {
            var stepToMs = toMs;
            if (BardEventSchedule.TryResolve(current, toMs, out var at) && at.DueAtMs > current.NowMs)
                stepToMs = at.DueAtMs;

            var before = current;
            var next = current;
            BardMechanics.AdvanceTo(ref next, stepToMs, ref emitter);

            // 来源答不了这一处判定（尚未覆盖到的接缝）时停下，把已走到的干净状态交出去。
            if (emitter.Stopped)
                return PlanTransitionResult.Invalid(current, "the scenario source does not cover this seam");

            if (next.NowMs <= before.NowMs)
                return PlanTransitionResult.Invalid(current, "advance did not move forward");

            var segment = RewardOfTransition(before, default, next, before.NowMs, next.NowMs);
            if (float.IsNaN(segment))
                return PlanTransitionResult.Invalid(state, "advance reward is unreadable");

            reward += segment;
            current = next;
        }

        return new PlanTransitionResult(current, toMs, reward, emitter.RandomRequest);
    }

    /// <summary>随机策略：<paramref name="outcome"/> 声明了就走 Explicit，否则走 Quadrature。</summary>
    /// <para>加 policy 参数只会多一种把两者搞反的方式。</para>
    private static PlanRandomPolicy PolicyFor(in PlanRandomOutcome outcome) =>
        outcome.IsDeclared ? PlanRandomPolicy.Explicit : PlanRandomPolicy.Quadrature;
}
