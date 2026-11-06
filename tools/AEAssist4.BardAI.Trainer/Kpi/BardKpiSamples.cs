using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一场 episode 的 KPI 采样集：帧行 + 每个帧的全部动作行。**构建后不可变**——采样器在
/// <see cref="BardKpiSampler.Build"/> 里传入两份定长副本，之后只读；取行不分配、不走 LINQ。
/// </summary>
public sealed class BardKpiSamples
{
    private readonly BardKpiFrame[] _frames;
    private readonly BardKpiActionSample[] _actions;

    internal BardKpiSamples(
        BardKpiFrame[] frames,
        BardKpiActionSample[] actions,
        bool truncated,
        int gapCount = 0,
        long maxGapMs = 0)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(actions);
        if (actions.Length != frames.Length * BardActions.Count)
            throw new ArgumentException(
                $"Expected {BardActions.Count} action rows per frame, got {actions.Length} rows for {frames.Length} frames.",
                nameof(actions));
        _frames = frames;
        _actions = actions;
        Truncated = truncated;
        GapCount = gapCount;
        MaxGapMs = maxGapMs;
    }

    /// <summary>采样帧（按采样时刻升序；同一时刻只有第一条）。</summary>
    public IReadOnlyList<BardKpiFrame> Frames => _frames;

    /// <summary>每个采样帧的动作行数（= <see cref="BardActions.Count"/>，下标就是 <see cref="BardAction"/>）。</summary>
    public int ActionCount => BardActions.Count;

    /// <summary>采样在容量耗尽时被截断：true = <see cref="Frames"/> 只有前 N 帧，不是整场。</summary>
    public bool Truncated { get; }

    /// <summary>相邻采样帧间隔 &gt; 250ms 的次数（发布器整帧跳过时 &gt; 0）。</summary>
    public int GapCount { get; }

    /// <summary>相邻采样帧的最大间隔（毫秒）；0 = 没有两帧。</summary>
    public long MaxGapMs { get; }

    /// <summary>取某一帧某一动作的采样行；帧下标越界当场抛。</summary>
    public BardKpiActionSample ActionSample(int frameIndex, BardAction action)
    {
        if ((uint)frameIndex >= (uint)_frames.Length)
            throw new ArgumentOutOfRangeException(nameof(frameIndex), frameIndex, "KPI frame index is out of range.");
        return _actions[(frameIndex * BardActions.Count) + (int)action];
    }

    /// <summary>取某一帧的全部动作采样（顺序 = <see cref="BardAction"/>）；不分配，返回内部数组的切片。</summary>
    public ReadOnlySpan<BardKpiActionSample> ActionsAt(int frameIndex)
    {
        if ((uint)frameIndex >= (uint)_frames.Length)
            throw new ArgumentOutOfRangeException(nameof(frameIndex), frameIndex, "KPI frame index is out of range.");
        return _actions.AsSpan(frameIndex * BardActions.Count, BardActions.Count);
    }

    /// <summary>一行摘要（报告 / 日志用）：`frames=N truncated=false actions=28`。</summary>
    public string Describe() =>
        $"frames={_frames.Length} truncated={(Truncated ? "true" : "false")} actions={BardActions.Count}";
}

