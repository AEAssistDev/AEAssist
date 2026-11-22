using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡场景网格的一格：一个 <c>(死亡时刻, 死亡时长, 战斗长度)</c> 采样点，外加它在同一根轴上
/// 无死亡的孪生（只去掉 <see cref="FightWindow.PlayerDead"/> 段，其余轴逐段相同）。
///
/// <para>
/// 这一格只描述"题面"，不含任何策略侧旋钮：死亡只能经 `FightSchedule` 的 `PlayerDead` 段进入
/// （<see cref="DeathScheduleFactory.BuildDeath"/>），所以它进的是场景族而不是搜索空间。
/// </para>
/// </summary>
/// <param name="Name">场景名（`eval --suite=death` 逐场打印的那一列，也是孪生名的前缀）。</param>
/// <param name="KeyPoint">
/// 这一格要覆盖的关键采样点标签（ASCII）；空 = 网格格。三个标签与 `recovery.md` 的三个点一一对应。
/// </param>
/// <param name="DeathAtMs">死亡开始时刻（模拟毫秒）。</param>
/// <param name="DeathWindowMs">死亡时长（毫秒）。</param>
/// <param name="LengthMs">这一格所在基轴的总长（毫秒）。</param>
/// <param name="ResurrectedAtMs">复活边 = `DeathAtMs + DeathWindowMs`。</param>
/// <param name="Weight">这一格的适应度权重（关键点 1.5 / 网格 1.0，与 `Death()` 现有体例同源）。</param>
/// <param name="Scenario">死亡场（带死亡段的时间轴与时长）。</param>
/// <param name="Twin">同轴无死亡孪生（损失口径的对照）。</param>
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
