using AEAssist4.JobPack;

namespace AEAssist4.Framework.MemApi;
// 职业量表 MemApi 接口：宿主侧的量谱采样面。
//
// **返回的就是契约量谱类型**，本目录不再为量谱另开一套 DTO：两边是同一批事实，各写一份的下场是
// 加字段时只改两处（`BardGaugeData` 就对不上过——它给的是 LastSong + CodaCount，契约给的是三个 Coda 槽）。
// 接口引用契约类型是先例而非例外：`IMemApiClient.CurrentJob` 返回的 `JobId` 本身就是契约类型。
//
// 21 个职业量谱的成员声明在 `AEAssist4.JobPack.IJobGaugeSource` 上：那是宿主与职业包共用的 ABI，
// 职业包靠它把 typed 量谱读成 `JobGaugePayload`。这里只额外保留宿主自身的读数（`HasPet`）。
//
// 每个属性都假定"玩家当前就是这个职业"——宿主按当前职业只取对应的那一个（分发在 `JobGaugeMapping`）。
public interface IMemApiJobGauge : IJobGaugeSource
{
    // ── 宠物 ──────────────────────────────────────────────────────────

    /// <summary>是否有宠物/召唤物</summary>
    bool HasPet { get; }
}
