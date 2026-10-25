using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

/// <summary>
/// 世界里的一个时间轴目标在某一时刻的视图：稳定身份、运行期 object id、存活/可选中与血量。
///
/// 它不是第二份状态：目标的生命周期、可选中与血量都由 <see cref="SimulatedCombatWorld"/> 的实体表
/// 与 <see cref="TimelineTarget"/> 推出，这个记录只是给训练器、测试与诊断读的一份投影。
/// </summary>
/// <param name="Id">时间轴上的稳定 id（人读/日志用）。</param>
/// <param name="DataId">游戏 DataId；与实体表绑定用的键。</param>
/// <param name="Role">焦点或 AoE。</param>
/// <param name="ObjectId">运行期 object id；未出现时为 0。</param>
/// <param name="SpawnMs">预计出现时刻（战斗毫秒）。</param>
/// <param name="DespawnMs">预计死亡时刻；null = 打到战斗结束。</param>
/// <param name="IsPresent">此刻是否在实体表里。</param>
/// <param name="IsTargetable">此刻是否可被选中（已叠加全局不可选中窗）。</param>
/// <param name="IsDead">是否已死亡；死亡后不会再出现。</param>
/// <param name="CurrentHp">当前 HP；不在场或实体没声明血量时为 null。</param>
/// <param name="MaxHp">最大 HP；不在场或实体没声明血量时为 null。</param>
public readonly record struct WorldTimelineTarget(
    string Id,
    uint DataId,
    TimelineTargetRole Role,
    ulong ObjectId,
    long SpawnMs,
    long? DespawnMs,
    bool IsPresent,
    bool IsTargetable,
    bool IsDead,
    uint? CurrentHp,
    uint? MaxHp)
{
    /// <summary>在场且未死亡。可选中是另一条事实（<see cref="IsTargetable"/>）。</summary>
    public bool IsAlive => IsPresent && !IsDead;
}
