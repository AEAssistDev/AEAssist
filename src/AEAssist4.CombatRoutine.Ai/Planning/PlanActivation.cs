namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// **激活函数**：契约要求产物声明它，因为"同一份权重换个激活就是另一个模型"。
///
/// <para>
/// 只列<b>推理端实际实现过</b>的那几个。列一个没实现的档，等于允许它出现在产物里，
/// 而拒载逻辑还得专门为它写一条"不认识"分支——不如让它根本不存在。
/// </para>
/// </summary>
public enum PlanActivation : byte
{
    /// <summary><c>max(0, x)</c>。当前唯一被训练器写出来的档。</summary>
    Relu = 0,

    /// <summary><c>tanh(x)</c>。</summary>
    Tanh = 1,

    /// <summary>恒等（线性模型就是隐层宽 0 的特例，但这里保留一档便于对账）。</summary>
    Identity = 2
}

/// <summary>
/// 激活函数的唯一实现。**前向与训练共用它**，否则"训练时 tanh、推理时 relu"
/// 这种错误在两侧都自洽、只在合起来时错。
/// </summary>
public static class PlanActivations
{
    /// <summary>应用一个激活。未知档抛——不静默当线性。</summary>
    public static float Apply(PlanActivation activation, float value) => activation switch
    {
        PlanActivation.Relu => value > 0f ? value : 0f,
        PlanActivation.Tanh => MathF.Tanh(value),
        PlanActivation.Identity => value,
        _ => throw new ArgumentOutOfRangeException(nameof(activation), activation, "unrecognised activation")
    };

    /// <summary>可读名（进产物与报告）。未知档抛。</summary>
    public static string Describe(PlanActivation activation) => activation switch
    {
        PlanActivation.Relu => "relu",
        PlanActivation.Tanh => "tanh",
        PlanActivation.Identity => "identity",
        _ => throw new ArgumentOutOfRangeException(nameof(activation), activation, "unrecognised activation")
    };

    /// <summary>从可读名解析。不认识就抛——**不做"未知当 relu"的兜底**。</summary>
    public static PlanActivation Parse(string? name) => name switch
    {
        "relu" => PlanActivation.Relu,
        "tanh" => PlanActivation.Tanh,
        "identity" => PlanActivation.Identity,
        _ => throw new InvalidDataException($"Unrecognised activation '{name ?? "<null>"}'.")
    };
}
