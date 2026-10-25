namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 唯一一份**收益类**可训参数集（安全参数不在这里：伶牙俐齿安全冗余是用户设置
/// <see cref="BardPolicy.IronJawsSafetyMs"/>，恢复守卫与爆发保持门是产品行为）。
/// 默认值（<see cref="Prior"/>）逐个等于它们原先散落处的硬编码常量（θ = 2.0、DoT 刷新窗 8 000 /
/// 倍率比 1.216 / 完美音调余量 200 / 绝峰箭压窗 5 000、开窗提前量 250 与死区 0.04、两个溢出价 35 / 140、
/// oGCD 集合分支上限 4），所以传 <see cref="Prior"/> 时读数与改造前逐位相同。
/// **每一维都有决策侧的消费者**（2026-10-25 接线，见各字段注释）：θ → `BardDamageModel.ObjectiveDamage`
/// 与 `BardWindowPlanner.WindowScore`；刷新窗 → 诊断标签 / `Experimental/` 谓词；倍率比 → `IronJawsDue`；
/// 压窗 → `ApexArrowDue`；余量 → `PitchPerfectDue`；提前量 → 开窗门；死区 → `ChooseWindowStart`；
/// 两个溢出价 → `BardRollout` 的量谱结算；分支上限 → `CollectOgcdOptions`。
/// **单位是"实际值"，不是权重数组里的原始系数**：换算只发生在消费点（例如
/// <see cref="BardValuation.FromTuning"/> 对 DoT 刷新窗夹取一次），训练器搜的就是它真正想要的数。
/// </summary>
public readonly record struct BardTuning
{
    /// <summary>基因组维数（<see cref="ToWeights"/> 的长度，训练器的搜索空间）。</summary>
    public const int Count = 10;

    /// <summary>旧扁平权重布局的维数。**只用于解码旧文件**（`FromWeights` 的 388 分支），生产与训练的基因组是 <see cref="Count"/> 维。</summary>
    public const int LegacyCount = 388;

    /// <summary>构造先验（全字段带初始值；C# 要求有字段初始值的结构显式声明无参构造）。</summary>
    public BardTuning()
    {
    }

    /// <summary>团辅 θ：`ObjectiveDamage = 期望伤害 × (团辅 ? 1 + θ : 1)`（0.5..4.0，现值 2.0）。</summary>
    public float PartyBuffWeight { get; init; } = 2.0f;

    /// <summary>
    /// DoT 刷新窗口（毫秒）：DoT 剩余 ≤ 它才计刷新价值（3 000..15 000，现值 8 000）。估值侧由
    /// <see cref="BardValuation.FromTuning"/> 读它，诊断意图 <see cref="BardPolicy.CurrentIntent"/> 的
    /// `Maintain` 判据也读它。
    /// </summary>
    public long DotRefreshWindowMs { get; init; } = 8_000L;

    /// <summary>伶牙俐齿的倍率比门槛：较短那条 DoT 的剩余倍率比 &gt; 它才值得提前刷（1.05..1.40，现值 1.216）。</summary>
    public float DotRefreshRatio { get; init; } = 1.216f;

    /// <summary>绝峰箭在爆发窗开启前压着不发的窗口（毫秒，0..10 000，现值 5 000）。</summary>
    public long ApexHoldForWindowMs { get; init; } = 5_000L;

    /// <summary>完美音调"截止点还差一跳"的余量（毫秒，0..1 000，现值 200）。</summary>
    public long PitchPerfectSlackMs { get; init; } = 200L;

    /// <summary>开窗门的提前量（毫秒，0..1 000，现值 250）：`t_w − 它` 起允许交爆发开关。</summary>
    public long WindowGateLeadMs { get; init; } = 250L;

    /// <summary>开窗候选的死区（0..0.15，现值 0.04）：最优候选没比"现在就开"高出它就直接现在开。</summary>
    public float WindowDeadZone { get; init; } = 0.04f;

    /// <summary>灵魂之声溢出负分（0..100，现值 35 = 5 点 × 7 威力）：量谱满时白丢那一层。</summary>
    public float SoulVoiceOverflowPrice { get; init; } = 35f;

    /// <summary>诗心溢出负分（0..300，现值 140 = 完美音调 3 层 − 2 层）：层满时的边际白丢。</summary>
    public float RepertoireOverflowPrice { get; init; } = 140f;

    /// <summary>
    /// oGCD 集合枚举的上限（1..<see cref="BardSequenceSearch.MaxOgcdOptions"/>，现值 4）：搜索每槽把纯伤害
    /// oGCD 枚举成几个变体（算力/质量权衡）。生成之后按它截断，排序与筛选准则不变。
    /// </summary>
    public int OgcdSetBranches { get; init; } = 4;

    /// <summary>先验：每个字段等于它原先的硬编码常量。`default(BardTuning)` 是**全 0**，不是先验。</summary>
    public static BardTuning Prior => new();

    /// <summary>
    /// 从扁平数组读基因组。两种形状，两种语义：
    /// <list type="bullet">
    /// <item>长度 <see cref="Count"/>（10）：**直接按字段顺序读**，训练器落盘的基因组就是它。</item>
    /// <item>长度 <see cref="LegacyCount"/>（388）：**按旧布局的估值段解码**（见
    /// <see cref="BardValuation.FromWeights"/>）。只有第 0 维"DoT 刷新窗"有同义字段；旧段其余七维没有
    /// 同义项，一律取 <see cref="Prior"/>。**不做纯位置拷贝**：旧段是原始系数、新基因组是实际值。</item>
    /// <item>其它长度：抛 <see cref="ArgumentException"/>——静默落先验会掩盖"发的是别的基因组"。</item>
    /// </list>
    /// </summary>
    /// <param name="weights">10 维基因组或旧 388 维扁平权重。</param>
    public static BardTuning FromWeights(ReadOnlySpan<float> weights)
    {
        if (weights.Length == Count)
        {
            return new BardTuning
            {
                PartyBuffWeight = weights[0],
                DotRefreshWindowMs = (long)weights[1],
                DotRefreshRatio = weights[2],
                ApexHoldForWindowMs = (long)weights[3],
                PitchPerfectSlackMs = (long)weights[4],
                WindowGateLeadMs = (long)weights[5],
                WindowDeadZone = weights[6],
                SoulVoiceOverflowPrice = weights[7],
                RepertoireOverflowPrice = weights[8],
                OgcdSetBranches = (int)weights[9],
            };
        }

        if (weights.Length == LegacyCount)
        {
            var legacy = BardValuation.FromWeights(weights);
            return Prior with { DotRefreshWindowMs = legacy.DotRefreshWindowMs };
        }

        throw new ArgumentException(
            $"Expected {Count} tuning values or {LegacyCount} legacy weights, got {weights.Length}.",
            nameof(weights));
    }

    /// <summary>
    /// 写成 10 维基因组（字段顺序与 <see cref="FromWeights"/> 的 10 维分支一致）；整数字段按 float 落盘，
    /// 往返一次逐位相等。
    /// </summary>
    public float[] ToWeights() =>
    [
        PartyBuffWeight,
        DotRefreshWindowMs,
        DotRefreshRatio,
        ApexHoldForWindowMs,
        PitchPerfectSlackMs,
        WindowGateLeadMs,
        WindowDeadZone,
        SoulVoiceOverflowPrice,
        RepertoireOverflowPrice,
        OgcdSetBranches,
    ];
}
