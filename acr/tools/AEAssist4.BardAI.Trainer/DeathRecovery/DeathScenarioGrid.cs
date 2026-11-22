using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 死亡场景族的网格（T9）：把「死亡时刻 × 死亡时长 × 战斗长度」做成 <b>场景的轴</b>，
/// 而不是策略侧的旋钮。
///
/// <para>
/// 三条基轴只有填充窗（免疫 / 不可选中），死亡段一律由
/// <see cref="DeathScheduleFactory.BuildDeath"/> 现场造：它与重叠的填充窗做裁剪，再插一段
/// `PlayerDead`。因此死亡这件事只经 `FightSchedule` 进入推演，策略侧看不到任何新字段
/// （`BardPolicyParameters` / `SchedulePlan` 一个字不动，也不新增 `StrategyGeneKind`）。
/// </para>
/// <para>
/// 三个关键采样点（`recovery.md` 点名的三个）各自带 <see cref="KeyPointWeight"/>：
/// <list type="bullet">
/// <item><description>`window-tail`：窗口内剩 15 秒复活（团辅窗 `[5s, 25s)`，复活在 10 秒）——
/// 补交判断；</description></item>
/// <item><description>`window-before`：窗口前 10 秒复活（240 秒轴上复活在 115 秒、窗口在 125 秒）——
/// 留还是交；</description></item>
/// <item><description>`mages-landed`：贤者之歌刚落地的同一帧死亡（歌轴实测 43300ms 落地）——
/// 歌复唱网格的最坏情况。</description></item>
/// </list>
/// 其余格按死亡时长（3 / 6 / 8 / 16 / 20 秒）、战斗长度（150 / 240 秒）与其余时刻铺开。
/// </para>
/// <para>
/// 每格都带一条同轴无死亡孪生：死亡族的读数不能用绝对威力比（不同轴长度不可比），
/// 损失口径只能是 `twin.objective − cell.objective`（与 `death-recovery` 矩阵同一条）。
/// </para>
/// </summary>
internal static class DeathScenarioGrid
{
    /// <summary>短轴：与现有三条死亡轴同量级（150 秒，装得下 30 秒恢复窗）。</summary>
    internal const int ShortAxisMs = 150_000;

    /// <summary>长轴：跨两个 120 秒爆发窗（240 秒），用来量"窗口之后的恢复"。</summary>
    internal const int LongAxisMs = 240_000;

    /// <summary>关键采样点的权重：与 <see cref="EpisodeScenarios"/> 的 `WindowedWeight` 同值。</summary>
    internal const double KeyPointWeight = 1.5;

    /// <summary>网格格的权重：一条普通带轴场次（与 `Windowed` 的 1.0 同值）。</summary>
    internal const double GridWeight = 1.0;

    /// <summary>三个关键采样点的标签（报告与 JSON 共用；ASCII）。</summary>
    internal const string WindowTail = "window-tail";

    /// <summary>窗口前 10 秒复活（留还是交）。</summary>
    internal const string WindowBefore = "window-before";

    /// <summary>贤者之歌刚落地就死（歌复唱网格最坏）。</summary>
    internal const string MagesLanded = "mages-landed";

    /// <summary>网格的全部格（顺序 = `eval --suite=death` 的打印顺序，固定不变）。</summary>
    internal static IReadOnlyList<DeathScenarioCell> Cells { get; } = Build();

    /// <summary>
    /// 找一格对应的无死亡孪生场景：同一条时间轴、同一时长，只去掉死亡段，名字加 `-twin`。
    /// 不是网格里的名字（例如现有三条 `death-*` 轴）返回 null——它们没有孪生，损失口径不覆盖。
    /// </summary>
    /// <param name="scenario">死亡场场景。</param>
    internal static EpisodeScenario? TwinOf(EpisodeScenario scenario)
    {
        foreach (var cell in Cells)
        {
            if (!string.Equals(cell.Name, scenario.Name, StringComparison.Ordinal))
                continue;
            return scenario with { Name = cell.Name + "-twin", Schedule = cell.Twin };
        }

        return null;
    }

    // 一条基轴：只有填充窗，没有任何死亡段。填充窗与 `FightSchedules.DeathBurst` 同形
    // （[12s,18s) 免疫、[70s,76s) 上天），长轴再加一对（[180s,186s) 免疫、[215s,221s) 上天）。
    private static FightSchedule BaseAxis(int lengthMs) => lengthMs >= LongAxisMs
        ? new FightSchedule(
        [
            new FightSegment(12_000, 18_000, FightWindow.Invulnerable),
            new FightSegment(70_000, 76_000, FightWindow.Untargetable),
            new FightSegment(180_000, 186_000, FightWindow.Invulnerable),
            new FightSegment(215_000, 221_000, FightWindow.Untargetable),
        ], lengthMs)
        : new FightSchedule(
        [
            new FightSegment(12_000, 18_000, FightWindow.Invulnerable),
            new FightSegment(70_000, 76_000, FightWindow.Untargetable),
        ], lengthMs);

    private static DeathScenarioCell[] Build() =>
    [
        // ── 三个关键采样点（recovery.md 点名） ────────────────────────────────────
        Cell("death-kp-window-tail", WindowTail, ShortAxisMs, 2_000, 8_000, KeyPointWeight),
        Cell("death-kp-window-before", WindowBefore, LongAxisMs, 107_000, 8_000, KeyPointWeight),
        Cell("death-kp-mages-landed", MagesLanded, ShortAxisMs, 43_300, 8_000, KeyPointWeight),

        // ── 网格：其余时刻 × 时长 × 长度 ─────────────────────────────────────────
        Cell("death-g-pull", "", ShortAxisMs, 0, 6_000, GridWeight),
        Cell("death-g-short", "", ShortAxisMs, 60_000, 3_000, GridWeight),
        Cell("death-g-long", "", ShortAxisMs, 30_000, 20_000, GridWeight),
        Cell("death-g-armys-landed", "", ShortAxisMs, 85_800, 8_000, GridWeight),
        Cell("death-g-second-window-open", "", ShortAxisMs, 120_000, 8_000, GridWeight),
        Cell("death-g-second-window-before", "", ShortAxisMs, 110_000, 8_000, GridWeight),
        Cell("death-g-untargetable-edge", "", ShortAxisMs, 64_000, 8_000, GridWeight),
        Cell("death-g-long-axis-begin", "", LongAxisMs, 55_000, 16_000, GridWeight),
        Cell("death-g-long-axis-mid", "", LongAxisMs, 100_000, 8_000, GridWeight),
        Cell("death-g-long-axis-tail", "", LongAxisMs, 200_000, 8_000, GridWeight),
    ];

    private static DeathScenarioCell Cell(
        string name,
        string keyPoint,
        int lengthMs,
        long deathAtMs,
        int deathWindowMs,
        double weight)
    {
        var axis = BaseAxis(lengthMs);
        var death = DeathScheduleFactory.BuildDeath(axis, deathAtMs, deathWindowMs, targetCount: 1);
        var twin = DeathScheduleFactory.BuildBaseline(axis, targetCount: 1);
        return new DeathScenarioCell(
            name,
            keyPoint,
            deathAtMs,
            deathWindowMs,
            lengthMs,
            deathAtMs + deathWindowMs,
            weight,
            new EpisodeScenario(name, Schedule: death, DurationMs: lengthMs, FitnessWeight: weight),
            twin);
    }
}
