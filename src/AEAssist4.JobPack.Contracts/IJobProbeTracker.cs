using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

// 每帧量谱探针跟踪器：观察本帧的载荷，并把诊断行写进宿主给的 sink。
public interface IJobProbeTracker
{
    /// <summary>观察一次当前帧；实现不得保存 context 或跨帧缓存。</summary>
    void Observe(in JobProbeContext context, IJobProbeSink sink);
}

// 探针输出的落点：按 channel 分行追加。
public interface IJobProbeSink
{
    /// <summary>追加一行诊断。</summary>
    void Append(string channel, string line);
}

// 一次探针观察的输入：时间、量谱载荷与"这一帧到底有没有读到量谱"。
public sealed class JobProbeContext
{
    /// <summary>采样时刻（毫秒，单调时钟）。</summary>
    public long NowMs { get; init; }

    /// <summary>本帧量谱载荷；<see cref="HasGauge"/> 为 false 时内容是空载荷。</summary>
    public JobGaugePayload Gauge { get; init; }

    /// <summary>本帧是否真的读到了量谱分区。</summary>
    public bool HasGauge { get; init; }
}
