using AEAssist.ACR.Shared.Planning;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// L1 的一个候选：目录动作 + 落到具体目标上的规划动作 + 当前收益。
///
/// <para>
/// <see cref="Gain"/> 是**即时精确收益**（直伤 + DoT 剩余跳伤差值），不是搜索的累计回报；
/// <see cref="IsFire"/> 的候选 Gain 恒为 0——L2 点着的组按"必须打"处理，不参与收益比较，
/// 组内顺序由 <see cref="Ordinal"/>（<see cref="BardAction"/> 的序号）决定。
/// </para>
/// </summary>
public readonly struct GreedyCandidate
{
    /// <summary>构造一个候选。</summary>
    public GreedyCandidate(BardAction catalog, in PlanAction action, float gain, bool isFire)
    {
        Catalog = catalog;
        Action = action;
        Gain = gain;
        IsFire = isFire;
    }

    /// <summary>包目录里的动作（唯一能交给宿主的身份）。</summary>
    public BardAction Catalog { get; }

    /// <summary>带目标的规划动作（<c>IsLegal</c> 与提交都用它）。</summary>
    public PlanAction Action { get; }

    /// <summary>即时精确收益；Fire 候选为 0。</summary>
    public float Gain { get; }

    /// <summary>这一发是否被 L2 点着（必须打）。</summary>
    public bool IsFire { get; }

    /// <summary>目录序号：并列时的确定性次序，也是"组内谁先打"的唯一依据。</summary>
    public int Ordinal => (int)Catalog;
}
