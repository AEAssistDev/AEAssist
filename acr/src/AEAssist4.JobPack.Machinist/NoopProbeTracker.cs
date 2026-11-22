namespace AEAssist4.JobPack.Machinist;

// 空探针：不观察、不输出。不需要机工段的环境用它。
public sealed class NoopProbeTracker : IJobProbeTracker
{
    /// <summary>什么都不做。</summary>
    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
    }
}
