namespace AEAssist4.ImGuiEx.Effects;

/// <summary>
/// 开关翻转追踪表：按控件 ID 记住上一帧看到的开关值与最近一次翻转的时刻，供翻转动效读取。
/// 固定容量、零堆分配；只在连续两帧都画出来的控件上认定"翻转"，隐藏期间的变化不补放动效。
/// </summary>
public sealed class ToggleFxTracker
{
    /// <summary>表示"从未翻转过"的时刻哨兵值。</summary>
    public const double NeverChanged = double.NegativeInfinity;

    private readonly Entry[] _entries;

    /// <summary>创建追踪表；<paramref name="capacity"/> 为同时追踪的控件上限，满了之后淘汰最久没画的那一项。</summary>
    public ToggleFxTracker(int capacity = 64)
    {
        _entries = new Entry[Math.Max(1, capacity)];
    }

    /// <summary>
    /// 记录本帧看到的开关值，返回最近一次翻转的时刻（秒）；从未翻转返回 <see cref="NeverChanged"/>。
    /// </summary>
    /// <param name="id">控件 ID（同一窗口内稳定）。</param>
    /// <param name="isOn">本帧的开关值。</param>
    /// <param name="nowSeconds">本帧时刻（秒）。</param>
    /// <param name="frame">本帧帧号（单调递增）。</param>
    public double Observe(uint id, bool isOn, double nowSeconds, int frame)
    {
        var free = -1;
        var oldest = 0;
        for (var i = 0; i < _entries.Length; i++)
        {
            ref var entry = ref _entries[i];
            if (!entry.Used)
            {
                if (free < 0)
                    free = i;
                continue;
            }

            if (entry.Id == id)
            {
                if (entry.IsOn != isOn)
                {
                    // 上一帧没画（窗口被藏起来过）就不算翻转：重新露面时不该补放一次动效。
                    entry.ChangedAt = frame - entry.LastSeenFrame <= 1 ? nowSeconds : NeverChanged;
                    entry.IsOn = isOn;
                }

                entry.LastSeenFrame = frame;
                return entry.ChangedAt;
            }

            if (entry.LastSeenFrame < _entries[oldest].LastSeenFrame || !_entries[oldest].Used)
                oldest = i;
        }

        ref var slot = ref _entries[free >= 0 ? free : oldest];
        slot.Used = true;
        slot.Id = id;
        slot.IsOn = isOn;
        slot.ChangedAt = NeverChanged;
        slot.LastSeenFrame = frame;
        return NeverChanged;
    }

    private struct Entry
    {
        public bool Used;
        public uint Id;
        public bool IsOn;
        public double ChangedAt;
        public int LastSeenFrame;
    }
}
