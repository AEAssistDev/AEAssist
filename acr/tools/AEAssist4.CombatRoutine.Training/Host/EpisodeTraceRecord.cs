namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 一行 JSONL 轨迹。字段与 `docs/contracts/trajectory-v1.md` 一一对应；读不到的事实写 <c>null</c>，不用 0 顶替。
/// 轨迹只描述"这一场发生了什么"，不参与决策。
/// </summary>
/// <param name="AtMs">模拟毫秒；`start` 行为 <c>null</c>。</param>
/// <param name="Split">`train` / `validation` / `sealed` / `stress`。</param>
/// <param name="Pending">`end` 行的未结算尝试数；其余为 <c>null</c>（在途 attempt 由帧侧记录，不在这里重算）。</param>
public sealed record EpisodeTraceRecord(
    string EpisodeId,
    string ProfileHash,
    string Policy,
    string Scenario,
    int Seed,
    string Split,
    long? AtMs,
    string Event,
    uint? Action,
    string? Window,
    string? Resources,
    double? Damage,
    int? Pending);
