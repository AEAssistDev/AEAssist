namespace AEAssist4.JobPack.Bard;

// 空探针：不观察、不输出。不需要诗人段的环境用它。
public sealed class NoopProbeTracker : IJobProbeTracker
{
    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
    }
}
