using AEAssist4.Jobs;

namespace AEAssist4.Framework.MemApi;
// 职业量表 MemApi 接口：继承职业定义共用的 IJobGaugeSource（直接返回契约量谱类型），
// 并补充宿主侧 HasPet 查询；每个属性假定玩家当前处于对应职业。
public interface IMemApiJobGauge : IJobGaugeSource
{
    // ── 宠物 ──────────────────────────────────────────────────────────

    /// <summary>是否有宠物/召唤物</summary>
    bool HasPet { get; }
}
