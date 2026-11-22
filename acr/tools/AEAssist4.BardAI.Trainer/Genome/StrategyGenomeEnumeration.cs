using System.Globalization;
using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Genome;

/// <summary>
/// 一次离散穷举的结果：总组合数、实际上限、真枚举到的点，以及截断账。
///
/// <para>
/// <see cref="Total"/> 按可搜索离散维的取值域相乘得到（与「实际枚举了几个」分开记），所以
/// 截断永远是可核对的：<see cref="Total"/> 减 <see cref="Points"/> 就是被丢掉的组合数。
/// </para>
/// </summary>
internal sealed record StrategyGenomeEnumeration(
    long Total,
    int MaxPoints,
    IReadOnlyList<SearchKnob> Discrete,
    IReadOnlyList<SearchPoint> Points)
{
    /// <summary>是否被上限截断。</summary>
    public bool Truncated => Points.Count < Total;

    /// <summary>被截断丢掉的组合数。</summary>
    public long Dropped => Total - Points.Count;

    /// <summary>一行穷举账目：维度、总数、实际点数、上限、是否截断、丢掉多少。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"discrete=[{string.Join(",", Discrete.Select(SearchKnobs.Name))}] total={Total} selected={Points.Count} maxPoints={MaxPoints} truncated={(Truncated ? "yes" : "no")} dropped={Dropped}");
}
