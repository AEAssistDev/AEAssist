using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>训练与评测用的固定场景集合，以及它们在适应度里的权重。</summary>
public static class EpisodeScenarios
{
    // 训练里"禁用若干技能"场景的抽样池：只放可用替代品存在的技能。
    // 不放爆发射击（保底填充，禁掉会让 GCD lane 空掉）、不放歌（禁歌等于换一套循环）。
    private static readonly string[] BanPool =
    [
        "apex-arrow", "blast-arrow", "resonant-arrow", "radiant-encore",
        "empyreal-arrow", "heartbreak-shot", "sidewinder", "pitch-perfect",
        "barrage", "raging-strikes", "battle-voice", "radiant-finale", "iron-jaws",
    ];

    // 权重：正常循环 2 份、受限场景各 1 份、带窗口场次 1.5 份；受限场景是"别崩"的保证。
    private const double FreeWeight = 2.0;
    private const double RestrictedWeight = 1.0;
    private const double WindowedWeight = 1.5;
    private const double HeldOutWeight = 1.0;

    // 参考集三场等权：只影响 eval --suite=reference 的聚合分，不进 fitness、不进跨代尺子。
    private const double ReferenceWeight = 1.0;

    /// <summary>运气剖面的档数（pessimistic / typical / optimistic）：训练每代轮换，报告按这三档给极差。</summary>
    public const int LuckProfileCount = 3;

    /// <summary>正常、关爆发、关 DoT、禁用两个技能——评测与 <c>--ai-run</c> 用这一组。</summary>
    public static readonly IReadOnlyList<EpisodeScenario> Standard =
    [
        EpisodeScenario.Free,
        new("burst-locked", BurstBlocked: true),
        new("dot-locked", DotBlocked: true),
        new("banned", BannedActions: Mask("empyreal-arrow", "barrage")),
    ];

    /// <summary>
    /// 固定选择集：跨代比较"哪一代最好"只在它上面评（<c>docs/contracts/objective-v4.md</c>）。
    /// 每代完全一样；轮换禁用名单与 <c>mix1..mix4</c>、lindwurm 截短变体只服务候选 fitness，<see cref="HeldOut"/> 永不参与选优。
    /// 必须是方法：<c>Windowed</c> 里的 <c>BossAxis</c> 要求宿主先 <c>FightSchedules.LoadDirectory</c>，静态字段会在类初始化时当场抛。
    /// </summary>
    public static EpisodeScenario[] Selection() =>
    [
        EpisodeScenario.Free,
        new("burst-locked", BurstBlocked: true),
        new("dot-locked", DotBlocked: true),
        new("banned", BannedActions: Mask("empyreal-arrow", "barrage")),
        Windowed("lindwurm", BossAxis("lindwurm"), 1.00, WindowedWeight),
    ];

    /// <summary>
    /// 相位压力族（<c>--suite=phase</c>）：同一套策略在三根相位轴（GCD 基准 2415/2500、团辅窗 ±2 秒、DoT 相位 ±1 秒）上的读数。
    /// 只测不选优：权重一律 1.0，不进 <see cref="Selection"/> / <see cref="Training"/> / <see cref="HeldOut"/> / <see cref="Death"/>。
    /// 必须写成方法：<c>BossAxis</c> 要求宿主先 <c>FightSchedules.LoadDirectory</c>（与 <see cref="Selection"/> 同一条理由）。
    /// </summary>
    public static EpisodeScenario[] Phase() =>
    [
        PhaseFree("phase-2500", gcdDurationMs: 2_500),
        PhaseFree("phase-2415", gcdDurationMs: 2_415),
        PhaseFree("phase-2415-party--2000", gcdDurationMs: 2_415, partySupportStartShiftMs: -2_000),
        PhaseFree("phase-2415-party+2000", gcdDurationMs: 2_415, partySupportStartShiftMs: 2_000),
        PhaseFree("phase-2415-dot-1000", gcdDurationMs: 2_415, dotTickPhaseMs: -1_000),
        PhaseFree("phase-2415-dot+1000", gcdDurationMs: 2_415, dotTickPhaseMs: 1_000),
        Windowed("phase-lindwurm-2415", BossAxis("lindwurm"), 1.00, PhaseWeight) with { GcdDurationMs = 2_415 },
        Windowed("phase-lindwurm-2415-party+2000", BossAxis("lindwurm"), 1.00, PhaseWeight)
            with { GcdDurationMs = 2_415, PartySupportStartShiftMs = 2_000 },
    ];

    // 相位族一律 1.0：不改变既有族任何一场的份额，aggregate 退化成八场算术平均。
    private const double PhaseWeight = 1.0;

    // 相位族的木桩场次：与 EpisodeScenario.Free 同一个 150 秒，只把相位轴钉成给定值。
    private static EpisodeScenario PhaseFree(
        string name, long gcdDurationMs, long partySupportStartShiftMs = 0, long dotTickPhaseMs = 0) =>
        new(name,
            DurationMs: 150_000,
            FitnessWeight: PhaseWeight,
            GcdDurationMs: gcdDurationMs,
            PartySupportStartShiftMs: partySupportStartShiftMs,
            DotTickPhaseMs: dotTickPhaseMs);

    /// <summary>
    /// 参考集套件（<c>--suite=reference</c>）：三条实战标定轴各一场，场景名与 <c>config/thresholds-*.json</c> 的
    /// <c>fights[].fight</c> 逐字相同。只服务只读 KPI 门，不进选优；三份轴来自 <c>Schedules/*.json</c>，所以必须是方法。
    /// </summary>
    public static EpisodeScenario[] Reference()
    {
        var scenarios = new EpisodeScenario[ReferenceFightNames.Count];
        for (var index = 0; index < ReferenceFightNames.Count; index++)
        {
            var fight = ReferenceFightNames[index];
            scenarios[index] = Windowed(fight, BossAxis(fight), 1.00, ReferenceWeight);
        }

        return scenarios;
    }

    /// <summary>参考集副本名（顺序 = 报告顺序），与 <c>BardThresholdsCalculator.DefaultFightMap</c> 的三个值同源。</summary>
    public static readonly IReadOnlyList<string> ReferenceFightNames = ["lindwurm", "m1s", "m2s"];

    /// <summary>
    /// 显式 <c>--schedule</c>（非 free）时的场景改写：没自带时间轴的场景放开钉死的时长（<c>DurationMs → null</c>，
    /// 由 <c>BardEpisodeRunner.Run</c> 回落到 episode 时长）。自带时间轴的场景不动，它们的时长是场景数据的一部分。
    /// </summary>
    public static IReadOnlyList<EpisodeScenario> RespectScheduleDuration(IReadOnlyList<EpisodeScenario> scenarios)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        return [.. scenarios.Select(scenario =>
            scenario.Schedule is null && scenario.DurationMs is not null
                ? scenario with { DurationMs = null }
                : scenario)];
    }

    /// <summary>
    /// 留出场次（<c>mix5..mix8</c>）：只用于评测，不参与训练——训练集里没出现过的时间轴才是"泛化"的读数。
    /// </summary>
    public static readonly IReadOnlyList<EpisodeScenario> HeldOut =
    [
        Windowed("mix5", FightSchedules.Mix5, 0.90, HeldOutWeight),
        Windowed("mix6", FightSchedules.Mix6, 1.00, HeldOutWeight),
        Windowed("mix7", FightSchedules.Mix7, 0.95, HeldOutWeight),
        Windowed("mix8", FightSchedules.Mix8, 0.85, HeldOutWeight),
    ];

    /// <summary>
    /// 训练一用的场景：木桩上的四个控制局面 + 四份带窗口的十分钟场次（<c>mix1..mix4</c>）+ 已复核的真实轴 <c>lindwurm</c> 的三个截短变体。
    /// <c>killScale</c> 截短模拟"kill time 未知"：时间轴说 10 分钟，Boss 也可能提前倒。
    /// boss 轴是数据文件，宿主必须先 <c>FightSchedules.LoadDirectory</c>（训练器在 <c>CliOptions.Parse</c>）再进这里，未注册当场抛。
    /// </summary>
    public static EpisodeScenario[] Training(int generation, int seed)
    {
        var lindwurm = BossAxis("lindwurm");
        EpisodeScenario[] scenarios =
        [
            EpisodeScenario.Free,
            new("burst-locked", BurstBlocked: true),
            new("dot-locked", DotBlocked: true),
            new("banned", BannedActions: RotatingBan(generation, seed)),
            Windowed("mix1", FightSchedules.Mix1, 1.00, WindowedWeight),
            Windowed("mix2", FightSchedules.Mix2, 0.93, WindowedWeight),
            Windowed("mix3", FightSchedules.Mix3, 0.88, WindowedWeight),
            Windowed("mix4", FightSchedules.Mix4, 0.97, WindowedWeight),
            Windowed("lindwurm", lindwurm, 1.00, WindowedWeight),
            Windowed("lindwurm-93", lindwurm, 0.93, WindowedWeight),
            Windowed("lindwurm-88", lindwurm, 0.88, WindowedWeight),
        ];
        // 每场钉一份固定运气，按 (场景序号 + 代) % 3 轮换：同一代所有候选共享同一批脚本，换代换剖面（三档循环）。
        // 三份脚本是同一批题的三种运气，不是三倍的题，每代成本不变。
        for (var index = 0; index < scenarios.Length; index++)
            scenarios[index] = scenarios[index] with { ProcScript = LuckProfiles[(index + generation) % LuckProfileCount] };

        return scenarios;
    }

    /// <summary>
    /// 死亡场景族：三条显式死亡时点的轴 + <c>DeathScenarioGrid</c> 的「死亡时刻 × 死亡时长 × 长度」网格。
    /// 不进训练族、选择集或留出集；<c>eval --suite=death</c> 专门读"复活后 30 秒里恢复了几发 GCD、多少威力"。
    /// <c>killScale = 1.00</c>：死亡之后还要跑完 30 秒恢复窗，截短会把要量的那一段切掉。
    /// </summary>
    public static EpisodeScenario[] Death() =>
    [
        Windowed("death-burst", FightSchedules.DeathBurst, 1.00, WindowedWeight),
        Windowed("death-song", FightSchedules.DeathSong, 1.00, WindowedWeight),
        Windowed("death-empty", FightSchedules.DeathEmpty, 1.00, WindowedWeight),
        .. DeathScenarioGrid.Cells.Select(static cell => cell.Scenario),
    ];

    /// <summary>
    /// 一个 seed 对应的场景变体：控制局面、时间轴、时长全由 seed 的算术决定（不用随机数），同一 seed 在任何机器上都得到同一场。
    /// 场景空间刻意不含 boss 轴（真实轴只进 <see cref="Training"/>）：sealed/stress 与数据集的可复现性押在这份映射上。
    /// </summary>
    public static EpisodeScenario ForSeed(int seed, int durationMs)
    {
        if (durationMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "Episode duration must be positive.");

        // 三个参数从同一个哈希的三段互不重叠的位取：轴 5 档 × 控制 4 档 × 时长 201 档（±10 %），
        // 40 个 seed 基本两两不同（若轴与控制取自相关的位，40 个 seed 只会落在少数格子里）。
        var hash = Mix(unchecked((uint)seed));
        var schedule = (int)(hash % 5) switch
        {
            0 => FightSchedules.Free,
            var mix => FightSchedules.Resolve("mix" + mix),
        };
        var duration = JitteredDuration(durationMs, hash);
        var name = $"seed{seed}";
        return (int)((hash >> 8) % 4) switch
        {
            0 => new EpisodeScenario(name, Schedule: schedule, DurationMs: duration),
            1 => new EpisodeScenario(name, BurstBlocked: true, Schedule: schedule, DurationMs: duration),
            2 => new EpisodeScenario(name, DotBlocked: true, Schedule: schedule, DurationMs: duration),
            _ => new EpisodeScenario(name, BannedActions: RotatingBan(seed, seed), Schedule: schedule, DurationMs: duration),
        };
    }

    // 时长抖动 ±10 %（[900, 1100] 千分比）：整数算术，任何机器上逐位相同。
    private static int JitteredDuration(int durationMs, uint hash)
    {
        var ratio = 900 + (int)((hash >> 16) % 201);
        return (int)Math.Max(1_000, (long)durationMs * ratio / 1_000);
    }

    // 固定哈希（两轮 xorshift-multiply，与 Random 无关）：把 seed/序号折成相互独立的位。
    internal static uint Mix(uint value)
    {
        value ^= value >> 16;
        value *= 0x7FEB_352D;
        value ^= value >> 15;
        value *= 0x846C_A68B;
        value ^= value >> 16;
        return value;
    }

    // ── 运气剖面：三份固定脚本，训练族每代给每场钉一份 ────────────────────────────
    // 三档 = 观测密度 ±1 个二项标准差（诗心每 15 跳 10/12/14 次，鹰眼每 64 个武器技能序号 15/20/25 次）。
    // 位置按跨度均匀铺开 + 块内抖动并整体旋转，任何前缀里的发放数都贴着目标密度，不会出现"某一场恰好特别欧"。
    private const uint LuckSeed = 0x00A5_5EED;
    private const int HawkBlockOrdinals = 64;
    private const int HawkBlocks = 16;              // 1024 个武器技能序号：600 秒 ≈ 240 发 GCD
    private const int RepertoireSongs = 24;         // 600 秒 ≈ 14 首；留一倍余量（死亡会让序号重起）
    private const int RepertoireBlockTicks = 15;    // 45 秒歌 ÷ 3 秒 DoT 节拍 = 15 跳
    private const int RepertoireBlocksPerSong = 2;  // 一首歌边界上最多 16 跳，第二块只兜底

    private static readonly int[] RepertoireGrantsPerBlock = [10, 12, 14];
    private static readonly int[] HawkGrantsPerBlock = [15, 20, 25];

    /// <summary>
    /// 三份固定运气脚本（0 = pessimistic / 1 = typical / 2 = optimistic）：训练族每代给每场钉一份，同一代所有候选共享。
    /// 生成用固定种子 + 显式 xorshift（不用 <c>Random</c>），任何机器、任何一次运行都逐位相同。
    /// </summary>
    public static IReadOnlyList<SimulatedProcScript> LuckProfiles { get; } = BuildLuckProfiles(LuckSeed);

    private static SimulatedProcScript[] BuildLuckProfiles(uint seed)
    {
        var state = Mix(seed);
        var profiles = new SimulatedProcScript[LuckProfileCount];
        for (var profile = 0; profile < profiles.Length; profile++)
        {
            var hawks = new List<int>(HawkBlocks * HawkGrantsPerBlock[profile]);
            for (var block = 0; block < HawkBlocks; block++)
            {
                var grants = DrawGrants(ref state, HawkBlockOrdinals, HawkGrantsPerBlock[profile]);
                for (var index = 0; index < grants.Length; index++)
                {
                    if (grants[index])
                        hawks.Add((block * HawkBlockOrdinals) + index + 1);
                }
            }

            var songs = new List<bool[]>(RepertoireSongs);
            for (var song = 0; song < RepertoireSongs; song++)
            {
                var ticks = new bool[RepertoireBlockTicks * RepertoireBlocksPerSong];
                for (var block = 0; block < RepertoireBlocksPerSong; block++)
                {
                    var grants = DrawGrants(ref state, RepertoireBlockTicks, RepertoireGrantsPerBlock[profile]);
                    Array.Copy(grants, 0, ticks, block * RepertoireBlockTicks, RepertoireBlockTicks);
                }

                songs.Add(ticks);
            }

            profiles[profile] = new SimulatedProcScript(hawks, songs);
        }

        return profiles;
    }

    // 从长度 length 的窗口里恰好抽 grants 个位置：按跨度均匀铺开，块内用 xorshift 抖动并整体旋转。
    // 不分配额外集合、不用 Random；同样的状态一定给同样的位置。
    private static bool[] DrawGrants(ref uint state, int length, int grants)
    {
        var result = new bool[length];
        var slot = Math.Max(1, length / grants);
        var rotation = (int)(Next(ref state) % (uint)length);
        for (var index = 0; index < grants; index++)
        {
            var position = (int)(((long)index * length / grants + rotation + Next(ref state) % slot) % length);
            while (result[position])
                position = (position + 1) % length;
            result[position] = true;
        }

        return result;
    }

    /// <summary>场景在适应度里的权重。</summary>
    public static double Weight(EpisodeScenario scenario) =>
        scenario.FitnessWeight
        ?? (scenario.BurstBlocked || scenario.DotBlocked || scenario.BannedActions != 0 ? RestrictedWeight : FreeWeight);

    // 带时间轴的场次：时长 = 时间轴声明的总长 × killScale，下限 60 秒。
    private static EpisodeScenario Windowed(string name, FightSchedule schedule, double killScale, double weight) =>
        new(name, Schedule: schedule,
            DurationMs: (int)Math.Max(60_000, (long)(FightSchedules.DurationFor(schedule) * killScale)),
            FitnessWeight: weight);

    // 已复核的 boss 轴（Schedules/*.json）：宿主 LoadDirectory 注册过才取得到，没注册当场抛。
    private static FightSchedule BossAxis(string id) => FightSchedules.Resolve(id);

    /// <summary>权重之和：把加权和除回"每场平均分"的量纲。</summary>
    public static double TotalWeight(IReadOnlyList<EpisodeScenario> scenarios)
    {
        var total = 0d;
        foreach (var scenario in scenarios)
            total += Weight(scenario);
        return total;
    }

    /// <summary>按 key 列表造位图；key 不认识就跳过。</summary>
    public static ulong Mask(params string[] keys)
    {
        var mask = 0UL;
        foreach (var key in keys)
        {
            if (BardActions.TryParseKey(key, out var action))
                mask |= 1UL << (int)action;
        }

        return mask;
    }

    // 每代抽两个不同的技能：显式 xorshift，训练的可复现性不依赖 BCL 的随机算法。
    private static ulong RotatingBan(int generation, int seed)
    {
        var state = (uint)(seed * 747_796_405 + generation * 2_891_336_453 + 1);
        var first = Next(ref state) % BanPool.Length;
        var second = Next(ref state) % (BanPool.Length - 1);
        if (second >= first)
            second++;
        return Mask(BanPool[first], BanPool[second]);
    }

    private static int Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (int)(state & 0x7FFF_FFFF);
    }
}
