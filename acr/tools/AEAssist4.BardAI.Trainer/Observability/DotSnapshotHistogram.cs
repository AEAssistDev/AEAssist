using System.Collections.Generic;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// DoT 快照倍率的直方图，按原始倍率两位小数分档：1.10 与 1.15 不并成一档，叠乘倍率（1.15×1.15=1.3225）
/// 单独成档，于是"药水窗里挂的那条"与"团辅窗里挂的那条"在读数上分得开。只有观测层在用。
/// </summary>
internal sealed class DotSnapshotHistogram
{
    /// <summary>档位键 = 倍率的百分数（115 表示 1.15），值 = 落在这档的存活毫秒。</summary>
    private readonly Dictionary<int, long> _byHundredths = new();

    /// <summary>落进直方图的总毫秒。</summary>
    public long TotalMs { get; private set; }

    /// <summary>记一帧：`dt` 是这帧 DoT 还在跳的时长，`multiplier` 是施加那刻锁住的快照倍率；`dt <= 0` 忽略。</summary>
    public void Add(long dt, double multiplier)
    {
        if (dt <= 0)
        {
            return;
        }

        var key = (int)Math.Round(multiplier * 100.0, MidpointRounding.AwayFromZero);
        _byHundredths[key] = _byHundredths.GetValueOrDefault(key) + dt;
        TotalMs += dt;
    }

    /// <summary>按倍率升序给出各档（倍率两位小数、毫秒）。</summary>
    public IReadOnlyList<DotSnapshotBucket> Buckets()
    {
        var keys = new List<int>(_byHundredths.Count);
        keys.AddRange(_byHundredths.Keys);
        keys.Sort();

        var buckets = new List<DotSnapshotBucket>(keys.Count);
        foreach (var key in keys)
        {
            buckets.Add(new DotSnapshotBucket(key / 100.0, _byHundredths[key]));
        }

        return buckets;
    }
}
