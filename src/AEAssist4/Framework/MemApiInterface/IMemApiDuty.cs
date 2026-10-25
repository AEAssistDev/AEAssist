using Lumina.Excel.Sheets;

namespace AEAssist4.Framework.MemApi;
// 副本信息 MemApi 接口。

public interface IMemApiDuty
{
    // ── 副本状态 ──────────────────────────────────────────────────────

    /// <summary>是否在副本中 (进出都有动画锁)</summary>
    bool IsBoundByDuty();
    /// <summary>副本是否已结束</summary>
    bool IsOver();
    /// <summary>是否在 Boss 战中</summary>
    bool InBossBattle();
    /// <summary>是否在执行副本任务中</summary>
    bool InMission();

    // ── 副本信息 ──────────────────────────────────────────────────────

    /// <summary>当前副本配置信息</summary>
    ContentFinderCondition? DutyInfo();
    /// <summary>当前副本名称</summary>
    string DutyName();
    /// <summary>副本成员数量</summary>
    int DutyMembersNumber();
    /// <summary>
    /// 当前内容的等级同步等级；不在副本内或读不到配置时为 null。
    /// 注意这里读的是**同步等级本身**，不再是一个叫 IsUnrestrictedParty 的布尔——那个旧名字与实现不符
    /// （它算的是"玩家等级 &gt; 同步等级"，也就是等级同步，跟"解除限制"是两回事），而且全仓没人调用。
    /// "是否已被同步"由调用方拿玩家等级与它比较得出，见 MemApiCombatFrameSnapshotSource。
    /// </summary>
    byte? LevelSyncLevel();

    // ── 地图 / 天气 / 类型 ────────────────────────────────────────────

    /// <summary>获取当前地图 ID</summary>
    uint GetCurrentTerritoryId();
    /// <summary>获取当前天气 ID</summary>
    byte GetWeatherId();
    /// <summary>是否高难副本</summary>
    bool IsHighEndDuty();
    /// <summary>是否 PvP 区域</summary>
    bool IsPvP();
    /// <summary>是否在深层迷宫中</summary>
    bool InDeepDungeon();
}
