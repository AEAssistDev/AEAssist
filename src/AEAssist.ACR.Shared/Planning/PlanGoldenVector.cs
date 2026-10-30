namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一条黄金向量**：一行特征 + 导出那一刻这条特征得到的估值。
///
/// <para>
/// 契约 §7.2 要求"训练导出的 float 权重与包内 BCL 推理用黄金向量对账，含极值/缺值/饱和；
/// 明确数值容差、求和顺序和 tie-break"。本类型就是那句话的载体：
/// </para>
/// <list type="bullet">
/// <item><description><b>为什么是"导出时算的"而不是"手写的"</b>：手写的期望值验的是
/// "我以为我的前向是什么"，导出时算的验的是"包内那条前向与训练器那条前向是不是同一条"。
/// 后者才是会悄悄坏掉的那个——两份代码各自都自洽，合起来才错。</description></item>
/// <item><description><b>为什么带容差而不是逐位相等</b>：契约 §7.2 明确不承诺
/// 不同 CPU/JIT/SIMD 逐位等价。容差是**声明的**、进产物的，不是散在代码里的魔数。</description></item>
/// <item><description><b>为什么要覆盖极值与缺值</b>：只拿一批正常样本对账，
/// 会让"掩码全 0 时数学上仍然对"这种情形从来没被走到过。所以加载时必须**至少**有一条
/// 全部掩码位都置上的向量（缺值）与一条数值全为上限的向量（饱和）。</description></item>
/// </list>
/// </summary>
/// <param name="Features">特征行（长度必须等于 <see cref="PlanFeatures.Count"/>）。</param>
/// <param name="Mask">掩码（长度必须等于 <see cref="PlanFeatures.MaskBytes"/>）。</param>
/// <param name="Expected">导出那一刻这条特征得到的估值。</param>
/// <param name="Kind">这条向量的类别，用于检查覆盖面。</param>
public readonly record struct PlanGoldenVector(
    float[] Features,
    byte[] Mask,
    float Expected,
    PlanGoldenVectorKind Kind)
{
    /// <summary>这条向量是不是"缺值"那一类（掩码至少有一位被置上）。</summary>
    public bool HasMissingInput
    {
        get
        {
            if (Mask is null)
                return false;
            for (var index = 0; index < Mask.Length; index++)
            {
                if (Mask[index] != 0)
                    return true;
            }

            return false;
        }
    }
}

/// <summary>
/// 黄金向量的类别。**加载时必须见到 <see cref="MissingInput"/> 与 <see cref="Saturated"/>
/// 各至少一条**——那两类是矩阵乘法最容易在"看起来对"的情况下算错的地方。
/// </summary>
public enum PlanGoldenVectorKind : byte
{
    /// <summary>普通样本（来自真实训练集）。</summary>
    Sample = 0,

    /// <summary>极值/饱和：数值取到正常范围的上界。</summary>
    Saturated = 1,

    /// <summary>缺值：掩码位被置上、对应数值为 0。</summary>
    MissingInput = 2,

    /// <summary>全零向量（隐层偏置是否被正确加上的最敏感形状）。</summary>
    Zero = 3
}
