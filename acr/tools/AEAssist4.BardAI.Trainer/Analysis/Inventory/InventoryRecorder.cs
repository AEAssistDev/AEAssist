using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 重放跑道上的库存采样器：逐帧从<b>已经刷新好的</b>观测面读一份只读快照，攒起来给账用。
///
/// <para>
/// <b>为什么逐帧</b>：窗的边界要等整场跑完、施放序列齐了才推得出来（窗尾 = 最晚一件团辅的到期时刻），
/// 所以"只在窗头那几帧采"在时间上不可能——跑到那一帧时还不知道它就是窗头。这里改成逐帧记一份
/// 定长小结构（9 个数值，几十字节），跑完全部释放；一场 40 万帧上限 200000 帧，约 8 MB。
/// </para>
/// <para>
/// <b>纯只读</b>：只读 <see cref="BardObservation.State"/> 与动作面的充能层数，
/// 不写任何决策输入、不改变调度、不改变世界。<see cref="BardObservation.View"/> 读的是本帧
/// 已经算好的缓存，重复读是 no-op。挂上它的唯一入口是研究命令
///（<c>analyze inventory</c>），生产与既有读数路径上这里是 null。
/// </para>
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

    /// <summary>
    /// 记一帧。<paramref name="state"/> 必须是这一帧已经刷新过的观测状态；
    /// 三个充能层数由调用方从动作面现读（多充能技能报的是层数，不是复唱剩余）。
    /// </summary>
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

        // 同一时刻只留第一帧（两条车道共用一次投影，重复调用是 no-op，但保险起见去重）。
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
