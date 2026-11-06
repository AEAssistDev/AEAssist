using System.Globalization;

namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 收益拆解：契约（<c>docs/contracts/planner-v1.md</c> "收益与标签"）里的**四个量分字段存**，
/// 单位一律与真实收益相同（浮点收益值，不是毫秒、不是时刻）。
///
/// <para>
/// 前两个向后看（已经发生），后两个向前看（还要发生）：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="CumulativeReward"/> — 从搜索起点到当前**已经发生**的真实累计收益，不含任何估值。</description></item>
/// <item><description><see cref="HorizonScore"/> — 搜索区间**剩余部分**的收益；区间没走完时非零。</description></item>
/// <item><description><see cref="TerminalValue"/> — <c>V(末端状态, 剩余环境与契约)</c>：视界截断补偿，
/// 从末端状态到终点与契约结束的期望收益。它是**截断补偿**，不是"多打几下"的收益，
/// 把它当区间收益加进去就会重复计算。</description></item>
/// <item><description><see cref="ReturnToGo"/> — 训练标签：从**被标注的状态**出发到终点与契约结束的期望收益。
/// 它和 <see cref="TerminalValue"/> 都是期望收益，但起点不同（任意被标注状态 vs 视界末端）。</description></item>
/// </list>
/// <para>
/// <b>为什么必须分字段。</b>揉成一个数会出现"为了抬高视界分去打一个回本很远的动作，看起来还更优"；
/// 把毫秒或时刻填进这四个字段里的任何一个，标签算术
/// <c>ReturnToGo(s) − ReturnToGo(s') = r</c> 就再也算不出来。这条算术是本类型存在的主要理由：
/// 它把"标签是不是同一个语义、有没有重复计入存量"变成可机械检查的式子。
/// </para>
/// <para>
/// <b>未知不是零。</b>读不到的量用 <see cref="float.NaN"/> 表示，并配 <see cref="HasScore"/> /
/// <see cref="HasReturnToGo"/> 这类显式标志。用 <c>0</c> 顶替会被读成"确实没有未来了"，
/// 那是把"不知道"伪装成一个确定的乐观结论。
/// </para>
/// <para>
/// <b>回本时刻不在本类型里。</b>回本点是**时刻**，不是收益；把它塞进收益拆解正是契约禁止的混用。
/// 不保留这个字段——没有类型就没有"用毫秒冒充收益"的入口。
/// </para>
/// </summary>
public readonly record struct PlanRewardBreakdown(
    // 视界内已发生的累计收益（向后）。
    float CumulativeReward,
    // 搜索区间剩余部分的收益（向后）。
    float HorizonScore,
    // 视界末端的截断补偿估值（向前）。
    float TerminalValue,
    // 从被标注状态出发的期望收益标签（向前）。
    float ReturnToGo)
{
    /// <summary>
    /// 零收益拆解：分数确实是零，但**标签未知**（<c>NaN</c>）。
    /// 没有方案的结果用它，因为"没规划过"不等于"未来收益是零"。
    /// </summary>
    public static PlanRewardBreakdown None { get; } = new(0f, 0f, 0f, float.NaN);

    /// <summary>
    /// 契约里的 <c>Score</c>：<c>CumulativeReward + HorizonScore + TerminalValue</c>。
    /// 任何一个分量未知时整体是 <c>NaN</c>（未知会传染，不会退化成"少加一项"）。
    /// </summary>
    public float Score => CumulativeReward + HorizonScore + TerminalValue;

    /// <summary>三个分数分量是否都已知（<see cref="Score"/> 可比较的前提）。</summary>
    public bool HasScore =>
        !float.IsNaN(CumulativeReward) && !float.IsNaN(HorizonScore) && !float.IsNaN(TerminalValue);

    /// <summary>截断补偿是否已知。</summary>
    public bool HasTerminalValue => !float.IsNaN(TerminalValue);

    /// <summary>训练标签是否已知（未知的标签不能拿来训练，也不能拿来算差距）。</summary>
    public bool HasReturnToGo => !float.IsNaN(ReturnToGo);

    /// <summary>
    /// 按给定权重合成一个标量（权重是策略，由调用方给，不是本类型的常量）。
    /// <see cref="TerminalValue"/> 不参与加权：它是截断补偿，权重随视界长度变化，
    /// 由调用方决定是否单独加，本方法不替它下结论。
    /// </summary>
    public float Weighted(float cumulativeWeight, float horizonWeight) =>
        CumulativeReward * cumulativeWeight + HorizonScore * horizonWeight;

    /// <summary>
    /// 累加另一个拆解：三个分数分量逐项相加（<c>NaN</c> 按浮点规则传染）。
    ///
    /// <para>
    /// <see cref="ReturnToGo"/> 的结果是 <c>NaN</c>，因为**标签不可相加**：它描述"从某个状态出发还剩多少"，
    /// 两个不同起点的标签相加没有语义。想要标签就问内核要某个具体状态的标签，不要拿累加凑一个。
    /// </para>
    /// </summary>
    public PlanRewardBreakdown Plus(in PlanRewardBreakdown other) => new(
        CumulativeReward + other.CumulativeReward,
        HorizonScore + other.HorizonScore,
        TerminalValue + other.TerminalValue,
        float.NaN);

    /// <summary>一条可读摘要（不含中文，符合 AEAS0001；数值按不变文化格式化，跨区域设置逐字节一致）。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"cumulative={CumulativeReward:R} horizon={HorizonScore:R} terminal={TerminalValue:R} returnToGo={ReturnToGo:R}");
}
