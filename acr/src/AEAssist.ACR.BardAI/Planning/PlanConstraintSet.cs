namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束集：<c>{ Epoch, Version, Constraints[] }</c>（<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）。
/// <see cref="Epoch"/> 管"整批约束被换掉"，<see cref="Version"/> 管"同一批里加 / 改 / 覆盖了一条"；缓存键必须同时含两者。
/// 冲突策略是绝不静默放宽：<see cref="DetectConflicts"/> 把矛盾的硬约束都交出来，唯一允许的覆盖路径是显式声明的紧急策略。
/// </summary>
public sealed class PlanConstraintSet
{
    /// <summary>内联约束数组（定长；超过容量直接抛，不静默丢）。</summary>
    private readonly PlanConstraint[] _constraints = new PlanConstraint[PlanCapacity.Constraints];

    /// <summary>被紧急策略覆盖过的下标（覆盖必须是可观测的事实，不能只留一个布尔）。</summary>
    private readonly bool[] _overridden = new bool[PlanCapacity.Constraints];

    /// <summary>构造一个空约束集（Epoch 与 Version 都从 0 起）。</summary>
    public PlanConstraintSet()
    {
    }

    /// <summary>整批替换的代数。换一批就 +1。</summary>
    public long Epoch { get; private set; }

    /// <summary>同一批内的版本。加/改/覆盖一条就 +1。</summary>
    public long Version { get; private set; }

    /// <summary>当前条数。</summary>
    public int Count { get; private set; }

    /// <summary>紧急策略是否已经生效过（生效过就必须在结果里显式带上）。</summary>
    public bool EmergencyPolicyApplied { get; private set; }

    /// <summary>最近一次紧急策略的来源（哪条政策、谁下的）；只留布尔的话"放宽了"就追不到出处。</summary>
    public string? EmergencyPolicySource { get; private set; }

    /// <summary>
    /// 可直接导出到状态里的约束版本分量：把 <see cref="Epoch"/> 与 <see cref="Version"/> 合成一个单调递增的标量，
    /// 于是"换了一批但条数碰巧相同"不会被当成同一批。状态侧只需 <c>Versions.WithConstraints(set)</c> 一行。
    /// </summary>
    public long ConstraintVersion => Epoch * VersionStride + Version;

    // Version 每级的跨度：足够大，让 Epoch 的进位不会被 Version 追上。
    private const long VersionStride = 1_000_000;

    /// <summary>按只读视图取全部约束。</summary>
    public ReadOnlySpan<PlanConstraint> Constraints => _constraints.AsSpan(0, Count);

    /// <summary>
    /// 加一条约束。不覆盖已有约束：同一 Subject + Kind 的新版本与已有版本共存，冲突由 <see cref="DetectConflicts"/> 暴露。
    /// 表满时抛；帧内不能停下的调用方请用 <see cref="TryAdd"/>。
    /// </summary>
    public void Add(in PlanConstraint constraint)
    {
        if (Count >= _constraints.Length)
            throw new InvalidOperationException("Constraint set is full; use TryAdd when the caller must survive a full table.");
        _constraints[Count] = constraint;
        _overridden[Count] = false;
        Count++;
        Version++;
    }

    /// <summary>
    /// 加一条约束，表满时不抛：先淘汰一条已经过期的约束，淘汰不掉就返回 <see cref="PlanConstraintAddResult.FullWithNoEvictable"/>。
    /// 只淘汰结束时刻已知且早于 <paramref name="nowMs"/> 的——淘汰未到期的硬约束等于悄悄放宽它。
    /// </summary>
    /// <param name="constraint">要加的约束。</param>
    /// <param name="nowMs">当前时刻，用于判断哪些约束已经过期。</param>
    public PlanConstraintAddResult TryAdd(in PlanConstraint constraint, long nowMs)
    {
        // 目标面义务住在状态的义务表里：它的 Subject 是次数而不是主体，且没有禁令判定点，
        // 进了集合就是一条没人判的硬约束——拒绝比静默放行好。
        if (constraint.Kind == PlanConstraintKind.TargetObligation)
        {
            throw new ArgumentOutOfRangeException(
                nameof(constraint), constraint.Kind,
                "A target obligation lives in the state's obligation table, "
                + "not in the constraint set; "
                + "it carries a count rather than a subject and has no prohibition predicate.");
        }

        if (Count < _constraints.Length)
        {
            _constraints[Count] = constraint;
            _overridden[Count] = false;
            Count++;
            Version++;
            return PlanConstraintAddResult.Added;
        }

        // 结束未知的约束不算过期（它可能永远生效）。
        var evict = -1;
        for (var index = 0; index < Count; index++)
        {
            var candidate = _constraints[index];
            if (!candidate.HasKnownEnd || candidate.EndMs > nowMs)
                continue;
            evict = index;
            break;
        }

        if (evict < 0)
            return PlanConstraintAddResult.FullWithNoEvictable;

        _constraints[evict] = constraint;
        _overridden[evict] = false;
        Version++;
        return PlanConstraintAddResult.EvictedExpired;
    }

    /// <summary>
    /// 把所有已经过期的约束从集合里去掉，返回去掉的条数。判据与 <see cref="TryAdd"/> 的淘汰相同，区别只是按帧主动腾空间。
    /// </summary>
    public int RemoveExpired(long nowMs)
    {
        var write = 0;
        for (var read = 0; read < Count; read++)
        {
            var candidate = _constraints[read];
            if (candidate.HasKnownEnd && candidate.EndMs <= nowMs)
                continue;
            if (write != read)
            {
                _constraints[write] = candidate;
                _overridden[write] = _overridden[read];
            }

            write++;
        }

        var removed = Count - write;
        Count = write;
        if (removed > 0)
            Version++;
        return removed;
    }

    /// <summary>
    /// 改写一条已存在的约束：同 <c>Kind</c>+<c>Subject</c> 的已有版本换成新的，只有版本严格更大才替换。
    /// 与 <see cref="Add"/> 的分工：<see cref="Add"/> 让同主体的两条共存并把矛盾交给 <see cref="DetectConflicts"/>，
    /// 本方法表达"这不是第二条，是同一条的新版本"。
    /// </summary>
    public bool Supersede(in PlanConstraint updated)
    {
        for (var index = 0; index < Count; index++)
        {
            var existing = _constraints[index];
            if (existing.Kind != updated.Kind || existing.Subject != updated.Subject)
                continue;
            if (updated.Version <= existing.Version)
                return false;
            _constraints[index] = updated;
            // 换了新版本后重新生效，否则"放宽"会跟着被替换的那条漂到新版本上。
            _overridden[index] = false;
            Version++;
            return true;
        }

        return false;
    }

    /// <summary>整批替换；内容逐条相等时不递增版本。</summary>
    public void ReplaceAll(ReadOnlySpan<PlanConstraint> constraints)
    {
        if (constraints.Length > _constraints.Length)
            throw new ArgumentOutOfRangeException(nameof(constraints), constraints.Length, "Constraint batch exceeds capacity.");

        // 内容没变就不递增版本：每帧无条件 Epoch++ 会让 ConstraintVersion 每帧跳一个量级，
        // 跨帧的 CanReusePlanWith 于是永远为假、"复用上一次方案"退化成每帧重规划。
        var changed = !ContentEquals(constraints);

        constraints.CopyTo(_constraints);
        Array.Clear(_overridden, 0, Count);
        Count = constraints.Length;
        if (changed)
        {
            Epoch++;
            Version = 0;
        }

        // 紧急策略是每次贡献的状态而不是内容：必被清掉，且不影响版本。
        EmergencyPolicyApplied = false;
        EmergencyPolicySource = null;
    }

    // 逐条比 Equals 而不是比哈希：哈希碰撞会把"改过"读成"没改"，那个方向的错是缓存复用一份过期方案。
    private bool ContentEquals(ReadOnlySpan<PlanConstraint> constraints)
    {
        if (constraints.Length != Count)
            return false;
        for (var index = 0; index < Count; index++)
        {
            if (!_constraints[index].Equals(constraints[index]))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 找出互相矛盾的硬约束对，写进 <paramref name="destination"/> 并返回对数。
    /// 两类可判定冲突：同主体的硬禁令 vs 硬义务；类别禁令与动作禁令 / 动作义务的重叠（主体数值永不相等，靠 <paramref name="kindOfAction"/> 比较）。
    /// 写不下时置 <paramref name="truncated"/>——截断与"没有更多冲突"必须不同形。
    /// 不提供 <paramref name="kindOfAction"/> 时只比较主体数值相等的对：猜映射会报出假冲突，把可行方案说成不可行。
    /// </summary>
    public int DetectConflicts(
        Span<PlanConstraintConflict> destination,
        out bool truncated,
        PlanActionKindResolver? kindOfAction = null)
    {
        truncated = false;
        var count = 0;
        for (var first = 0; first < Count; first++)
        {
            var left = _constraints[first];
            if (!left.IsHard || _overridden[first])
                continue;
            for (var second = first + 1; second < Count; second++)
            {
                var right = _constraints[second];
                if (!right.IsHard || _overridden[second])
                    continue;
                if (!ConstrainsSameParty(left, right, kindOfAction))
                    continue;
                if (left.IsObligation == right.IsObligation)
                    continue;
                if (!IntervalsOverlap(left, right))
                    continue;
                if (count >= destination.Length)
                {
                    truncated = true;
                    return count;
                }

                destination[count++] = new(left, right);
            }
        }

        return count;
    }

    /// <summary>
    /// 在显式声明的紧急策略下覆盖一条约束：留下 <see cref="EmergencyPolicyApplied"/> 与来源、递增 <see cref="Version"/>、
    /// 并把该条标记为已覆盖（<see cref="IsProhibited"/> 不再算它，<see cref="DetectConflicts"/> 不再拿它算冲突）。
    /// 外部持有的约束不许覆盖——规划器无权单方面取消别人给的限制。
    /// </summary>
    public void OverrideWithEmergencyPolicy(int index, string policySource)
    {
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "No such constraint.");
        if (string.IsNullOrWhiteSpace(policySource))
            throw new ArgumentException("An emergency override must name its policy.", nameof(policySource));
        if (_constraints[index].Ownership == PlanConstraintOwnership.ExternalHeld)
            throw new InvalidOperationException("Externally held constraints cannot be overridden by the planner.");

        // 必须真的把这一条从硬合法性判定里摘掉，只置布尔等于空操作。
        _overridden[index] = true;
        EmergencyPolicyApplied = true;
        EmergencyPolicySource = policySource;
        Version++;
    }

    /// <summary>这条约束是否已被紧急策略覆盖（诊断 / 证据用）。</summary>
    public bool IsOverriddenByEmergencyPolicy(int index)
    {
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "No such constraint.");
        return _overridden[index];
    }

    /// <summary>
    /// 这个动作在 <paramref name="atMs"/> 是否被玩家或外部系统按住。它问的不是"合法吗"（<see cref="IsProhibited"/>），
    /// 而是"规划器该不该主动挑它"：玩家按住的动作仍可合法打出，但它不该进候选，同时在冲突里照样是真实的不可行证据。
    /// 只看带归属的义务类，并跳过已被紧急策略覆盖的。
    /// </summary>
    public bool IsHeldByPlayerOrExternal(long atMs, int actionId, PlanActionKind kind, PlanTargetId targetId)
    {
        for (var index = 0; index < Count; index++)
        {
            var constraint = _constraints[index];
            if (_overridden[index] || !constraint.AppliesAt(atMs))
                continue;
            if (constraint.Ownership == PlanConstraintOwnership.Automatic)
                continue;
            if (!PlanOwnershipGate.CountsAsInfeasibilityEvidence(constraint.Ownership))
                continue;
            // 禁令是"打不出去"，归属是"能打但该由玩家打"：只认义务类，禁令已由 IsLegal 挡住。
            if (constraint.Kind != PlanConstraintKind.ActionObligation)
                continue;
            if (constraint.Subject != actionId)
                continue;

            return true;
        }

        return false;
    }

    /// <summary>
    /// 给定时刻是否有硬禁令阻止行动。<paramref name="actionId"/> 与 <paramref name="targetId"/> 允许为 0（"没指定"）。
    /// <see cref="PlanActionKind.Wait"/> 只受 <see cref="PlanConstraintKind.ActionLock"/> 约束，否则"这段时间只能不打"会被误判成不可行。
    /// </summary>
    public bool IsProhibited(long atMs, int actionId, PlanActionKind kind, PlanTargetId targetId)
        => TryFindProhibition(atMs, actionId, kind, targetId, out _);

    /// <summary>
    /// 与 <see cref="IsProhibited"/> 同一条判据，但把挡住它的那条约束交出来——候选被挡时决策面需要说出"是哪一族挡的"。
    /// 按集合里的存储顺序取第一条命中的硬禁令。
    /// </summary>
    /// <param name="atMs">判定时刻。</param>
    /// <param name="actionId">动作 id（0 表示"没指定"）。</param>
    /// <param name="kind">动作种类。</param>
    /// <param name="targetId">目标身份。</param>
    /// <param name="prohibition">挡住它的那条约束；没有时为 <c>default</c>。</param>
    public bool TryFindProhibition(
        long atMs,
        int actionId,
        PlanActionKind kind,
        PlanTargetId targetId,
        out PlanConstraint prohibition)
    {
        for (var index = 0; index < Count; index++)
        {
            var constraint = _constraints[index];
            if (!constraint.IsHard || _overridden[index] || !constraint.AppliesAt(atMs))
                continue;

            var prohibited = constraint.Kind switch
            {
                // 连等待都不许。
                PlanConstraintKind.ActionLock => true,
                // 只禁动作，等待是唯一被放行的选择。
                PlanConstraintKind.WindowBan => kind != PlanActionKind.Wait,
                PlanConstraintKind.CategoryBan => kind != PlanActionKind.Wait && constraint.Subject == (int)kind,
                PlanConstraintKind.ActionBan => kind != PlanActionKind.Wait
                    && actionId != 0 && constraint.Subject == actionId,
                PlanConstraintKind.TargetBan => kind != PlanActionKind.Wait
                    && !targetId.IsNone && constraint.Subject == targetId.LifecycleOrdinal,
                _ => false,
            };

            if (!prohibited)
                continue;

            prohibition = constraint;
            return true;
        }

        prohibition = default;
        return false;
    }

    /// <summary>
    /// 区间版合法性查询：<c>(fromMs, toMs]</c> 里是否有任何一刻被硬禁令覆盖。
    /// 只有 <see cref="PlanConstraintKind.ActionLock"/> 参与区间判定——其余禁令判的是"发起时刻"，等待本来就不受它们约束；
    /// 非等待动作传进来时退化成对 <paramref name="fromMs"/> 的点查询。
    /// 端点按半开口径：等待覆盖 <c>(fromMs, toMs]</c>，锁覆盖 <c>[StartMs, EndMs)</c>，于是"等到锁开始那一刻"合法；
    /// 结束未知的锁按 <c>[StartMs, +inf)</c> 处理。
    /// </summary>
    /// <param name="fromMs">区间起点（不含），通常是状态里的 <c>NowMs</c>。</param>
    /// <param name="toMs">区间终点（含），等待动作是 <see cref="PlanAction.WaitUntilMs"/>。</param>
    /// <param name="actionId">动作 id（0 表示"没指定"，与 <see cref="IsProhibited"/> 同义）。</param>
    /// <param name="kind">动作种类。</param>
    /// <param name="targetId">目标身份。</param>
    public bool IsProhibitedOver(long fromMs, long toMs, int actionId, PlanActionKind kind, PlanTargetId targetId)
    {
        // 非等待动作不占区间：它的合法性由发起时刻决定。
        if (kind != PlanActionKind.Wait)
            return IsProhibited(fromMs, actionId, kind, targetId);

        if (toMs <= fromMs)
            return false;

        for (var index = 0; index < Count; index++)
        {
            var constraint = _constraints[index];
            if (constraint.Kind != PlanConstraintKind.ActionLock)
                continue;
            if (!constraint.IsHard || _overridden[index])
                continue;

            // 等待 (fromMs, toMs] 与锁 [StartMs, lockEnd) 相交：fromMs 早于锁结束，且锁起点早于 toMs。
            var lockEndMs = constraint.HasKnownEnd ? constraint.EndMs : long.MaxValue;
            if (fromMs < lockEndMs && constraint.StartMs < toMs)
                return true;
        }

        return false;
    }

    /// <summary>按索引读一条约束（用于把"是哪一条"写进证据）；越界返回 <c>false</c>。</summary>
    public bool TryGetAt(int index, out PlanConstraint constraint)
    {
        if ((uint)index >= (uint)Count)
        {
            constraint = default;
            return false;
        }

        constraint = _constraints[index];
        return true;
    }

    /// <summary>
    /// 从 <paramref name="atMs"/> 起最早的行动锁解禁时刻，是 <see cref="PlanConstraintKind.ActionLock"/> 逃逸路径所依赖的查询。
    /// 返回值三态不许压成两态："没有锁"与"锁着但不知道何时解禁"是不同的事。
    /// </summary>
    /// <param name="atMs">查询时刻。</param>
    /// <param name="lockEndMs">
    /// 最早解禁时刻；<paramref name="isLocked"/> 为假时无意义。有锁但结束未知时是 <see cref="PlannerClock.UnknownMs"/>。
    /// </param>
    /// <returns>此刻是否被行动锁覆盖。</returns>
    public bool TryGetActionLockEnd(long atMs, out long lockEndMs)
    {
        var locked = false;
        lockEndMs = PlannerClock.UnknownMs;
        for (var index = 0; index < Count; index++)
        {
            var constraint = _constraints[index];
            if (constraint.Kind != PlanConstraintKind.ActionLock)
                continue;
            if (!constraint.IsHard || _overridden[index] || !constraint.AppliesAt(atMs))
                continue;

            locked = true;
            // 解禁时刻未知：没有可信的逃逸点，调用方必须据此报风险而不是猜一个时刻。
            if (!constraint.HasKnownEnd)
                return true;

            if (lockEndMs == PlannerClock.UnknownMs || constraint.EndMs < lockEndMs)
                lockEndMs = constraint.EndMs;
        }

        return locked;
    }

    /// <summary>给定时刻命中的软禁令条数（用于扣分而不是判死）；软约束从不禁止等待。</summary>
    public int CountSoftProhibitions(long atMs, int actionId, PlanActionKind kind, PlanTargetId targetId)
    {
        var hits = 0;
        for (var index = 0; index < Count; index++)
        {
            var constraint = _constraints[index];
            if (constraint.IsHard || _overridden[index] || !constraint.AppliesAt(atMs))
                continue;
            switch (constraint.Kind)
            {
                case PlanConstraintKind.ActionLock:
                    hits++;
                    break;
                case PlanConstraintKind.WindowBan when kind != PlanActionKind.Wait:
                case PlanConstraintKind.CategoryBan when kind != PlanActionKind.Wait
                    && constraint.Subject == (int)kind:
                case PlanConstraintKind.ActionBan when kind != PlanActionKind.Wait
                    && actionId != 0 && constraint.Subject == actionId:
                case PlanConstraintKind.TargetBan when kind != PlanActionKind.Wait
                    && !targetId.IsNone && constraint.Subject == targetId.LifecycleOrdinal:
                    hits++;
                    break;
                default:
                    break;
            }
        }

        return hits;
    }

    // 两条约束是否约束"同一个主体"。
    private static bool ConstrainsSameParty(
        in PlanConstraint left,
        in PlanConstraint right,
        PlanActionKindResolver? kindOfAction)
    {
        // TargetObligation 的 Subject 是"要落几次"，与某个动作 id 数值相等纯属巧合，按数值比会造假冲突。
        if (left.Kind == PlanConstraintKind.TargetObligation
            || right.Kind == PlanConstraintKind.TargetObligation)
        {
            return false;
        }

        if (left.Subject == right.Subject)
            return true;
        if (kindOfAction is null)
            return false;

        // 类别名 vs 动作名：数值永不相等，必须靠查表；查不到就当作"不是同一个主体"，不猜。
        if (left.Kind == PlanConstraintKind.CategoryBan)
            return right.Kind is PlanConstraintKind.ActionBan or PlanConstraintKind.ActionObligation
                && kindOfAction(right.Subject) is { } rightKind
                && (int)rightKind == left.Subject;
        if (right.Kind == PlanConstraintKind.CategoryBan)
            return left.Kind is PlanConstraintKind.ActionBan or PlanConstraintKind.ActionObligation
                && kindOfAction(left.Subject) is { } leftKind
                && (int)leftKind == right.Subject;
        return false;
    }

    // 两个窗口是否相交；任一方结束未知时按"一直生效"处理。
    private static bool IntervalsOverlap(in PlanConstraint left, in PlanConstraint right)
    {
        var leftEnd = left.HasKnownEnd ? left.EndMs : long.MaxValue;
        var rightEnd = right.HasKnownEnd ? right.EndMs : long.MaxValue;
        return left.StartMs < rightEnd && right.StartMs < leftEnd;
    }
}
