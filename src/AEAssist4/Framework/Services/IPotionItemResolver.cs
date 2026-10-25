using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;

namespace AEAssist4.Framework.Services;

// 爆发药解析服务接口：把"作者要吃爆发药"翻译成"具体吃哪件物品"。
public interface IPotionItemResolver
{
    /// <summary>玩家职业的主属性；副职业（能工巧匠/大地使者）等不适用爆发药的职业返回 null。</summary>
    PotionStat? StatForJob(JobId? job);

    /// <summary>该职业当前应当使用的爆发药物品 id。
    /// 职业无对应属性、或用户还没在设置里为这个属性选过药时返回 null——
    /// 调用方按"这次不吃药"处理，不会退化成某个写死的默认物品。</summary>
    uint? ResolveForJob(JobId? job);
}
