namespace AEAssist4.JobPack.Machinist;

// 空探针：不观察、不输出。过渡期客户端桩用它，真正的探针跟踪器在 P2 里实现。
public sealed class NoopProbeTracker : IJobProbeTracker
{
    /// <summary>什么都不做。</summary>
    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
    }
}
