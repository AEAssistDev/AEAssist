namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一次随机判定已经掷出的结果，**由世界交给纯机制**，机制自己不取样
/// （<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.3）。
///
/// <para>
/// 契约的原话是"纯机制接收显式 outcome，世界负责取样；planner 拿概率分布，不能拿世界 RNG 对象、
/// 计数器或未来 script"。这个类型就是那个"显式 outcome"的载体：它只带**语义键**与**是否命中**，
/// 不带 seed、不带计数器、不带脚本下标——任何一种"能倒推出下一次会怎样"的字段都会把
/// 世界的随机源泄漏进推演。
/// </para>
/// <para>
/// <b>键是 <see cref="PlanRandomKey"/>，不是字符串。</b>字符串比较要把键格式化出来，
/// 而这条路径在搜索里一次推演要走几十遍；结构体比较既零分配，又天然挡住"键里塞了别的东西"。
/// </para>
/// <para>
/// <b>零值是"没有 outcome"</b>（<see cref="None"/>）：词法上就是 <c>default</c>，
/// 于是"没传"与"传了个空"不可能有两种编码。
/// </para>
/// </summary>
public readonly record struct PlanRandomOutcome
{
    /// <summary>没有 outcome：本次转移里没有任何随机判定需要外部裁决。</summary>
    public static PlanRandomOutcome None { get; } = default;

    /// <summary>构造一个已裁决的 outcome。</summary>
    /// <param name="key">语义键（见 <see cref="PlanRandomKey"/>）。</param>
    /// <param name="granted">是否命中。</param>
    public PlanRandomOutcome(in PlanRandomKey key, bool granted)
    {
        Key = key;
        Granted = granted;
    }

    /// <summary>语义键：这条 outcome 回答的是哪一个判定。</summary>
    public PlanRandomKey Key { get; }

    /// <summary>是否命中。</summary>
    public bool Granted { get; }

    /// <summary>是否声明了一个 outcome。</summary>
    public bool IsDeclared => Key.IsDeclared;

    /// <summary>这条 outcome 是否回答的是 <paramref name="key"/> 这个判定。</summary>
    public bool Answers(in PlanRandomKey key) => IsDeclared && Key.Equals(key);

    /// <summary>诊断用的短串（英文，符合 AEAS0001）。</summary>
    public override string ToString() => IsDeclared ? $"{Key}={(Granted ? 1 : 0)}" : "none";
}
