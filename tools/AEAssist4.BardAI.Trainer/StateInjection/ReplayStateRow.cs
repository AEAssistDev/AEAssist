namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0-④ 状态注入验证：一条已映射施法行提交前，世界中与策略决策相关的只读读数（逐行）。
/// 只用于"同前缀两次运行是否逐位一致"的比对，不参与任何判定。
/// </summary>
public readonly record struct ReplayStateRow(
    // 行的记录时刻（parse 的 T）与世界时刻（虚拟时钟）。
    long RowT,
    long WorldMs,
    // 行的动作 id。
    uint ActionId,
    // 活动歌（`BardSong` 的整数值）、诗心、灵魂之声。
    int ActiveSong,
    int Repertoire,
    int SoulVoice,
    // 直伤 + DoT 的累计伤害与事件数、队伍伤害。
    long TotalDamageDealt,
    int DamageEvents,
    double PartyDamage,
    // 状态时间轴的累计条数、排队发的累计条数、团辅支援窗是否开着。
    int StatusTimelineCount,
    int QueuedFiresCount,
    bool PartySupportActive);
