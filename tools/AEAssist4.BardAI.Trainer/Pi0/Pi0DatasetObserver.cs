using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 数据集的只读观察器：挂在 <see cref="DirectWorldReplay.Run"/> 上，在每条 GCD 行提交前读世界，
/// 产出 GCD 决策点（标签 = 该 GCD）与锚定的 oGCD 决策点（标签 = <see cref="Pi0Labels.OgcdLabelAt"/>）。
/// 不改世界状态。
/// </summary>
internal sealed class Pi0DatasetObserver : IReplayRowObserver
{
    private readonly string _set;
    private readonly int _parseIndex;
    private readonly long _durationMs;
    private readonly IReadOnlyDictionary<FflogsReferenceSequence.ActionRow, int> _anchors;
    private readonly List<Pi0DecisionPoint> _points = [];

    /// <summary>GCD 锚点的 oGCD 标签表（行引用 → 标签类下标）。</summary>
    public Pi0DatasetObserver(
        string set,
        int parseIndex,
        long durationMs,
        IReadOnlyDictionary<FflogsReferenceSequence.ActionRow, int> anchors)
    {
        _set = set;
        _parseIndex = parseIndex;
        _durationMs = durationMs;
        _anchors = anchors;
    }

    /// <summary>产出的决策点（重放顺序）。</summary>
    public IReadOnlyList<Pi0DecisionPoint> Points => _points;

    /// <summary>GCD 决策点里标签被强制并入掩码的次数。</summary>
    public int ForcedGcd { get; private set; }

    /// <summary>oGCD 决策点里标签被强制并入掩码的次数。</summary>
    public int ForcedOgcd { get; private set; }

    /// <inheritdoc />
    public void BeforeRow(SimulatedCombatWorld world, FflogsReferenceSequence.ActionRow row)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(row);
        if (row.Kind != "gcd" || !_anchors.TryGetValue(row, out var ogcdLabel))
            return;
        if (!Pi0Candidates.TryActionOf(row.Id, out var gcdAction))
            return;

        var gcdLabel = (int)gcdAction;
        var gcdMask = Pi0Candidates.MaskFor(world, Pi0Lane.Gcd);
        var gcdForced = (gcdMask & Pi0Candidates.Bit(gcdLabel)) == 0;
        gcdMask |= Pi0Candidates.Bit(gcdLabel);
        if (gcdForced)
            ForcedGcd++;
        _points.Add(new Pi0DecisionPoint(_set, _parseIndex, Pi0Lane.Gcd, row.T,
            Features(world, Pi0Lane.Gcd), gcdMask, gcdLabel, gcdForced));

        var ogcdMask = Pi0Candidates.MaskFor(world, Pi0Lane.Ogcd);
        var ogcdForced = ogcdLabel != Pi0Candidates.NoneIndex && (ogcdMask & Pi0Candidates.Bit(ogcdLabel)) == 0;
        ogcdMask |= Pi0Candidates.Bit(ogcdLabel);
        if (ogcdForced)
            ForcedOgcd++;
        _points.Add(new Pi0DecisionPoint(_set, _parseIndex, Pi0Lane.Ogcd, row.T,
            Features(world, Pi0Lane.Ogcd), ogcdMask, ogcdLabel, ogcdForced));
    }

    private float[] Features(SimulatedCombatWorld world, Pi0Lane lane)
    {
        var buffer = new float[Pi0Features.Count];
        Pi0Features.Fill(world, lane, _durationMs, buffer);
        return buffer;
    }
}
