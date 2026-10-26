using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// D6 的**一个结构配置**：束搜索的四个整数。默认值就是包内常量（8 / 8 / 2 / 6），
/// 所以一份 <see cref="Default"/> 与没有 D6 那一步时的搜索逐位相同。
/// </summary>
/// <param name="Depth">束深（GCD 槽数）。</param>
/// <param name="BeamWidth">束宽。</param>
/// <param name="OgcdPerSlot">每槽 oGCD 预算。</param>
/// <param name="GcdBranches">GCD 分支上限（结构动作不占这个额度）。</param>
internal readonly record struct StructureConfig(int Depth, int BeamWidth, int OgcdPerSlot, int GcdBranches)
{
    /// <summary>出厂配置（= <see cref="BardSequenceSearch"/> 的四个默认常量）。</summary>
    public static StructureConfig Default => new(
        BardSequenceSearch.DefaultDepth,
        BardSequenceSearch.DefaultBeamWidth,
        BardSequenceSearch.OgcdPerSlot,
        BardSequenceSearch.GcdBranches);

    /// <summary>取一个坐标的值。</summary>
    public int Get(StructureCoordinate coordinate) => coordinate switch
    {
        StructureCoordinate.Depth => Depth,
        StructureCoordinate.BeamWidth => BeamWidth,
        StructureCoordinate.OgcdPerSlot => OgcdPerSlot,
        StructureCoordinate.GcdBranches => GcdBranches,
        _ => throw new ArgumentOutOfRangeException(nameof(coordinate)),
    };

    /// <summary>换一个坐标的值（其余不动）。</summary>
    public StructureConfig With(StructureCoordinate coordinate, int value) => coordinate switch
    {
        StructureCoordinate.Depth => this with { Depth = value },
        StructureCoordinate.BeamWidth => this with { BeamWidth = value },
        StructureCoordinate.OgcdPerSlot => this with { OgcdPerSlot = value },
        StructureCoordinate.GcdBranches => this with { GcdBranches = value },
        _ => throw new ArgumentOutOfRangeException(nameof(coordinate)),
    };

    /// <summary>坐标名（报告与命令行回显用；ASCII）。</summary>
    public string Describe(StructureCoordinate coordinate) => coordinate switch
    {
        StructureCoordinate.Depth => "depth",
        StructureCoordinate.BeamWidth => "beamWidth",
        StructureCoordinate.OgcdPerSlot => "ogcdPerSlot",
        StructureCoordinate.GcdBranches => "gcdBranches",
        _ => throw new ArgumentOutOfRangeException(nameof(coordinate)),
    };

    /// <summary>短文本：`depth=8 width=8 ogcdPerSlot=2 gcdBranches=6`。</summary>
    public override string ToString() =>
        $"depth={Depth} width={BeamWidth} ogcdPerSlot={OgcdPerSlot} gcdBranches={GcdBranches}";
}

/// <summary>D6 坐标搜索的四个坐标（顺序 = 每轮的处理顺序，确定性）。</summary>
internal enum StructureCoordinate : byte
{
    Depth,
    BeamWidth,
    OgcdPerSlot,
    GcdBranches,
}

/// <summary>
/// D6 的固定网格：**小、确定、写死**。坐标搜索一次只动一个坐标，其余保持现任；
/// 网格本身不随命令行变化，所以同一组输入的报告可以逐位比较（墙钟字段除外）。
/// </summary>
internal static class StructureGrid
{
    /// <summary>束深候选（GCD 槽数）。</summary>
    internal static readonly int[] Depth = [4, 6, 8, 10, 12];

    /// <summary>束宽候选。</summary>
    internal static readonly int[] BeamWidth = [4, 8, 12, 16];

    /// <summary>
    /// 每槽 oGCD 预算候选。执行层与 <see cref="BardSequenceSearch.OgcdOption"/> 只有两个位置，
    /// 所以 3 在搜索里仍是"两个位置"——这是要报告的读数，不是隐藏的等价。
    /// </summary>
    internal static readonly int[] OgcdPerSlot = [1, 2, 3];

    /// <summary>GCD 分支候选。</summary>
    internal static readonly int[] GcdBranches = [4, 6, 8];

    /// <summary>四个坐标的顺序（= 每轮的坐标顺序）。</summary>
    internal static readonly StructureCoordinate[] Coordinates =
    [
        StructureCoordinate.Depth,
        StructureCoordinate.BeamWidth,
        StructureCoordinate.OgcdPerSlot,
        StructureCoordinate.GcdBranches,
    ];

    /// <summary>某个坐标的候选表。</summary>
    internal static int[] Values(StructureCoordinate coordinate) => coordinate switch
    {
        StructureCoordinate.Depth => Depth,
        StructureCoordinate.BeamWidth => BeamWidth,
        StructureCoordinate.OgcdPerSlot => OgcdPerSlot,
        StructureCoordinate.GcdBranches => GcdBranches,
        _ => throw new ArgumentOutOfRangeException(nameof(coordinate)),
    };
}

/// <summary>
/// 一份具体的网格（四个候选表）。生产用 <see cref="Default"/>=<see cref="StructureGrid"/>；
/// 测试用一个更小的网格把端到端成本压到秒级（"一个候选、一代"），不改生产网格。
/// </summary>
internal sealed record StructureGridSet(int[] Depth, int[] BeamWidth, int[] OgcdPerSlot, int[] GcdBranches)
{
    /// <summary>D6 计划写死的网格。</summary>
    public static StructureGridSet Default => new(
        StructureGrid.Depth, StructureGrid.BeamWidth, StructureGrid.OgcdPerSlot, StructureGrid.GcdBranches);

    /// <summary>某个坐标的候选表。</summary>
    public int[] Values(StructureCoordinate coordinate) => coordinate switch
    {
        StructureCoordinate.Depth => Depth,
        StructureCoordinate.BeamWidth => BeamWidth,
        StructureCoordinate.OgcdPerSlot => OgcdPerSlot,
        StructureCoordinate.GcdBranches => GcdBranches,
        _ => throw new ArgumentOutOfRangeException(nameof(coordinate)),
    };
}
