namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 世界侧的**裁决器**：把 <see cref="PlanRandomRequest"/> 与 <see cref="PlanRandomKey"/> 变成一个
/// <see cref="PlanRandomOutcome"/>（<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.3）。
///
/// <para>
/// <b>按语义键采样，不按流消费。</b>每次裁决只读 <c>(seed, key)</c> 两个输入算一个哈希，
/// 与"这场推演第几次掷骰"无关。于是：
/// </para>
/// <list type="bullet">
/// <item>候选多打一发、少打一发，都**不会平移**后续判定的结果；</item>
/// <item>两条候选在同一刻触发同一处判定，拿到的是同一个 outcome（"配对随机场景"）；</item>
/// <item>重放同一条世界线不需要复位任何游标，只要 seed 相同。</item>
/// </list>
/// <para>
/// <b>这个类型不属于 planner。</b>它放在共享源码里只是为了"世界与训练器共用同一份裁决"，
/// 而 §4.3 的信息边界是"planner 拿分布、不拿 RNG 对象或 seed"。规划侧读的是
/// <see cref="Expectation"/>（一个纯算术），既没有 seed 也没有采样。<c>PlanSharedTypeIdentity</c>
/// 之外另有一条反射门钉住内核构造器不接受 seed。
/// </para>
/// <para>
/// <b>哈希不用 <c>string.GetHashCode</c>。</b>它在 .NET 里是每进程随机化的，
/// 用它做裁决就等于"同一份输入换一次进程就换一条世界线"。这里只用固定算术。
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
    /// 裁决一次判定。
    ///
    /// <para>
    /// 未声明（<see cref="PlanRandomRequest.IsDeclared"/> 为假）时返回
    /// <see cref="PlanRandomOutcome.None"/>——"没有待裁决的判定"与"裁决了但没给"是两件事，
    /// 前者不该被下游当成后者。
    /// </para>
    /// </summary>
    public PlanRandomOutcome Judge(in PlanRandomKey key, in PlanRandomRequest request)
    {
        if (!request.IsDeclared)
            return PlanRandomOutcome.None;

        if (!key.IsDeclared)
            throw new ArgumentException("A declared request needs a declared key.", nameof(key));

        if (request.Distribution == PlanRandomDistribution.CycleOfTrials)
        {
            // 固定节拍不是概率：它给不出"这一次独立掷出什么"。留一条通路就等于
            // 允许旧形状悄悄留在生产路径上，而 §4.3 明确要求替换它。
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
    /// 同一次判定的**期望值**（给规划侧用的纯算术，不需要 seed）。
    ///
    /// <para>
    /// 伯努利返回 <c>Numerator / Denominator</c>；节拍分布抛——把 4/5 折成 0.8 会让
    /// "每 5 次固定 4 次"看起来就是"每跳独立 80%"，而那正是要替换掉的东西。
    /// </para>
    /// </summary>
    public static float Expectation(in PlanRandomRequest request)
    {
        if (!request.IsDeclared)
            return 0f;

        return request.Distribution == PlanRandomDistribution.Bernoulli
            ? request.Numerator / (float)request.Denominator
            : throw new NotSupportedException(
                "CycleOfTrials has no expectation as an independent draw; request a Bernoulli distribution.");
    }

    /// <summary>
    /// 同一次判定的**确定性求积**：不需要 seed，也不需要复习任何游标。
    ///
    /// <para>
    /// 判据是 Bresenham 式的前缀计数：<c>floor(n·p) &gt; floor((n-1)·p)</c>，
    /// 其中 <c>n</c> 是这个接缝上的第几次判定（<see cref="PlanRandomKey.Ordinal"/>，
    /// 对诗心就是歌内的 3 秒边界序号，1 起、每首歌重新计数）。
    /// 于是<b>恰好 n 次里有 ⌊n·p⌋ 次命中</b>——均值与伯努利完全一致（差的只是 ≤ 1 的
    /// 前缀偏移），且没有任何随机性，搜索能读到确定的数。
    /// </para>
    /// <para>
    /// <b>为什么是 floor 而不是 ceil。</b>两种变体的长期均值相同，差的是<b>第一次命中落在第几次</b>：
    /// floor 在 p = 1/3 时给"不中、不中、中"，ceil 给"中、不中、不中"。而被替换掉的两条固定节拍
    /// ——诗心的"每 5 次给前 4 次"与鹰眼的"每第 N 次"——都是<b>先攒够再给</b>的相位（`useOrdinal`
    /// 从 1 起、`% N == 0` 才给），也就是说 floor 才是与旧节拍同相位的那一支。
    /// </para>
    /// <para>
    /// 这条对 R1.2 的验收很重要：采样改造必须与机制改造可分辨。"把随机形状换成真概率"不该顺带
    /// 让每个动作的第一次提交就白送一条 proc——那会把 R1.1 的收益基线与一批冻结阈值整体平移，
    /// 而平移的方向恰好是"看起来更赚"，于是没有任何断言会说它错。
    /// </para>
    /// <para>
    /// <b>它不是采样。</b>真实世界的"这一首歌到底拿了几层"必须由
    /// <see cref="Judge"/> 给出（那是带 seed 的独立采样）；求积只回答"如果按均值铺开，
    /// 这里会怎样"，用来在机会节点上给搜索一个确定的加权结果，不能当证据。
    /// </para>
    /// <para>
    /// 也不能退化成"概率过半就给"：0.8 &gt; 0.5 会让每次判定都给，
    /// 于是 14 次判定给 14 次命中——那不是求积，那是把概率当布尔用。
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

    /// <summary>把一个语义键写成一个稳定的诊断串（进事件/日志用，不参与裁决）。</summary>
    public static string DiagnosticKey(in PlanRandomKey key) =>
        key.IsDeclared ? key.ToString() : string.Empty;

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
