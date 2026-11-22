namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// 一行 JSONL 轨迹。字段与 `docs/contracts/trajectory-v1.md` 一一对应；读不到的事实写 `null`，
/// 不用 0 顶替。轨迹只描述"这一场发生了什么"，不参与决策。
/// </summary>
/// <param name="EpisodeId">`split:seed`，跨文件唯一。</param>
/// <param name="ProfileHash">机制 profile 的动作表哈希（这一场按哪张表跑的）。</param>
/// <param name="Policy">决策来源：`ai` / `handwritten`。</param>
/// <param name="Scenario">场景短名（`seed10001`）。</param>
/// <param name="Seed">确定性场景变体 id。</param>
/// <param name="Split">`train` / `validation` / `sealed` / `stress`。</param>
/// <param name="AtMs">模拟毫秒；`start` 行为 null。</param>
/// <param name="Event">`start` / `action` / `end`。</param>
/// <param name="Action">动作 id（`action` 行）；其余为 null。</param>
/// <param name="Window">`gcd` / `ogcd`（`action` 行）；其余为 null。</param>
/// <param name="Resources">`end` 行的摘要（GCD/oGCD 发数）；其余为 null。</param>
/// <param name="Damage">`end` 行的期望伤害；其余为 null。</param>
/// <param name="Pending">`end` 行的未结算尝试数；其余为 null（在途 attempt 由帧侧记录，不在这里重算）。</param>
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
