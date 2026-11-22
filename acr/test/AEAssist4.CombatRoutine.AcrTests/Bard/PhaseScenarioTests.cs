using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

// phase 压力场景族：八场覆盖 GCD 2415/2500 × 团辅窗 ±2 秒 × DoT 相位 ±1 秒。
// 这里只钉"族本身长什么样"与"三根轴确实接到世界"，不测读数好不好——那是读数侧的事。
public sealed class PhaseScenarioTests
{
    // `Phase()` 里两场吃 lindwurm 轴，boss 轴要先从 `Schedules/` 目录装进 `FightSchedules`。
    // 走一次 CLI 解析是仓里现成的注册姿势（与 `ObjectiveV3Tests` 同一条）。
    static PhaseScenarioTests()
    {
        CliOptions.Parse(["trace", "--schedule=lindwurm"]);
    }

    [Fact]
    public void Signature_FoldsAllThreeAxisFields()
    {
        var baseline = new EpisodeScenario("phase");
        var free = new EpisodeScenario("phase", GcdDurationMs: 2_500);
        var fast = new EpisodeScenario("phase", GcdDurationMs: 2_415);
        var partyEarly = new EpisodeScenario("phase", PartySupportStartShiftMs: -2_000);
        var partyLate = new EpisodeScenario("phase", PartySupportStartShiftMs: 2_000);
        var dotEarly = new EpisodeScenario("phase", DotTickPhaseMs: -1_000);
        var dotLate = new EpisodeScenario("phase", DotTickPhaseMs: 1_000);

        Assert.NotEqual(baseline.Signature(), free.Signature());
        Assert.NotEqual(free.Signature(), fast.Signature());
        Assert.NotEqual(baseline.Signature(), partyEarly.Signature());
        Assert.NotEqual(partyEarly.Signature(), partyLate.Signature());
        Assert.NotEqual(baseline.Signature(), dotEarly.Signature());
        Assert.NotEqual(dotEarly.Signature(), dotLate.Signature());
    }

    [Fact]
    public void PhaseSceneGcdOverride_Shows2415InIntervals()
    {
        var policy = BardPolicy.Create();
        var scene = new EpisodeScenario("phase-gcd", GcdDurationMs: 2_415, DurationMs: 30_000);
        var result = new BardEpisodeRunner(policy).Run(new EpisodeOptions(DurationMs: 30_000, StepMs: 1), scene);

        Assert.Equal(2_415, result.MinGcdIntervalMs);
        Assert.True(result.GcdSubmissions > 4, $"gcd submissions = {result.GcdSubmissions}");

        // 上限不是 2 415：药水那 1.5 秒的动画锁会盖过一次 GCD 边界（网格 2 415、那一发 2 700）。
        // 这是"药水落在双团辅之后"的副作用，与覆盖有没有生效无关——真没生效时最紧的间隔会退回 2 500。
        Assert.True(
            result.MaxGcdIntervalMs <= 2_700,
            $"max gcd interval = {result.MaxGcdIntervalMs}");
    }

    [Fact]
    public void PartyShift_MovesTheWeightedObjectiveButNotTheRawPotency()
    {
        // 团辅窗平移现在进目标函数：目标读加权威力（`EpisodeResult.ObjectiveValue =
        // WeightedPotency / ActiveMs × 120_000`），支援窗的 +15% 乘在"这一发落不落进窗口"上，
        // 所以窗口挪 7 秒会改哪些伤害事件吃增伤，加权威力与 objective 都跟着动。
        // 原始威力（ACT 口径）不受影响——它本来就不含增伤，这条同时钉住"没有第二套判据"。
        // 策略侧的 `BardObservation.PartyBuffPhase` 仍只按 elapsedMs 与常量周期算，不认识被挪过的
        // 队友窗口。两场各用**独立的** policy 实例，免得把"同一个实例跑两次"的偶然差异
        // 当成轴的效果。
        var options = new EpisodeOptions(DurationMs: 30_000, StepMs: 1);
        var plain = new BardEpisodeRunner(BardPolicy.Create()).Run(
            options,
            new EpisodeScenario("phase-party", DurationMs: 30_000));
        var shifted = new BardEpisodeRunner(BardPolicy.Create()).Run(
            options,
            new EpisodeScenario("phase-party", DurationMs: 30_000, PartySupportStartShiftMs: 7_000));

        Assert.NotEqual(plain.ExpectedDamage, shifted.ExpectedDamage);
        Assert.NotEqual(plain.DamageDealt, shifted.DamageDealt);
        Assert.Equal(plain.TotalPotency, shifted.TotalPotency);
        Assert.NotEqual(plain.WeightedPotency, shifted.WeightedPotency);
        Assert.NotEqual(plain.ObjectiveValue, shifted.ObjectiveValue);
    }
}
