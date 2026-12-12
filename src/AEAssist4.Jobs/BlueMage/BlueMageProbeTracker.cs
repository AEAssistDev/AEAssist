namespace AEAssist4.Jobs.BlueMage;

/// <summary>青魔法师帧探针：青魔无游戏侧量谱分区，仅在存在量谱帧时安全跳过。</summary>
internal sealed class BlueMageProbeTracker : IJobProbeTracker
{
    public void Observe(in JobProbeContext context, IJobProbeSink sink)
    {
        // 青魔无游戏侧量谱载荷；!context.HasGauge 时保持无操作。
        if (!context.HasGauge)
            return;
    }
}
