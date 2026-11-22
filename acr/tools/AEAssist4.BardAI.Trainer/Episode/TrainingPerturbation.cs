using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

using AEAssist4.JobPack;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练侧的世界扰动：一个种子 + 一个场景 → 一组纯值偏移，不改世界默认、不改包。
///
/// 边界（`docs/contracts/trajectory-v1.md` 的「确定性边界」）：
/// * 只有 `train --perturb=&lt;seed&gt;` 会构造它；
/// * `eval` / `eval kpi` / `run` / `trace` / `baseline` 一律拒绝这个开关（`Program.Main` 守卫，退出码 2）；
/// * 默认（<c>null</c>）时 <see cref="BardEpisodeRunner.Run"/> 一行扰动代码都不走，评估读数逐位不变。
///
/// 五项偏移按固定顺序从一个 PRNG 流里取出（复用 `BardDeterministicRandom` 的 SplitMix64，
/// 不用 `System.Random`）：DoT 跳相位 → GCD 余量 → 提交延迟 → 队友支援窗起点 → 目标寿命。
/// 种子由 `--perturb` 与场景名（ordinal FNV-1a）共同派生，所以同一场在不同 seed 下是不同偏移，
/// 同一 (seed, 场景) 在任何机器、任何运行上逐位相同。
///
/// 不应用的一项：<see cref="SubmissionDelayMs"/> 照常生成，但不进推演——
/// `BardPolicyOptions` 没有提交延迟 / decision lead 开关，调度器在 `WorldFramePump` 里按固定 100ms
/// 步长提交；要应用它只能改生产时序或改包，超出 训练扰动的边界。报告与日志把它标成 `not-applied`。
/// </summary>
/// <param name="Seed">`--perturb` 给的训练种子。</param>
/// <param name="Scenario">场景短名（种子派生的一部分，报告用）。</param>
/// <param name="DotTickPhaseMs">DoT 全局节拍相位偏移，`[-1500, +1500]` 毫秒（世界按 3 秒归一化）。</param>
/// <param name="GcdSlackMs">GCD 复唱余量，`[-100, +100]` 毫秒；应用成 `GcdRecastMs + slack`。</param>
/// <param name="SubmissionDelayMs">提交延迟偏移，`[-100, +100]` 毫秒；只生成、不应用（没有接缝）。</param>
/// <param name="PartySupportStartMs">队友支援窗起点偏移，`[-2000, +2000]` 毫秒（钳在周期内）。</param>
/// <param name="TargetLifetimeMs">目标寿命偏移，`±min(2000, 5% × 存活窗口)` 毫秒；场景没有 `despawnMs` 时为 0。</param>
public readonly record struct TrainingPerturbation(
    int Seed,
    string Scenario,
    long DotTickPhaseMs,
    long GcdSlackMs,
    long SubmissionDelayMs,
    long PartySupportStartMs,
    long TargetLifetimeMs)
{
    /// <summary>DoT 跳相位最大偏移（毫秒）。</summary>
    public const long DotTickPhaseRangeMs = 1_500;

    /// <summary>GCD 复唱最大余量（毫秒）。</summary>
    public const long GcdSlackRangeMs = 100;

    /// <summary>提交延迟最大偏移（毫秒）；只用于报告，当前没有接缝可应用。</summary>
    public const long SubmissionDelayRangeMs = 100;

    /// <summary>队友支援窗起点最大偏移（毫秒）。</summary>
    public const long PartySupportStartRangeMs = 2_000;

    /// <summary>目标寿命偏移上限（毫秒）。</summary>
    public const long TargetLifetimeRangeMs = 2_000;

    /// <summary>目标寿命偏移相对存活窗口的百分比上限（5 %）。</summary>
    public const int TargetLifetimePercent = 5;

    /// <summary>
    /// 应用后的 GCD 复唱（毫秒）：训练跑道默认 2500ms 基准 + 本场余量。
    /// 世界只在 `SetGcdDurationMs` 上接收它；不扰动时这条路径根本不走。
    /// </summary>
    public long GcdDurationMs => (long)SimulatedActionTiming.GcdRecastMs + GcdSlackMs;

    /// <summary>
    /// 由 `(seed, 场景)` 派生五项偏移。`effectiveSchedule` 是这一场真正会装进世界的时间轴
    /// （场景自带优先；为 null 时退回场景自带的），只有目标寿命的幅度依赖它：场景没有声明
    /// `despawnMs` 时那一项恒 0。前四项与时间轴无关，所以同一 seed 下它们只由场景名决定。
    /// </summary>
    /// <exception cref="ArgumentException">场景名为空（默认构造的 <see cref="EpisodeScenario"/>）。</exception>
    public static TrainingPerturbation For(int seed, EpisodeScenario scenario, FightSchedule? effectiveSchedule = null)
    {
        if (string.IsNullOrEmpty(scenario.Name))
            throw new ArgumentException("A perturbation needs a named scenario.", nameof(scenario));

        var lifetimeBound = TargetLifetimeBoundMs(effectiveSchedule ?? scenario.Schedule);
        // 复用参考侧 KPI 的确定性流：SplitMix64，内部状态 64 位、无 `Random`、无墙钟。
        var random = new BardDeterministicRandom(SeedFor(seed, scenario.Name));
        return new TrainingPerturbation(
            Seed: seed,
            Scenario: scenario.Name,
            DotTickPhaseMs: NextOffset(random, DotTickPhaseRangeMs),
            GcdSlackMs: NextOffset(random, GcdSlackRangeMs),
            SubmissionDelayMs: NextOffset(random, SubmissionDelayRangeMs),
            PartySupportStartMs: NextOffset(random, PartySupportStartRangeMs),
            TargetLifetimeMs: NextOffset(random, lifetimeBound));
    }

    /// <summary>
    /// 目标寿命的偏移幅度：`min(2000, 5 % × 最大存活窗口)`。没有目标、或目标没有 `despawnMs`
    /// （打到战斗结束）时是 0——那不是"可以随便改"的寿命，改它就等于改战斗长度。
    /// </summary>
    private static long TargetLifetimeBoundMs(FightSchedule? schedule)
    {
        if (schedule is null)
            return 0;

        var longest = 0L;
        foreach (var target in schedule.Timeline.Targets)
        {
            if (target.DespawnMs is not { } despawn)
                continue;
            var lifetime = despawn - target.SpawnMs;
            if (lifetime > longest)
                longest = lifetime;
        }

        if (longest <= 0)
            return 0;
        return Math.Min(TargetLifetimeRangeMs, longest * TargetLifetimePercent / 100);
    }

    // 均匀落在 [-magnitude, +magnitude] 的整数偏移。取模的偏差在 2 000 量级下不影响结论。
    private static long NextOffset(BardDeterministicRandom random, long magnitude)
    {
        if (magnitude <= 0)
            return 0;
        var span = (ulong)((magnitude * 2) + 1);
        return (long)(random.NextUInt64() % span) - magnitude;
    }

    // 场景名的 ordinal FNV-1a 64：与 `string.GetHashCode` 无关（后者进程间会变），也不用文化。
    private static ulong SeedFor(int seed, string scenario)
    {
        var hash = 14_695_981_039_346_656_037UL;
        hash ^= (uint)seed;
        hash *= 1_099_511_628_211UL;
        foreach (var character in scenario)
        {
            hash ^= character;
            hash *= 1_099_511_628_211UL;
        }

        return hash;
    }

    /// <summary>
    /// 把目标寿命偏移落到时间轴上：只改带 `despawnMs` 的目标的消失时刻，`SpawnMs`、可选中区间、
    /// 全局窗口与总长一律不动。没有可改的目标时返回同一个实例（调用方据此保持默认路径逐位不变）。
    /// </summary>
    public FightSchedule ApplyTargetLifetime(FightSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (TargetLifetimeMs == 0 || schedule.Timeline.Targets.Count == 0)
            return schedule;

        var timeline = schedule.Timeline;
        var targets = new TimelineTarget[timeline.Targets.Count];
        var changed = false;
        for (var index = 0; index < targets.Length; index++)
        {
            var target = timeline.Targets[index];
            if (target.DespawnMs is not { } despawn)
            {
                targets[index] = target;
                continue;
            }

            // 至少留 1ms 存活：偏移比窗口还长时钳住，而不是构造一个非法的 (despawn <= spawn)。
            var shifted = Math.Max(target.SpawnMs + 1, despawn + TargetLifetimeMs);
            if (shifted == despawn)
            {
                targets[index] = target;
                continue;
            }

            targets[index] = new TimelineTarget(
                target.Id, target.DataId, target.Role, target.SpawnMs, shifted, target.Targetable,
                target.BnpcNameId, target.Name);
            changed = true;
        }

        if (!changed)
            return schedule;

        return schedule.WithTimeline(new TimelineSchedule(
            timeline.LengthMs, timeline.Segments, timeline.DotBlacklist, targets, timeline.BurstWindows));
    }

    /// <summary>
    /// 把队友支援窗起点偏移落到队伍抽象上：只改 `SupportStartMs`（队友给玩家的 +15 % 窗口），
    /// 队友自己的爆发窗 `BurstStartMs` 与其余字段不动。起点钳在 `[0, CycleMs - SupportDurationMs]`。
    /// 无偏移时返回同一个值。
    /// </summary>
    public SimulatedPartySpec ApplyPartyWindow(SimulatedPartySpec spec) =>
        PartySupportStartMs == 0 ? spec : ApplySupportShift(spec, PartySupportStartMs);

    /// <summary>
    /// 支援窗起点平移的唯一实现（`ApplyPartyWindow` 与场景相位 `EpisodeScenario.PartySupportStartShiftMs`
    /// 共用）。只改 `SupportStartMs`，钳在 `[0, CycleMs - SupportDurationMs]`；平移为 0 时返回同一个值。
    ///
    /// 两份来源（场景钉的相位 + 训练扰动的偏移）在调用点先<b>取和</b>再进这里，所以钳位只发生一次，
    /// 不会出现"先钳一次、再加一次又钳一次"的两次饱和。
    /// </summary>
    public static SimulatedPartySpec ApplySupportShift(SimulatedPartySpec spec, long shiftMs)
    {
        if (shiftMs == 0)
            return spec;

        var latest = Math.Max(0, spec.CycleMs - spec.SupportDurationMs);
        var start = Math.Clamp(spec.SupportStartMs + shiftMs, 0, latest);
        return start == spec.SupportStartMs ? spec : spec with { SupportStartMs = start };
    }

    /// <summary>一行不变文化摘要（训练日志与报告用）；提交延迟明确标成 `not-applied`。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"seed={Seed} scenario={Scenario} dotPhase={DotTickPhaseMs:+0;-0;0}ms gcd={GcdSlackMs:+0;-0;0}ms "
        + $"partyStart={PartySupportStartMs:+0;-0;0}ms targetLife={TargetLifetimeMs:+0;-0;0}ms "
        + $"submission={SubmissionDelayMs:+0;-0;0}ms(not-applied)");
}
