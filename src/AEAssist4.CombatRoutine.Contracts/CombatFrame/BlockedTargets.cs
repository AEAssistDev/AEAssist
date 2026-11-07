namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 被游戏明确拒绝过的目标：提交时视线被挡（562）。宿主记一小段时间，选择时跳过它，
/// 免得每帧重选同一个打不出去的目标。
/// </summary>
public readonly record struct BlockedTarget(
    // 被拒绝的实体 id。
    ulong ObjectId,
    // 过期时刻（与帧头同一个单调时钟）；超过它就不再拦截。
    long ExpiresAtMs);
