namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **一次搜索里不变的那一半设置**（A5，2026-10-25）：深度 / 束宽 / 开窗门的窗口起点 / 歌轴两档 /
/// 安全冗余。同一个决策帧里"当前目标"与"次焦点"两次搜索共用同一份，
/// 所以由 `BardDecisionLoop` 每帧装配一次（<see cref="BardSearchRequest"/> 的 settings 半）。
/// 默认值就是拆分前 `Decide` 的可选参数默认值（8 槽 / 束宽 8 / 不做门 / 不重唱 / 2 秒安全冗余）——
/// 传默认值时读数与拆分前逐位相同。
/// </summary>
public readonly record struct BardSearchSettings(
    int Depth,
    int BeamWidth,
    long WindowStartRelativeMs,
    bool SongOnBurst,
    long SongWindowStartRelativeMs,
    long IronJawsSafetyMs,
    int OgcdPerSlot = BardSequenceSearch.OgcdPerSlot,
    int GcdBranches = BardSequenceSearch.GcdBranches)
{
    /// <summary>拆分前 `Decide` 的默认值组合（8 槽 / 束宽 8 / 不做开窗门 / 不重唱 / 2 秒安全冗余）。</summary>
    public static BardSearchSettings Default => new(
        BardSequenceSearch.DefaultDepth,
        BardSequenceSearch.DefaultBeamWidth,
        BardSequenceSearch.NoWindowGate,
        SongOnBurst: false,
        BardSequenceSearch.NoWindowGate,
        BardSequenceSearch.DefaultIronJawsSafetyMs,
        BardSequenceSearch.OgcdPerSlot,
        BardSequenceSearch.GcdBranches);
}

/// <summary>
/// **一次搜索的完整请求**（A5，2026-10-25，替代 `Decide` 的 13 个位置参数）。
/// 分两半：
/// <list type="bullet">
/// <item><b>每次搜索变化的部分</b>：根 rollout、决策帧、第一槽可用位图、根帧剩余秒——
/// 次焦点那次搜索只换这四个（<see cref="WithVariation"/>）；</item>
/// <item><b>一帧内不变的部分</b>：<see cref="BardSearchSettings"/>（深度 / 束宽 / 窗口 / 歌轴 / 安全冗余）。</item>
/// </list>
/// `readonly ref struct` 是因为位图是 `ReadOnlySpan&lt;bool&gt;`（不分配）；它只在决策帧内活着。
/// </summary>
public readonly ref struct BardSearchRequest
{
    public BardSearchRequest(
        BardRollout root,
        BardState frame,
        BardControl control,
        BardTuning tuning,
        BardSearchSettings settings,
        ReadOnlySpan<bool> firstSlotAllowed,
        double? fightRemainingSec)
    {
        Root = root;
        Frame = frame;
        Control = control;
        Tuning = tuning;
        Settings = settings;
        FirstSlotAllowed = firstSlotAllowed;
        FightRemainingSec = fightRemainingSec;
    }

    /// <summary>决策帧的 rollout（<see cref="BardRollout.FromFrame"/>）。</summary>
    public readonly BardRollout Root;

    /// <summary>决策帧的状态（`ToState` 的基准）。</summary>
    public readonly BardState Frame;

    /// <summary>玩家手动控制（禁用 / 关爆发 / 关 DoT）。**每一槽都过它**。</summary>
    public readonly BardControl Control;

    /// <summary>当次收益参数集（θ / 三道门 / 溢出价 / oGCD 分支上限）。</summary>
    public readonly BardTuning Tuning;

    /// <summary>一帧内不变的搜索设置。</summary>
    public readonly BardSearchSettings Settings;

    /// <summary>
    /// 第一槽的可用位图（长度 = <see cref="BardActions.Count"/>；空 = 只按 rollout 自己的判据）。
    /// 由 <see cref="BardTargetArbiter.FillSlotBitmap"/> 构造；往后几槽一律用 `BardRollout.CanUse`。
    /// </summary>
    public readonly ReadOnlySpan<bool> FirstSlotAllowed;

    /// <summary>
    /// **根帧**的战斗剩余秒（`null` = 不知道：DoT 估值终点不按战斗结束收紧，仍是根帧 + 一个 DoT 周期）。
    /// </summary>
    public readonly double? FightRemainingSec;

    /// <summary>
    /// 最小请求：设置取 <see cref="BardSearchSettings.Default"/>、剩余秒取 `null`。测试与诊断用它，
    /// 读数与拆分前传默认参数的调用逐位相同。
    /// </summary>
    public static BardSearchRequest Basic(
        BardRollout root,
        BardState frame,
        BardControl control,
        BardTuning tuning,
        ReadOnlySpan<bool> firstSlotAllowed) =>
        new(root, frame, control, tuning, BardSearchSettings.Default, firstSlotAllowed, null);

    /// <summary>换设置（返回新请求；原请求不变）。</summary>
    public BardSearchRequest WithSettings(BardSearchSettings settings) =>
        new(Root, Frame, Control, Tuning, settings, FirstSlotAllowed, FightRemainingSec);

    /// <summary>
    /// 换"每次搜索变化的那四个"（根 / 帧 / 位图 / 剩余秒），设置沿用。
    /// 次焦点那次搜索用它——这正是把 13 个位置参数拆成"装配一次 + 换四项"的意义。
    /// </summary>
    public BardSearchRequest WithVariation(
        BardRollout root,
        BardState frame,
        ReadOnlySpan<bool> firstSlotAllowed,
        double? fightRemainingSec) =>
        new(root, frame, Control, Tuning, Settings, firstSlotAllowed, fightRemainingSec);
}
