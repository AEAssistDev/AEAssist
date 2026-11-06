using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 只读 KPI 采样器（A2）：每个求值帧收一条帧行 + 全部动作行，同刻去重（先到先得），时间倒退当场抛。
/// **两份定长数组在构造时一次开好，热路径零分配**；容量满了就停止记录并置 <see cref="Truncated"/>
/// （不回绕、不覆盖第 0 帧）。它只在 `EpisodeOptions.CollectKpi` 打开时被构造，且不参与任何决策。
/// </summary>
public sealed class BardKpiSampler
{
    /// <summary>默认帧容量：100ms 一帧装约 10 分钟（1500 帧 / 150 秒），留足余量。</summary>
    public const int DefaultFrameCapacity = 8_192;

    // 帧间隔超过这个值就记一次"发布器整帧跳过"（正常步长 100ms + 求值抖动）。
    private const long GapThresholdMs = 250;

    private readonly BardKpiFrame[] _frames;
    private readonly BardKpiActionSample[] _actions;
    private long _lastAtMs;
    private int _count;

    /// <summary>按帧容量预分配两份数组（动作行数 = 帧容量 × <see cref="BardActions.Count"/>）；容量小于 1 当场抛。</summary>
    public BardKpiSampler(int capacity = DefaultFrameCapacity)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "KPI frame capacity must be positive.");
        _frames = new BardKpiFrame[capacity];
        _actions = new BardKpiActionSample[capacity * BardActions.Count];
    }

    /// <summary>已记录的帧数（容量耗尽后停在容量上）。</summary>
    public int Count => _count;

    /// <summary>容量耗尽、后续帧被丢弃（帧 0 永远不会被覆盖）。</summary>
    public bool Truncated { get; private set; }

    /// <summary>相邻采样帧间隔 &gt; 250ms 的次数（发布器整帧跳过时 &gt; 0）。</summary>
    public int GapCount { get; private set; }

    /// <summary>相邻采样帧的最大间隔（毫秒）；0 = 还没有两帧。</summary>
    public long MaxGapMs { get; private set; }

    /// <summary>
    /// 收一帧。与上一帧同 `atMs` = no-op（同一帧的第二次求值）；小于上一帧 = 时间倒退，
    /// 说明这是新的一场 episode，调用方必须换一个采样器（当场抛）。
    /// </summary>
    public void Capture(long atMs, in BardKpiFrame frame, ReadOnlySpan<BardKpiActionSample> actions)
    {
        if (actions.Length != BardActions.Count)
        {
            throw new ArgumentException(
                $"Expected {BardActions.Count} action samples, got {actions.Length}.", nameof(actions));
        }

        // 行时刻就是采样键：两者不一致会让去重与报告里的时刻分叉（A3 按 `frame.AtMs` 对齐）。
        if (frame.AtMs != atMs)
        {
            throw new ArgumentException(
                $"The frame row time ({frame.AtMs}) must equal the sample key ({atMs}).", nameof(frame));
        }

        if (_count > 0)
        {
            if (atMs == _lastAtMs)
                return;
            if (atMs < _lastAtMs)
            {
                throw new ArgumentException(
                    $"KPI sample time went backwards ({atMs} < {_lastAtMs}); a new episode needs a new sampler.",
                    nameof(atMs));
            }

            var gap = atMs - _lastAtMs;
            if (gap > MaxGapMs)
                MaxGapMs = gap;
            if (gap > GapThresholdMs)
                GapCount++;
        }

        if (_count == _frames.Length)
        {
            Truncated = true;
            return;
        }

        _frames[_count] = frame;
        actions.CopyTo(_actions.AsSpan(_count * BardActions.Count, BardActions.Count));
        _lastAtMs = atMs;
        _count++;
    }

    /// <summary>把已记录的内容拷成一份定长、构建后不可变的采样集（只拷 `Count` 帧，不夹带容量尾巴）。</summary>
    public BardKpiSamples Build()
    {
        var frames = new BardKpiFrame[_count];
        Array.Copy(_frames, frames, _count);
        var actions = new BardKpiActionSample[_count * BardActions.Count];
        Array.Copy(_actions, actions, actions.Length);
        return new BardKpiSamples(frames, actions, Truncated, GapCount, MaxGapMs);
    }
}

