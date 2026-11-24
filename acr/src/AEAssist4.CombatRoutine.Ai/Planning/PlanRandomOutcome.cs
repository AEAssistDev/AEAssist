namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一次随机判定已经掷出的结果，由世界交给纯机制，机制自己不取样。
/// 只带语义键与是否命中：不带 seed、计数器、脚本下标——任何"能倒推出下一次会怎样"的字段都会把世界的随机源泄漏进推演。
/// 键用 <see cref="PlanRandomKey"/> 而不是字符串：这条路径一次推演要走几十遍，结构体比较零分配，
/// 也天然挡住"键里塞了别的东西"。零值就是"没有 outcome"（<see cref="None"/>），于是"没传"与"传了个空"不可能有两种编码。
/// </summary>
public readonly record struct PlanRandomOutcome
{
    /// <summary>没有 outcome：本次转移里没有任何随机判定需要外部裁决。</summary>
    public static PlanRandomOutcome None { get; } = default;

    /// <summary>构造一个已裁决的 outcome。</summary>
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
