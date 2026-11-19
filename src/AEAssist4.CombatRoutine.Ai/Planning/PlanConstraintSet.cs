namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束集：<c>{ Epoch, Version, Constraints[] }</c>（<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）。
///
/// <para>
/// <see cref="Epoch"/> 与 <see cref="Version"/> 是两级版本：
/// **Epoch** 在"整批约束被换掉"时递增（例如进入新阶段、时间轴重载），
/// **Version** 在"同一批里加了/改了一条"时递增。缓存键必须同时含两者——
/// 只看 Version 会把"换了一批但条数碰巧相同"当成同一批。
/// </para>
/// <para>
/// **版本联结是代码而不是约定**：<see cref="ConstraintVersion"/> 把两级版本压成一个可直接导出的分量，
/// 状态里的约束版本分量由它派生。<see cref="PlanStateVersions"/> 因此不需要调用方记得"约束改了要顺手
/// 递增状态版本"——忘记递增是静默失效，而缓存拿着对得上的键复用一个不该复用的方案，正好是最难查的那类 bug。
/// </para>
/// <para>
/// **冲突策略：绝不静默放宽。** 本类型提供 <see cref="DetectConflicts"/> 把互相矛盾的硬约束
/// 找出来，<see cref="PlanConstraintConflict"/> 记录双方；求解器必须把冲突转成
/// 判成"不可行"并带上证据，而不是挑一边丢掉。
/// 唯一允许覆盖的路径是**显式声明的紧急策略**（<see cref="OverrideWithEmergencyPolicy"/>），
/// 且它必须在结果上留下显式标记（<see cref="EmergencyPolicyApplied"/> 与
/// <see cref="EmergencyPolicySource"/>）。
/// </para>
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

    /// <summary>
    /// 最近一次紧急策略的**来源**（哪条政策、谁下的）。
    /// 契约要求"必须记下是哪条政策，不能只留一个布尔"——只留布尔的话，
    /// "放宽了"这件事在结果里就再也追不到出处。
    /// </summary>
    public string? EmergencyPolicySource { get; private set; }

    /// <summary>
    /// 可直接导出到状态里的**约束版本分量**。
    ///
    /// <para>
    /// 把 <see cref="Epoch"/> 与 <see cref="Version"/> 合成一个单调递增的标量：Epoch 每 +1 就跳过一整段
    /// Version 空间，于是"换了一批但条数碰巧相同"不会被当成同一批。状态侧只需
    /// <c>Versions.WithConstraints(set)</c> 一行即可完成派生。
    /// </para>
    /// </summary>
    public long ConstraintVersion => Epoch * VersionStride + Version;

    // Version 每级的跨度：足够大，让 Epoch 的进位不会被 Version 追上。
    private const long VersionStride = 1_000_000;

    /// <summary>按只读视图取全部约束。</summary>
    public ReadOnlySpan<PlanConstraint> Constraints => _constraints.AsSpan(0, Count);

    /// <summary>
    /// 加一条约束。**不覆盖**已有约束：同一 Subject + Kind 的新版本会与已有版本共存，
    /// 冲突由 <see cref="DetectConflicts"/> 显式暴露。
    ///
    /// <para>
    /// **表满时抛。** 需要"满了也不把战斗停下"的调用方请用 <see cref="TryAdd"/>。
    /// </para>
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
    /// 加一条约束，**表满时不抛**：先淘汰一条已经不会再生效的约束，淘汰不掉就报缺口。
    ///
    /// <para>
    /// 为什么需要这一档：约束集会在**帧内**被生产者填（每次机制一条、每次 trigger 命中一条），
    /// 而容量是 <see cref="PlanCapacity.Constraints"/>。在帧内抛异常等于把战斗停下——
    /// 那比"少一条约束"糟糕得多，而且没有任何上层能处理它。
    /// </para>
    /// <para>
    /// <b>淘汰不是静默丢事实。</b> 三种结果都可观测：
    /// <see cref="PlanConstraintAddResult.Added"/>（直接加进去）、
    /// <see cref="PlanConstraintAddResult.EvictedExpired"/>（加进去了，并淘汰了一条**已经过期**的约束）、
    /// <see cref="PlanConstraintAddResult.FullWithNoEvictable"/>（**没加进去**，调用方必须知道）。
    /// </para>
    /// <para>
    /// <b>只淘汰已过期的。</b> 淘汰一条还没到期的硬约束等于悄悄放宽它——那正是契约
    /// "相互矛盾的要求不得静默放宽"禁止的形状。已过期的那条在语义上不再生效，淘汰它不改变任何判定结果。
    /// </para>
    /// </summary>
    /// <param name="constraint">要加的约束。</param>
    /// <param name="nowMs">当前时刻，用于判断哪些约束已经过期。</param>
    public PlanConstraintAddResult TryAdd(in PlanConstraint constraint, long nowMs)
    {
        // **目标面义务不进约束集。** 它住在状态里的义务表（`PlannerState.TryAddTargetObligation`），
        // 因为它的进度是跨时间的事实在状态上，不在"什么合法"这张表上。
        //
        // 放进来的话后果是两处：
        //   ① 约束集里多一条**没人判**的硬义务——它既不进 `IsProhibited`（不是禁令），
        //      也不进 `IsHeldByPlayerOrExternal`（那只认 `ActionObligation`），
        //      于是"玩家按住的目标面义务"完全不承重；
        //   ② 它的 `Subject` 是一个**次数**，而约束集的其余部分都按"主体"解释那一格。
        // 拒绝而不是静默放行：一条进了集合却没有任何判定点的硬约束，比没有它更糟。
        if (constraint.Kind == PlanConstraintKind.TargetObligation)
        {
            throw new ArgumentOutOfRangeException(
                nameof(constraint), constraint.Kind,
                "A target obligation lives in the state's obligation table "
                + "(TryAddTargetObligation), not in the constraint set; "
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

        // 找一条已经过期的：结束时刻已知且早于 nowMs。未知结束时刻的**不算过期**
        // （它可能永远生效），未覆盖过的硬约束一旦被淘汰就是静默放宽。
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
    /// 把**所有已经过期**的约束从集合里删掉，返回删掉的条数。
    ///
    /// <para>
    /// 与 <see cref="TryAdd"/> 的淘汰是同一份判据（"结束时刻已知且早于 nowMs"），
    /// 区别只是这一档由调用方按帧主动调用、腾出空间，而不是等到满了才腾。
    /// </para>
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
    /// **改写**一条已存在的约束：把同 <c>Kind</c>+<c>Subject</c> 的已有版本换成新的。
    ///
    /// <para>
    /// 这是 <see cref="PlanConstraint.Version"/> 这个字段的用处所在——否则它只是一个没人读的死字段。
    /// 语义：只有 <c>New.Version</c> **严格大于**现有那条的版本才替换，否则返回 <c>false</c> 且不动集合。
    /// 这样"写回过期的约束"会被挡住，而不是静默把新的覆盖成旧的。
    /// </para>
    /// <para>
    /// 与 <see cref="Add"/> 的分工：<see cref="Add"/> 让同主体的两条共存、把矛盾交给
    /// <see cref="DetectConflicts"/> 报；本方法表达的是"这不是第二条，这是同一条的新版本"。
    /// </para>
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
            // 被覆盖过的那条，换了新版本后重新生效（否则"放宽"会跟着被替换的那条一起漂到新版本上）。
            _overridden[index] = false;
            Version++;
            return true;
        }

        return false;
    }

    public void ReplaceAll(ReadOnlySpan<PlanConstraint> constraints)
    {
        if (constraints.Length > _constraints.Length)
            throw new ArgumentOutOfRangeException(nameof(constraints), constraints.Length, "Constraint batch exceeds capacity.");

        // **内容没变就不递增版本。**
        //
        // `BardResolver.Refresh` **每帧**都调 `ReplaceAll([])` 重新贡献约束；无条件 `Epoch++`
        // 会让 `ConstraintVersion = Epoch * 1e6 + Version` 每帧跳 1 000 000，即使内容完全不变。
        //
        // 后果：任何 `CanReusePlanWith` 的跨帧比较**永远为假**，于是"复用上一次的方案"
        // 会退化成"每帧重规划"。
        //
        // 判据用逐条值相等：内容相同 ⇒ 版本不动。这不是"优化"，
        // 而是 <see cref="ConstraintVersion"/> 的语义本身——版本编码的是**内容**，
        // 不是"这个 setter 被调用过几次"。
        var changed = !ContentEquals(constraints);

        constraints.CopyTo(_constraints);
        Array.Clear(_overridden, 0, Count);
        Count = constraints.Length;
        if (changed)
        {
            Epoch++;
            Version = 0;
        }

        // 紧急策略是**每次贡献**的状态，不是内容：它必被清掉（否则上一帧覆盖过的那条
        // 会一直"看起来已覆盖"）。清它不改变约束内容，所以不进版本。
        EmergencyPolicyApplied = false;
        EmergencyPolicySource = null;
    }

    /// <summary>
    /// 传入的约束与当前内容**逐条相等**吗（顺序也要求相同——约束集是有序的）。
    ///
    /// <para>
    /// 逐条比 <c>Equals</c> 而不是比哈希：哈希碰撞会把"改过"读成"没改"，
    /// 而那个方向的错是**缓存复用一份过期方案**——最坏的一类静默失效。
    /// </para>
    /// </summary>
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
    /// 找出**互相矛盾**的硬约束对，写进 <paramref name="destination"/> 并返回对数。
    ///
    /// <para>
    /// 冲突的定义（可判定的两类）：
    /// </para>
    /// <list type="bullet">
    /// <item><description>同一主体：一条 <see cref="PlanHardness.Hard"/> 禁令与一条
    /// <see cref="PlanHardness.Hard"/> 义务，窗口相交。</description></item>
    /// <item><description>类别对动作的重叠：<see cref="PlanConstraintKind.CategoryBan"/>（主体是
    /// <see cref="PlanActionKind"/>）与 <see cref="PlanConstraintKind.ActionBan"/>（主体是动作 id）
    /// 主体数值不相等，但语义上互相覆盖——这类重叠必须能被报出来，否则"这个窗口全禁"
    /// 与"这个动作必须打"的矛盾会漏检。</description></item>
    /// </list>
    /// <para>
    /// **绝不静默截断**：结果超过 <paramref name="destination"/> 容量时把
    /// <paramref name="truncated"/> 置真，调用方据此知道"还有更多冲突没写进来"——
    /// 截断与"没有更多冲突"必须不同形。
    /// </para>
    /// <para>
    /// **能力边界（故意欠检，已在此声明）**：类别与动作之间的重叠只在调用方提供
    /// <paramref name="kindOfAction"/> 时才会比较。内核不持有"动作 id → 种类"的表，
    /// 猜一个映射会把不相干的两条报成冲突，而假冲突会把可行方案说成不可行。不提供时，
    /// 检测器只比较**主体数值相等**的约束对。
    /// </para>
    /// </summary>
    /// <summary>
    /// 不带截断标志的入口已**移除**：它让"结果超出容量"这件事无声消失，
    /// 而调用方随后会把"我只看到两条冲突"当成"只有两条冲突"。
    /// 需要冲突列表就必须接一个 <c>out truncated</c>，没有第三种选择。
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
                    // 写不下不是"没有更多"：把这件事作为结果的一部分报出去。
                    truncated = true;
                    return count;
                }

                destination[count++] = new(left, right);
            }
        }

        return count;
    }

    /// <summary>
    /// 在**显式声明的紧急策略**下覆盖一条约束。
    ///
    /// <para>
    /// 这是唯一允许"绕过"的入口，且它做四件事而不是一件：留下 <see cref="EmergencyPolicyApplied"/>、
    /// 记下 <see cref="EmergencyPolicySource"/>、递增 <see cref="Version"/>、并把该条标记为已覆盖
    /// （于是 <see cref="IsProhibited"/> 不把它当成硬禁令，<see cref="DetectConflicts"/> 也不再拿它算冲突）。
    /// 这样"放宽了"永远是一个**可观测**的事实，不可能悄悄发生。
    /// </para>
    /// <para>
    /// 外部持有的约束（<see cref="PlanConstraintOwnership.ExternalHeld"/>）**不许**被覆盖：
    /// 那是别人给的限制，规划器无权单方面取消。
    /// </para>
    /// </summary>
    public void OverrideWithEmergencyPolicy(int index, string policySource)
    {
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "No such constraint.");
        if (string.IsNullOrWhiteSpace(policySource))
            throw new ArgumentException("An emergency override must name its policy.", nameof(policySource));
        if (_constraints[index].Ownership == PlanConstraintOwnership.ExternalHeld)
            throw new InvalidOperationException("Externally held constraints cannot be overridden by the planner.");

        // 真正放宽：把这一条从硬合法性判定里摘掉。只置一个布尔而不动约束，
        // 等于"声明覆盖了但约束还照样生效"——那是个纯粹的空操作。
        _overridden[index] = true;
        EmergencyPolicyApplied = true;
        EmergencyPolicySource = policySource;
        Version++;
    }

    /// <summary>这条约束是否已被紧急策略覆盖（诊断/证据用）。</summary>
    public bool IsOverriddenByEmergencyPolicy(int index)
    {
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "No such constraint.");
        return _overridden[index];
    }

    /// <summary>这个集合是否与另一个集合可以互换用于缓存（Epoch 与 Version 都相同）。</summary>
    public bool IsSameGenerationAs(PlanConstraintSet other) =>
        Epoch == other.Epoch && Version == other.Version && Count == other.Count;

    /// <summary>
    /// 给定时刻是否有**硬禁令**阻止行动。<paramref name="actionId"/> 与
    /// <paramref name="targetId"/> 允许为 0（"没指定"），此时只匹配类别/窗口禁令。
    ///
    /// <para>
    /// <b><see cref="PlanActionKind.Wait"/> 只受 <see cref="PlanConstraintKind.ActionLock"/> 约束。</b>
    /// <see cref="PlanConstraintKind.WindowBan"/> 与 <see cref="PlanConstraintKind.CategoryBan"/> 都不禁等待：
    /// 等待是"这段时间不选动作"，禁掉它会让窗口内变成零合法动作，
    /// 从而把"这段时间只能不打"误判成不可行（契约对此有专门一条）。
    /// </para>
    /// </summary>
    /// <summary>
    /// 这个动作在 <paramref name="atMs"/> 是否被**玩家或外部系统按住**
    /// （<see cref="PlanConstraintOwnership.PlayerHeld"/> / <see cref="PlanConstraintOwnership.ExternalHeld"/>）。
    ///
    /// <para>
    /// 它与 <see cref="IsProhibited"/> 回答**不同的问题**，两者都必须存在：
    /// </para>
    /// <list type="bullet">
    /// <item><description><see cref="IsProhibited"/> 问"这样做**合法**吗"（禁令类）；</description></item>
    /// <item><description>本方法问"规划器**该不该主动挑**它"（归属类）。</description></item>
    /// </list>
    /// <para>
    /// 玩家按住的动作仍然**可以**被合法打出（玩家自己会打）——所以它不该进候选，
    /// 但它在冲突时照样是真实的不可行证据。压成一个"要不要忽略这条约束"的布尔，
    /// 会让"不该选"与"不算数"两种完全不同的情形同形。
    /// </para>
    /// <para>
    /// 只看义务/许可类里那些**带归属**的约束，并且**跳过已被紧急策略覆盖的**
    /// （覆盖意味着规划器获得了处置权，此时它就该能自选了）。
    /// </para>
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
            // **只认义务类，不认禁令类。**
            //
            // 禁令（"这个动作不许打"）与归属（"这一发我按住、我自己打"）是两件事：
            // 前者是"打不出去"，后者是"能打但该由玩家打"。把禁令也算成"按住"会让
            // 一条普通的禁用同时改变两处行为，而其中一处（不该自选）在禁令场景下
            // 根本不需要——`IsLegal` 已经把它挡住了。
            if (constraint.Kind != PlanConstraintKind.ActionObligation)
                continue;
            if (constraint.Subject != actionId)
                continue;

            return true;
        }

        return false;
    }
    public bool IsProhibited(long atMs, int actionId, PlanActionKind kind, PlanTargetId targetId)
        => TryFindProhibition(atMs, actionId, kind, targetId, out _);

    /// <summary>
    /// 与 <see cref="IsProhibited"/> **同一条判据**，但把挡住它的那一条约束交出来。
    ///
    /// <para>
    /// 存在的理由是归因：候选被挡住时，决策面需要说出"是哪一族挡的"（玩家禁用名单 / 时间轴门 /
    /// 复活 DoT 门 / 外部系统），而只回一个 bool 时这条信息只能靠猜。两份实现会分叉，
    /// 所以 <see cref="IsProhibited"/> 直接转调这里，判据只有一处。
    /// </para>
    /// <para>
    /// 顺序与 <see cref="IsProhibited"/> 一致：按集合里的存储顺序取**第一条**命中的硬禁令。
    /// </para>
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
    /// **区间版**合法性查询：从 <paramref name="fromMs"/> 到 <paramref name="toMs"/> 这一整段
    /// <c>(fromMs, toMs]</c> 里，是否有任何一刻被硬禁令覆盖。
    ///
    /// <para>
    /// <b>为什么必须有它。</b> <see cref="IsProhibited"/> 只回答"出发那一刻能不能做"。
    /// 对瞬时动作这够用；对<b>等待</b>不够：等待占的是整段区间，只看出发时刻的话，
    /// 一条足够长的等待可以在锁窗口**开始之前**发起、整段跨过 <see cref="PlanConstraintKind.ActionLock"/>，
    /// 于是"连等待都不许"在实现上被绕开，而契约里找不到它违反了什么。
    /// 契约因此把等待的合法性写成按整段 <c>(NowMs, WaitUntilMs]</c> 判定：
    /// <b>"没锁"与"整段无锁"是两件事。</b>
    /// </para>
    /// <para>
    /// <b>只有 <see cref="PlanConstraintKind.ActionLock"/> 参与区间判定。</b>
    /// <see cref="PlanConstraintKind.WindowBan"/> / <see cref="PlanConstraintKind.CategoryBan"/> 等
    /// 禁的是"在窗口内**发起**动作"（判的是发起时刻，点查询即正确），而等待本来就不受它们约束。
    /// 所以非等待动作传进来时本方法退化成对 <paramref name="fromMs"/> 的点查询——
    /// 那是"发起时刻"这个语义，不是"整段"。
    /// </para>
    /// <para>
    /// <b>端点按半开口径处理</b>（与 <see cref="PlannerClock"/> 一致）。等待覆盖 <c>(fromMs, toMs]</c>
    /// （左开：出发那一刻不在等待里；右闭：等到 toMs 那一刻都算在等），锁覆盖 <c>[StartMs, EndMs)</c>。
    /// 于是"等到锁开始那一刻"是**合法**的（<c>toMs == StartMs</c> 时两区间恰好相接不相交），
    /// 而"等到锁中间"或"跨过锁末尾"都**不合法**。同理，锁结束那一刻出发是合法的。
    /// </para>
    /// <para>
    /// 结束时刻未知的锁按 <c>[StartMs, +inf)</c> 处理：它与任何延伸到 <see cref="StartMs"/> 之后的
    /// 等待都相交，绝不会因为"不知道何时解禁"而被放行。
    /// </para>
    /// </summary>
    /// <param name="fromMs">区间起点（不含），通常是状态里的 <c>NowMs</c>。</param>
    /// <param name="toMs">区间终点（含），等待动作是 <see cref="PlanAction.WaitUntilMs"/>。</param>
    /// <param name="actionId">动作 id（0 表示"没指定"，与 <see cref="IsProhibited"/> 同义）。</param>
    /// <param name="kind">动作种类。</param>
    /// <param name="targetId">目标身份。</param>
    public bool IsProhibitedOver(long fromMs, long toMs, int actionId, PlanActionKind kind, PlanTargetId targetId)
    {
        // 非等待动作不占区间：它的合法性由发起时刻决定，点查询就是正确答案。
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

            // 区间相交：等待 (fromMs, toMs] 与锁 [StartMs, lockEnd) 相交，当且仅当
            // fromMs 早于锁结束、且锁起点早于 toMs。结束未知时锁结束按 +inf 处理。
            var lockEndMs = constraint.HasKnownEnd ? constraint.EndMs : long.MaxValue;
            if (fromMs < lockEndMs && constraint.StartMs < toMs)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 按索引读一条约束（用于把"是哪一条"写进证据）。越界返回 <c>false</c>。
    ///
    /// <para>
    /// 带上 <see cref="PlanConstraint.Version"/>：证据里的身份必须能区分"同一条约束的两个版本"，
    /// 否则追责时会把责任算到错误的版本头上。
    /// </para>
    /// </summary>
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
    /// 从 <paramref name="atMs"/> 起，最早的**行动锁**解禁时刻。
    ///
    /// <para>
    /// 这是 `ActionLock` 的逃逸路径所依赖的查询：锁窗口内连等待都禁，所以规划器不能靠"等一个动作"
    /// 走出去，只能靠 <see cref="IPlanningKernel.AdvanceToNextEvent"/> 把时间直接推到解禁时刻。
    /// </para>
    /// <para>
    /// 返回值三态，**不许压成两态**："没有锁"与"锁着但不知道什么时候解禁"是完全不同的两件事，
    /// 用同一个未知哨兵表达会让调用方把"此刻自由"读成"永久锁死"（或反过来）。
    /// </para>
    /// </summary>
    /// <param name="atMs">查询时刻。</param>
    /// <param name="lockEndMs">
    /// 最早解禁时刻；<paramref name="isLocked"/> 为假时无意义。
    /// 有锁但结束时刻未知时是 <see cref="PlannerClock.UnknownMs"/>。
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
            // 解禁时刻未知：没有可信的逃逸点（调用方必须据此报风险，而不是猜一个时刻）。
            if (!constraint.HasKnownEnd)
                return true;

            if (lockEndMs == PlannerClock.UnknownMs || constraint.EndMs < lockEndMs)
                lockEndMs = constraint.EndMs;
        }

        return locked;
    }

    /// <summary>
    /// 便利重载：只要解禁时刻。被锁且解禁时刻未知时返回 <see cref="PlannerClock.UnknownMs"/>，
    /// **没有锁时也返回未知**——所以需要区分这两种情形时必须用
    /// <see cref="TryGetActionLockEnd"/>，不能用这个重载。
    /// </summary>
    public long NextActionLockEndMs(long atMs)
    {
        TryGetActionLockEnd(atMs, out var lockEndMs);
        return lockEndMs;
    }

    /// <summary>给定时刻是否有软禁令（用于扣分而不是判死）。软约束从不禁止等待。</summary>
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
        // **`TargetObligation` 没有动作主体可比。** 它的 `Subject` 是"要落几次"，
        // 一个计数与某个动作 id 数值相等纯属巧合。按数值相等去比会造出一条
        // "打 2 次目标 vs 禁止动作 #2"的假冲突——而假冲突会把可行方案说成不可行，
        // 正是本方法文档里明写要避免的那一类错误。
        if (left.Kind == PlanConstraintKind.TargetObligation
            || right.Kind == PlanConstraintKind.TargetObligation)
        {
            return false;
        }

        if (left.Subject == right.Subject)
            return true;
        if (kindOfAction is null)
            return false;

        // 类别名 vs 动作名：CategoryBan 的主体是 PlanActionKind，另一条的主体是动作 id。
        // 它们数值永不相等，必须靠查表才能比较——查不到就当作"不是同一个主体"，
        // 而不是猜一个（假冲突会把可行方案说成不可行）。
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

    // 两个窗口是否相交；任一方结束未知时按"一直生效"处理，于是与它相交的条件是起点落在对方之后。
    private static bool IntervalsOverlap(in PlanConstraint left, in PlanConstraint right)
    {
        var leftEnd = left.HasKnownEnd ? left.EndMs : long.MaxValue;
        var rightEnd = right.HasKnownEnd ? right.EndMs : long.MaxValue;
        return left.StartMs < rightEnd && right.StartMs < leftEnd;
    }
}
