namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **把"世界声明的版本"从一帧一帧的投影里派生出来**——缓存键四元组的唯一来源，且只有它知道
/// 什么算"世界变了"。
///
/// <para>
/// 它存在的理由是两条**实测过的失败方式**，方向相反、代价也不对称：
/// </para>
/// <list type="bullet">
/// <item><description><b>每帧都变 ⇒ 缓存零命中。</b> 直接读 <see cref="PlannerState.Versions"/> 时
/// <c>AdvanceTo</c>/<c>SetGauge</c> 每次都会 <c>WithNextState()</c>；而投影出来的状态是**相对时间快照**
/// （`GcdRemainingMs` 每帧递减、`CombatEndMs = now + 常数` 每帧递增），它的内容按定义每帧都不同。
/// 用 `ComputeCheapKey()` 当判据会得到同一个结果：那个键的前几个分量就是这两个量。
/// 症状是"触发器工作正常、缓存从不命中"——没有任何断言会红。</description></item>
/// <item><description><b>从不改变 ⇒ 触发器是死的。</b> 那一档的症状相反：读数上一切正常，
/// 只是"状态变了"永远不会被报出来。</description></item>
/// </list>
/// <para>
/// <b>所以判据只取离散的观测事实</b>：自身 HP、死亡旗标、量谱值、敌人集合的形状（身份、可打性、
/// 无敌、HP 是否读得到）。**刻意排除**的：任何 `*RemainingMs`、`NowMs`、`CombatEndMs`、敌人 HP，
/// 以及**敌人距离**（连续量，追击时每帧都在变；可执行性由每帧 `IsLegal` 的射程判定重检，
/// 漏掉的后果只是多复用一帧，而折进来的后果是缓存永不命中）。
/// 取舍是不对称的，理由写在这里以免下一次有人把它"补全"：
/// <b>漏掉一个事实，代价是方案被多复用一帧，而每帧的执行回路都会重检游标处那一步</b>
/// （<see cref="PlanRecheck"/> 与 <see cref="PlanExecutionLoop"/> 的 `IsUsableAt`/`IsLegal`）；
/// **多算一个连续量，代价是缓存永不命中**，而那条路上没有任何自检。
/// </para>
/// <para>
/// 环境分量**不在这里自己算**：它来自 <see cref="IPlanningKernel.EnvironmentHashAt"/>，
/// 与 <see cref="IPlanningKernel.ModelHash"/> 同一口径（0 = 不声明，跳过而不是折成 1）。
/// 这里只负责"什么时候把状态版本 +1"，不负责重新定义环境。
/// </para>
/// <para>
/// <b>它是有状态的，且必须跨帧复用同一个实例</b>。每次投影新建一个的话，状态版本永远从 0 开始，
/// "世界变了"仍然读不出来。新一场调用 <see cref="Reset"/>。
/// </para>
/// <para>
/// **做成类而不是结构体**：它承载的是跨帧状态，复制一份就会得到两个各自从 1 开始计数的派生器，
/// 而副本之间永远不会相等——那正是缓存键随机化的另一种写法。类让"共享同一个实例"成为默认，
/// 复制必须是显式的、看得见的一次引用赋值。
/// </para>
/// </summary>
public sealed class PlanDeclaredVersions
{
    private long _stateVersion;
    private long _lastContentKey;
    private bool _initialized;

    /// <summary>新一场：状态版本归零，下一次 <see cref="Next"/> 重新发第一号。</summary>
    public void Reset()
    {
        _stateVersion = 0;
        _lastContentKey = 0;
        _initialized = false;
    }

    /// <summary>
    /// 这一帧的版本四元组。
    ///
    /// <para>
    /// **同一份状态连续调用两次返回相等的版本**（这条是缓存能命中的前提，有测试钉住）；
    /// 只有离散事实变了才让 <c>StateVersion</c> 前进。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核：约束版本、模型哈希与环境哈希都从它自报。</param>
    /// <param name="state">本帧投影出来的起点状态；只读，不会被改。</param>
    public PlanStateVersions Next(IPlanningKernel kernel, in PlannerState state)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var contentKey = ContentKey(in state);
        if (!_initialized || contentKey != _lastContentKey)
        {
            _initialized = true;
            _lastContentKey = contentKey;
            _stateVersion++;
        }

        var modelVersion = 0L;
        if (kernel.ModelHash != 0UL)
            modelVersion = PlanStateVersions.Initial.WithModelHash(kernel.ModelHash).ModelVersion;

        var environmentVersion = 0L;
        var environmentHash = kernel.EnvironmentHashAt(in state);
        if (environmentHash != 0UL)
            environmentVersion = PlanStateVersions.Initial.WithEnvironmentHash(environmentHash).EnvironmentVersion;

        // 约束分量的唯一来源就是约束集自己（`WithConstraints` 的文档写明这是推荐写法）。
        var constraintVersion = kernel.Constraints?.ConstraintVersion ?? 0L;

        return new PlanStateVersions(_stateVersion, constraintVersion, environmentVersion, modelVersion);
    }

    /// <summary>
    /// **"世界变了"的判据**：只折离散事实，逐项写在下面。
    ///
    /// <para>
    /// 它是 FNV-1a，与 <see cref="PlannerState.ComputeCheapKey"/> 同一个混合函数，但**取哪些字段
    /// 是这里说了算**——这正是两者不能互相顶替的原因：后者是"搜索去重"的键，必须覆盖状态内容；
    /// 本函数是"跨帧世界声明"的键，必须**忽略连续性进度**。
    /// </para>
    /// <para>
    /// 敌人 HP 刻意不进：每一条 DoT 跳都会改它，而它不改变方案的可执行性（只影响收益排序）。
    /// `HasKnownHp` 进：它从"读不到"变成"读得到"时，下游对同一槽位的解释变了。
    /// </para>
    /// </summary>
    private static long ContentKey(in PlannerState state)
    {
        var hash = 1469598103934665603UL;
        hash = Mix(hash, state.Hp);
        hash = Mix(hash, state.Mp);
        hash = Mix(hash, state.IsDead ? 1UL : 0UL);

        hash = Mix(hash, (ulong)state.GaugeSlotCount);
        for (var index = 0; index < state.GaugeSlotCount; index++)
        {
            var gauge = state.GaugeSlots[index];
            // **`SongRemainingMs` 是一个连续倒计时，不是离散事实。** 它每帧都在减，
            // 折进来等于折 `NowMs`，后果与上面列的那些完全一样。歌**换了一首**由
            // `ActiveSong` 那一格负责，到期由环境/推进负责——不需要把它拆成每帧一个版本。
            if (gauge.Field == (int)PlanGaugeField.SongRemainingMs)
                continue;

            hash = Mix(hash, (ulong)gauge.Field);
            hash = Mix(hash, (ulong)(uint)gauge.Value);
        }

        hash = Mix(hash, (ulong)state.EnemyCount);
        for (var index = 0; index < state.EnemyCount; index++)
        {
            var enemy = state.Enemies[index];
            hash = Mix(hash, enemy.Identity.ObjectId);
            hash = Mix(hash, (ulong)enemy.Identity.LifecycleOrdinal);
            hash = Mix(hash, enemy.IsTargetable ? 1UL : 0UL);
            hash = Mix(hash, enemy.IsInvulnerable ? 1UL : 0UL);
            hash = Mix(hash, enemy.HasKnownHp ? 1UL : 0UL);
        }

        return (long)hash;
    }

    private static ulong Mix(ulong current, ulong value)
    {
        for (var shift = 0; shift < 64; shift += 8)
        {
            current ^= (value >> shift) & 0xFFUL;
            current *= 1099511628211UL;
        }

        return current;
    }
}
