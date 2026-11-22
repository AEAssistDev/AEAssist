using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// S7-b：死亡场景要有自己的轴。`mix*` 里死亡的位置由生成器摇出来（6~10 秒，位置不定），
// 这里把三个"死在哪一拍"钉成显式预设——第一套爆发刚开完、第一次换歌前后、第二个 120 秒爆发
// 窗口之前——`eval --suite=death` 的读数才可能跨权重比较。三条都是 150 秒并各带一段免疫/上天。
//
// 这一族不进 `Training` / `Selection` / `HeldOut`：它是独立评测面，不是训练集的替代；
// `TrainingWithDeaths` 只服务 `train --death-family` 的候选 fitness，shipped 训练族一个字不改。
public class DeathScenarioTests
{
    // 起手 plan key 的字面量：手写包删掉之后不能再引用 `BardPlans.ThreeG100`（共享源码 `BardOpeners` 里那个常量就是它）。
    private const string Opener3G100 = "opener.3g100";

    static DeathScenarioTests()
    {
        // `TrainingWithDeaths` 里含 `Training(0, 0)`，它会取 `lindwurm` 这个 boss 轴数据文件；
        // 与 `ObjectiveV3Tests` 同一条注册链（`CliOptions.Parse` 先 `LoadDirectory` 再 `Resolve`）。
        TrainingWorld.Configure(allowResearch: true);
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    public static TheoryData<string, long, long> DeathAxes => new()
    {
        { "death-burst", 30_000, 38_000 },
        { "death-song", 47_000, 55_000 },
        { "death-empty", 115_000, 123_000 },
    };

    [Theory]
    [MemberData(nameof(DeathAxes))]
    public void PresetPinsOneDeadWindowAndDeclaresItsLength(string id, long startMs, long endMs)
    {
        var schedule = FightSchedules.Resolve(id);

        // 150 秒跨两个 120 秒爆发周期；`LengthMs` 显式声明，所以 `DurationFor` 不需要特判这一族。
        Assert.Equal(150_000, schedule.LengthMs);
        Assert.Equal(150_000, FightSchedules.DurationFor(schedule));

        var death = Assert.Single(schedule.Segments, segment => (segment.Window & FightWindow.PlayerDead) != 0);
        Assert.Equal(startMs, death.StartMs);
        Assert.Equal(endMs, death.EndMs);

        // 时间轴不是"只有死亡"的平铺：两段填充窗（免疫/不可选中）+ 一段死亡窗。
        Assert.Contains(schedule.Segments,
            segment => segment.Window is FightWindow.Untargetable or FightWindow.Invulnerable);
        Assert.Equal(3, schedule.Segments.Count);
    }

    [Fact]
    public void DeathSuiteIsTheThreeLegacyAxesPlusTheT9GridOutsideEveryOtherFamily()
    {
        var death = EpisodeScenarios.Death();
        // 三条既有轴（顺序固定）在前，T9 网格接在后面：`eval --suite=death` 的旧读数下标不变。
        Assert.Equal(new[] { "death-burst", "death-song", "death-empty" },
            death.Take(3).Select(scenario => scenario.Name));
        Assert.Equal(3 + DeathScenarioGrid.Cells.Count, death.Length);
        Assert.Equal(DeathScenarioGrid.Cells.Select(cell => cell.Scenario.Name), death.Skip(3).Select(s => s.Name));
        // 与 `mix*` 同档（`WindowedWeight = 1.5`，训练器里的私有常量，这里按值钉）。
        Assert.All(death.Take(3), scenario => Assert.Equal(1.5, EpisodeScenarios.Weight(scenario)));

        var elsewhere = EpisodeScenarios.Training(0, 0).Select(scenario => scenario.Name)
            .Concat(EpisodeScenarios.Selection().Select(scenario => scenario.Name))
            .Concat(EpisodeScenarios.HeldOut.Select(scenario => scenario.Name))
            .ToHashSet(StringComparer.Ordinal);
        Assert.All(death, scenario => Assert.DoesNotContain(scenario.Name, elsewhere));
    }

    [Fact]
    public void TrainingWithDeathsIsTheShippedFamilyPlusTheDeathAxes()
    {
        var shipped = EpisodeScenarios.Training(generation: 0, seed: 0);
        var family = EpisodeScenarios.TrainingWithDeaths();

        Assert.Equal(11 + EpisodeScenarios.Death().Length, family.Length);
        // 前 11 场逐位相同（`EpisodeScenario` 是 record struct，逐字段比较，含同一份时间轴实例）。
        Assert.Equal(shipped.AsEnumerable(), family.Take(shipped.Length));
        Assert.Equal(EpisodeScenarios.Death().AsEnumerable(), family.Skip(shipped.Length));
    }

    [Fact]
    public void DeathBurstActuallyKillsThePlayerAndTheRecoveryLedgersFill()
    {
        var scenario = EpisodeScenarios.Death()[0];
        Assert.Equal("death-burst", scenario.Name);

        var result = new BardEpisodeRunner(BardPolicy.Create(), Opener3G100)
            .Run(new EpisodeOptions(DurationMs: 150_000), scenario);

        // 先证明这一场真的在打，再证明死亡边与恢复账是世界的读数，不是默认值。
        Assert.True(result.GcdSubmissions > 0);
        Assert.Equal(38_000L, result.ResurrectedAtMs);
        Assert.True(result.PostResurrectionGcds > 0, "no GCD was recorded in the 30 s recovery window");
        Assert.True(result.PostResurrectionPotency > 0d, "no potency was recorded in the 30 s recovery window");
    }
}

