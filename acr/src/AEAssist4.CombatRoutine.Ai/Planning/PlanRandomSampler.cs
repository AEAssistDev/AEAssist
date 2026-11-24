namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 世界侧的裁决器：把 <see cref="PlanRandomRequest"/> 与 <see cref="PlanRandomKey"/> 变成一个 <see cref="PlanRandomOutcome"/>。
///
/// <para>
/// 按语义键采样，不按流消费：每次裁决只读 <c>(seed, key)</c> 算一个哈希，与"这场推演第几次掷骰"无关。
/// 于是候选多打一发不会平移后续判定，两条候选在同一刻触发同一处判定时会拿到同一个 outcome（配对随机场景），
/// 重放同一条世界线也不需要复位任何游标。这个类型不属于 planner，放在共享源码里只为了让世界与训练器共用同一份裁决：
/// 规划侧读的是求积（纯算术），既没有 seed 也没有采样。
/// 哈希不用 <c>string.GetHashCode</c>（它在 .NET 里逐进程随机化，用它等于换一次进程就换一条世界线），这里只用固定算术。
/// </para>
/// </summary>
public readonly struct PlanRandomSampler
{
    private readonly ulong _seed;

    /// <summary>用一条世界线的 seed 建裁决器。</summary>
    public PlanRandomSampler(ulong seed) => _seed = seed;

    /// <summary>这条世界线的 seed。只给诊断与产物回执用。</summary>
    public ulong Seed => _seed;

    /// <summary>
    /// 裁决一次判定。未声明（<see cref="PlanRandomRequest.IsDeclared"/> 为假）时返回
    /// <see cref="PlanRandomOutcome.None"/>——"没有待裁决的判定"与"裁决了但没给"是两件事，前者不该被下游当成后者。
    /// </summary>
    public PlanRandomOutcome Judge(in PlanRandomKey key, in PlanRandomRequest request)
    {
        if (!request.IsDeclared)
            return PlanRandomOutcome.None;

        if (!key.IsDeclared)
            throw new ArgumentException("A declared request needs a declared key.", nameof(key));

        if (request.Distribution == PlanRandomDistribution.CycleOfTrials)
        {
            // 固定节拍不是概率：它给不出"这一次独立掷出什么"。留一条通路就等于允许它悄悄留在生产路径上。
            throw new NotSupportedException(
                "CycleOfTrials has no per-trial sample; request a Bernoulli distribution instead.");
        }

        var numerator = request.Numerator;
        var denominator = request.Denominator;
        if (denominator <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "The denominator must be positive.");

        var draw = (int)(Mix(_seed, key) % (ulong)denominator);
        return new PlanRandomOutcome(key, draw < numerator);
    }

    /// <summary>
    /// 同一次判定的确定性求积：不需要 seed，也不需要复习任何游标。
    ///
    /// <para>
    /// 判据是 Bresenham 式的前缀计数：<c>floor(n·p) &gt; floor((n-1)·p)</c>，<c>n</c> 是这个接缝上的第几次判定
    /// （<see cref="PlanRandomKey.Ordinal"/>）。于是恰好 n 次里有 ⌊n·p⌋ 次命中，均值与伯努利一致（差 ≤ 1 的前缀偏移），
    /// 且没有任何随机性。用 floor 而不是 ceil，因为两者差的正是"第一次命中落在第几次"：floor 在 p = 1/3 时给
    /// "不中、不中、中"，而被替换掉的两条固定节拍（诗心"每 5 次给前 4 次"、鹰眼"每第 N 次"）都是先攒够再给的相位，
    /// 换形状不该顺带白送一条 proc，否则收益基线会整体平移而没有任何断言会说它错。
    /// </para>
    /// <para>
    /// 它不是采样：真实世界的"这一首歌拿了几层"必须由 <see cref="Judge"/> 给出（带 seed 的独立采样），
    /// 求积只回答"按均值铺开这里会怎样"，不能当证据。也不能退化成"概率过半就给"：0.8 &gt; 0.5 会让每次判定都给。
    /// </para>
    /// </summary>
    public static bool Quadrature(in PlanRandomRequest request)
    {
        if (!request.IsDeclared)
            return false;

        if (request.Distribution != PlanRandomDistribution.Bernoulli)
        {
            throw new NotSupportedException(
                "CycleOfTrials has no quadrature; request a Bernoulli distribution.");
        }

        var ordinal = request.Key.Ordinal;
        if (ordinal <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                "A quadrature request needs a positive ordinal (the trial index of this seam).");
        }

        var denominator = (long)request.Denominator;
        var numerator = (long)request.Numerator;
        // floor(n·p) > floor((n-1)·p)
        return ((ordinal * numerator) / denominator)
            > (((ordinal - 1L) * numerator) / denominator);
    }

    // splitmix64 的最后一步混合：对 (seed, key) 三个分量做一次雪崩。
    // 固定算术、无表、无 JIT 相关行为，跨平台逐位一致。
    private static ulong Mix(ulong seed, in PlanRandomKey key)
    {
        var hash = seed;
        hash = Combine(hash, (ulong)(byte)key.Source);
        hash = Combine(hash, (ulong)key.AtMs);
        hash = Combine(hash, (ulong)(uint)key.Ordinal);

        hash += 0x9E3779B97F4A7C15UL;
        hash = (hash ^ (hash >> 30)) * 0xBF58476D1CE4E5B9UL;
        hash = (hash ^ (hash >> 27)) * 0x94D049BB133111EBUL;
        return hash ^ (hash >> 31);
    }

    private static ulong Combine(ulong hash, ulong value)
    {
        hash ^= value + 0x9E3779B97F4A7C15UL + (hash << 6) + (hash >> 2);
        return hash;
    }
}
