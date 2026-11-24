using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 重放跑道上的库存采样器：逐帧从已经刷新好的观测面读一份只读快照，攒起来给账用。
/// 窗的边界要等整场跑完、施放序列齐了才推得出来，所以逐帧记定长小结构，跑完全部释放；纯只读，不改决策输入、调度与世界。
/// 挂上它的唯一入口是研究命令（<c>analyze inventory</c>），生产与既有读数路径上这里是 null。
/// </summary>
internal sealed class InventoryRecorder
{
    // 一场 40 万帧（10 毫秒一步 × 4000 秒）都装得下；超了只截断采样，不抛——采样只服务报告。
    private const int DefaultCapacity = 200_000;

    private readonly List<InventorySample> _samples;
    private readonly int _capacity;

    /// <summary>建一个采样器；容量满了之后静默不记（<see cref="Truncated"/> 置位）。</summary>
    public InventoryRecorder(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _samples = new List<InventorySample>(Math.Min(capacity, 4_096));
    }

    /// <summary>采到的快照（时刻升序）。</summary>
    public IReadOnlyList<InventorySample> Samples => _samples;

    /// <summary>采样是否被容量截断（true = 只有前 N 帧，不是整场）。</summary>
    public bool Truncated { get; private set; }

    /// <summary>记一帧；三个充能层数由调用方从动作面现读（多充能技能报的是层数，不是复唱剩余）。</summary>
    public void Sample(
        long atMs,
        in BardState state,
        int heartbreakCharges,
        int empyrealArrowCharges,
        int sidewinderCharges)
    {
        if (_samples.Count >= _capacity)
        {
            Truncated = true;
            return;
        }

        // 同一时刻只留第一帧（重复调用是 no-op，保险起见去重）。
        if (_samples.Count > 0 && _samples[_samples.Count - 1].AtMs == atMs)
            return;

        _samples.Add(new InventorySample(
            atMs,
            heartbreakCharges,
            empyrealArrowCharges,
            sidewinderCharges,
            state.Repertoire,
            BardMechanics.MaxRepertoireFor((int)state.Song),
            state.CodaCount,
            state.CausticRemainingMs,
            state.StormRemainingMs));
    }
}
