using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡场景网格的一格：一个 <c>(死亡时刻, 死亡时长, 战斗长度)</c> 采样点，外加它在同一根轴上
/// 无死亡的孪生（只去掉 <see cref="FightWindow.PlayerDead"/> 段，其余轴逐段相同）。
///
/// 死亡只能经 `FightSchedule` 的 `PlayerDead` 段进入（见 <see cref="DeathScheduleFactory.BuildDeath"/>），
/// 所以它进的是场景族而不是搜索空间。
/// </summary>
/// <param name="KeyPoint">
/// 这一格要覆盖的关键采样点标签（ASCII）；空 = 网格格。三个标签与 `recovery.md` 的三个点一一对应。
/// </param>
/// <param name="ResurrectedAtMs">复活边 = `DeathAtMs + DeathWindowMs`。</param>
/// <param name="Weight">这一格的适应度权重（关键点 1.5 / 网格 1.0，与 `Death()` 现有体例同源）。</param>
internal sealed record DeathScenarioCell(
    string Name,
    string KeyPoint,
    long DeathAtMs,
    int DeathWindowMs,
    int LengthMs,
    long ResurrectedAtMs,
    double Weight,
    EpisodeScenario Scenario,
    FightSchedule Twin);
