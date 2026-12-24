using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;

namespace AEAssist4.Framework.MemApi;

// 当前职业量谱载荷构造器（纯函数，便于用假 IMemApiJobGauge 覆盖全部职业分支）。
// 职业定义随宿主发布，按 `JobCatalog` 查表；基础职业按对应特职读取真实客户端量谱，
// 没有定义或该职业本就没有量谱分区（能工采集匠、青魔法师）时返回 false（不影响帧发布）。
internal static class JobGaugeMapping
{
    // 载荷结构版本。加职业槽位不改已有槽位的结构语义，所以它固定为 1（理由见 JobGaugePayload 的说明）。
    public const int PayloadSchemaVersion = 1;

    /// <summary>按当前职业读那唯一一份量谱并装成载荷；该职业没有量谱分区或读取失败时返回 false。</summary>
    public static bool TryBuild(JobId job, IMemApiJobGauge source, out JobGaugePayload payload)
    {
        payload = default;
        if (source is null) return false;

        try
        {
            var gaugeJob = JobBaseClassFacts.Resolve(job);
            return JobCatalog.For(gaugeJob) is { } definition && definition.Client.TryReadGauge(source, out payload);
        }
        catch
        {
            // 来源抛错（量谱类型在当前客户端不存在、职业刚切换导致缓存里那个对象还没建起来）时，
            // 这一帧就是"没有量谱"。异常不能往上抛：发布器遇到异常是整帧跳过，那会把别的分区一起丢掉。
            payload = default;
            return false;
        }
    }
}
