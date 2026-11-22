using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>训练与评测用的固定场景集合，以及它们在适应度里的权重。</summary>
public static class EpisodeScenarios
{
    // 训练里"禁用若干技能"场景的抽样池：只放可用替代品存在的技能。
    // 不放爆发射击（保底填充，禁掉会让 GCD lane 空掉）、不放歌（禁歌等于换一套循环，
    // 那是"关掉一个类别"的另一种形态，已经由 burst/dot 场景覆盖）。
    private static readonly string[] BanPool =
    [
        "apex-arrow", "blast-arrow", "resonant-arrow", "radiant-encore",
        "empyreal-arrow", "heartbreak-shot", "sidewinder", "pitch-perfect",
        "barrage", "raging-strikes", "battle-voice", "radiant-finale", "iron-jaws",
    ];

    // 权重：正常循环是主目标（2 份），三个受限场景各 1 份；带窗口的场次 1.5 份。
    // 不把受限场景压到 0：那样学出来的策略在实战里一被限制就退化；也不与正常等权：
    // 用户要的首先是木桩上的最大威力，受限场景是"别崩"的保证。
    private const double FreeWeight = 2.0;
    private const double RestrictedWeight = 1.0;
    private const double WindowedWeight = 1.5;
    private const double HeldOutWeight = 1.0;

    // 参考集套件的权重：三场各一份。它只影响 `eval --suite=reference` 打印的那一个聚合分，
    // 不进 fitness、不进跨代尺子；三场等权，不让 540 秒的 m1s/m2s 压过 390 秒的 lindwurm。
    private const double ReferenceWeight = 1.0;

    /// <summary>运气剖面的档数（pessimistic / typical / optimistic）：训练每代轮换，报告按这三档给极差。</summary>
    public const int LuckProfileCount = 3;

    /// <summary>正常、关爆发、关 DoT、禁用两个技能——评测与 `--ai-run` 用这一组。</summary>
    public static readonly IReadOnlyList<EpisodeScenario> Standard =
    [
        EpisodeScenario.Free,
        new("burst-locked", BurstBlocked: true),
        new("dot-locked", DotBlocked: true),
        new("banned", BannedActions: Mask("empyreal-arrow", "barrage")),
    ];

    /// <summary>
    /// 固定选择集：跨代比较"哪一代最好"只在它上面评（`docs/contracts/objective-v3.md`）。
    ///
    /// 每一代都完全一样：`free` / `burst-locked` / `dot-locked` / `banned`（固定禁
    /// `empyreal-arrow` + `barrage`，不是 `Training` 里按代轮换的那份）/ `lindwurm`（killScale 1.00）。
    /// 轮换禁用名单与 `mix1..mix4`、lindwurm 截短变体只服务候选 fitness（这一代的梯度）；
    /// 拿它们跨代比大小等于每代换一把尺。`HeldOut`（`mix5..mix8`）永不参与选优。
    ///
    /// 必须是方法，不能是静态字段：`Windowed` 里的 `BossAxis` 要求宿主先
    /// `FightSchedules.LoadDirectory`；静态字段会在类初始化时（可能早于注册）当场抛。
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
    /// 相位压力族（`--suite=phase`）：同样一套策略在三根相位轴上的读数。
    ///
    /// <para>
    /// 轴来自 design.md §6（`design.md:103`）：GCD 基准 2415/2500 × 团辅窗 ±2 秒 × DoT 相位 ±1 秒。
    /// 目标不是"多几道题"而是<b>同一件事在不同相位下是否还成立</b>：138 毫秒的 GCD 差、
    /// 2 秒的支援窗错位、1 秒的 DoT 节拍错位，在 `free` 150 秒里都足以让小收益翻号。
    /// </para>
    /// <para>
    /// <b>这一族只做测量与回归，不参与选优</b>：权重一律 1.0（不是 2.0）、不进 <see cref="Selection"/>、
    /// 不进 <see cref="Training"/> / <see cref="HeldOut"/> / <see cref="Death"/>。跨代尺子必须一直是
    /// `Selection` 五场——相位族是"看差别"的读数，不是"比大小"的尺子。
    /// </para>
    /// <para>
    /// 八场的分工：两场只换 GCD（2415 实战值 / 2500 模拟默认），四场在 2415 基准上各挪一根相位轴
    ///（团辅 ±2 秒、DoT ±1 秒，正 = 更晚），两场把 2415 与团辅 +2 秒叠到真实轴 `lindwurm` 上看
    /// 相位错位在有窗口的场次里值多少。必须写成方法：`BossAxis` 要求宿主先
    /// `FightSchedules.LoadDirectory`（与 <see cref="Selection"/> 同一条理由）。
    /// </para>
    /// <para>
    /// <b>三根轴现在都进同一个目标</b>：GCD 与 DoT 相位改威力账与跳数，团辅窗平移改支援窗落点，
    /// `ObjectiveValue = WeightedPotency / ActiveMs × 120_000`（`EpisodeResult.cs:200`）三者都会跟着动。
    /// 但策略侧读相位仍走 `BardObservation.PartyBuffPhase(elapsedMs)`
    ///（`acr/src/AEAssist.ACR.BardAI/Runtime/BardObservation.cs:703`）——它只按 elapsedMs 与
    /// 常量周期算，不认识"队友窗口被挪过"。所以 `phase-2415-party±2000` 现在测的是
    /// 「目标能看见、观测还看不见」的缺口：这两场的 objective 会与 `phase-2415` 分开，
    /// 让观测也吃世界给的窗口相位是 P2/P3 的事，不在这一族里偷偷改。
    /// </para>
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

    // phase 族的权重：全都 1.0。1.0 不是"随手取"——它不改变既有族任何一场的份额，
    // 也让 aggregate 退化成"八场算术平均"，读数上的差就是相位本身带来的差。
    private const double PhaseWeight = 1.0;

    // phase 族的木桩场次：与 `EpisodeScenario.Free` 同一个 150 秒（要跑完第 2 个 2 分钟爆发窗），
    // 只把相位轴钉成给定值。三根轴的默认值分别是 null / 0 / 0，所以 `PhaseFree(name, gcd)` 之外
    // 不传参数时只有 GCD 一项与今天不同。
    private static EpisodeScenario PhaseFree(
        string name, long gcdDurationMs, long partySupportStartShiftMs = 0, long dotTickPhaseMs = 0) =>
        new(name,
            DurationMs: 150_000,
            FitnessWeight: PhaseWeight,
            GcdDurationMs: gcdDurationMs,
            PartySupportStartShiftMs: partySupportStartShiftMs,
            DotTickPhaseMs: dotTickPhaseMs);

    /// <summary>
    /// 参考集套件（`--suite=reference`）：三条实战标定轴各一场，场景名与
    /// `config/thresholds-*.json` 的 `fights[].fight` 逐字相同（`lindwurm` / `m1s` / `m2s`），
    /// 所以 `eval kpi --suite=reference --thresholds=…` 能逐副本判相对门槛，而不是只判 `lindwurm`。
    ///
    /// 形状与 `Selection()` 里的 `lindwurm` 完全一致：`killScale = 1.00` 跑完整条轴、无手动控制、
    /// 无禁用、无固定运气脚本（世界按内置节拍），目标数沿用跑道的单目标，策略与起手沿用
    /// `--suite` 的 `EpisodeOptions`（默认 `none`，与生产一致：不声明固定起手）。只服务只读 KPI 门：
    /// 不进 `Selection()`（跨代尺子不能换）、不进 `Training` / `HeldOut` / `Death`，也不参与选优。
    ///
    /// 三份轴都来自 `Schedules/*.json`，宿主必须先 `FightSchedules.LoadDirectory`（`CliOptions.Parse`），
    /// 所以这里必须是方法而不是静态字段（与 `Selection()` 同一条理由）。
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

    /// <summary>
    /// 参考集套件的副本名（顺序 = 报告顺序），也是 `BardThresholdsCalculator.DefaultFightMap` 的
    /// 三个值——两处由测试钉住同源，避免"门槛换了副本、套件还指着旧名字"。
    /// </summary>
    public static readonly IReadOnlyList<string> ReferenceFightNames = ["lindwurm", "m1s", "m2s"];

    /// <summary>
    /// 显式 `--schedule`（非 free）时的场景改写：没自带时间轴的场景放开钉死的时长
    /// （`DurationMs → null`，由 `BardEpisodeRunner.Run` 回落到 episode 的时长 = `DurationFor(schedule)`）。
    /// 自带时间轴的场景（`mix*` 这类 `Windowed`）一个字不动——它们的时长是场景数据的一部分。
    /// 修的是那个咬过人的坑：`EpisodeScenario.Free` 钉 150 秒，而 `Run` 是 `scenario.DurationMs ??
    /// options.DurationMs`，于是任何带窗口的轴在 trace/eval 的 free 场景里都被截在窗口之前。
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
    /// 留出场次（`mix5..mix8`）：只用于评测，不参与训练。
    /// 训练集里从没出现过的时间轴才是"泛化"的读数；训练集上的分数只说明拟合得好不好。
    /// 已复核的真实轴 `lindwurm` 进的是训练族——本族维持纯生成轴，
    /// "真实轴泛化"暂无留出读数；下一根复核轴优先进本族（owner 已采纳为默认路径）。
    /// </summary>
    public static readonly IReadOnlyList<EpisodeScenario> HeldOut =
    [
        Windowed("mix5", FightSchedules.Mix5, 0.90, HeldOutWeight),
        Windowed("mix6", FightSchedules.Mix6, 1.00, HeldOutWeight),
        Windowed("mix7", FightSchedules.Mix7, 0.95, HeldOutWeight),
        Windowed("mix8", FightSchedules.Mix8, 0.85, HeldOutWeight),
    ];

    /// <summary>
    /// 训练一代用的场景：木桩上的四个控制局面 + 四份带窗口的十分钟场次（`mix1..mix4`）
    /// + FFLogs 实战标定轴 `lindwurm` 的三个截短变体。
    ///
    /// mix 四份：时间轴特征只有在有窗口的场次里才有梯度；四份而不是两份，
    /// 是因为单份时间轴的相位太容易被"押中"（同一套权重在两份上过一个、在另一份上挂掉）。
    /// kill time 会被截短（`killScale`）：时间轴说 10 分钟，Boss 也可能 8.5 分钟就倒，
    /// 策略拿到的"还能打多久"因此是错的——这正是实战里的常态，不是噪声。
    ///
    /// lindwurm 三变体（killScale 1.00/0.93/0.88 → 390.0/362.7/343.2 秒）把同一条真实轴按
    /// "kill time 未知"切成三种终局：1.00 完整盖住 360 秒的第二个 2 分钟爆发窗，0.93 在爆发窗
    /// 开出后 2.7 秒收场，0.88 在该窗之前收场；真实机制窗 [209.9s,221.5s) 三个变体都在视界内。
    /// 真实轴目前只有这一根已复核（`Schedules/lindwurm.json`，国服 FFLogs encounter 104 top-20
    /// 标定），族内权重份额 4.5/15.5——不硬凑"FFLogs 派生轴为主"：单 boss 占大头是对一根轴
    /// 过拟合，等多根轴复核后再提份额。boss 轴 = 数据文件：宿主必须先 `FightSchedules.LoadDirectory`
    /// （训练器在 `CliOptions.Parse`）再进这里，未注册当场抛。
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
        // 每一场钉一份固定运气，按 `(场景序号 + 代) % 3` 轮换。
        //  * 同一代里所有候选拿到的是同一批脚本——候选之间的运气差异没有了，读数只反映策略；
        //  * 换代换剖面（三档循环），策略不能只对一种运气过拟合；
        //  * 不要把场景数乘 3：三份脚本是同一批题的三种运气，不是三倍的题，每代成本不变。
        for (var index = 0; index < scenarios.Length; index++)
            scenarios[index] = scenarios[index] with { ProcScript = LuckProfiles[(index + generation) % LuckProfileCount] };

        return scenarios;
    }

    /// <summary>
    /// 死亡场景族：三条显式死亡时点的轴 + `DeathScenarioGrid` 的「死亡时刻 × 死亡时长 × 长度」网格。
    /// 它们不进 `Training`、也不进选择集或留出集，`eval --suite=death` 专门读
    /// "复活后 30 秒里恢复了几发 GCD、多少威力"。
    /// `killScale = 1.00`：死亡之后还要跑完 30 秒恢复窗，截短会把要量的那一段切掉。
    ///
    /// 网格格与三条既有轴共用同一份入口：死亡只经 `FightSchedule.PlayerDead` 段注入
    /// （见 <see cref="DeathScenarioGrid"/>），策略侧没有为死亡新增任何旋钮。
    /// </summary>
    public static EpisodeScenario[] Death() =>
    [
        Windowed("death-burst", FightSchedules.DeathBurst, 1.00, WindowedWeight),
        Windowed("death-song", FightSchedules.DeathSong, 1.00, WindowedWeight),
        Windowed("death-empty", FightSchedules.DeathEmpty, 1.00, WindowedWeight),
        .. DeathScenarioGrid.Cells.Select(static cell => cell.Scenario),
    ];

    /// <summary>
    /// 微调族：shipped 训练族 `Training(generation: 0, seed: 0)` 的 11 场 + 三条死亡轴（共 14 场）。
    /// 只服务 `train --death-family` 的候选 fitness；选优仍然是 `Selection()`（同一个尺子）。
    ///
    /// 固定用第 0 代的轮换禁用名单：微调要在同一批题上比每一代，不能让每代换一套题。
    /// 也因此继承第 0 代钉死的运气脚本（`Training` 每场钉一份、逐代轮换）：这一族是
    /// `--death-family` 的梯度集而不是评测集，固定题目 + 固定运气才比得出权重本身的差别。
    /// `Training` 本身一个字不改，所以 `Training` 的读数仍然可比——微调产物是否采用由父任务决定。
    /// </summary>
    public static EpisodeScenario[] TrainingWithDeaths() =>
    [
        .. Training(generation: 0, seed: 0),
        .. Death(),
    ];

    /// <summary>
    /// 一个 seed 对应的场景变体：控制局面、时间轴、时长全由 seed 的算术决定（不用随机数）。
    /// 同一 seed 在任何机器上都得到同一场；不同 split 的 seed 范围不同，场景也跟着不同。
    /// 时长由调用者给（测试用短场，正式跑用 `FightSchedules.DurationFor`）。
    /// 场景空间刻意不含 boss 轴（真实轴只进 `Training`）：sealed/stress 与数据集的
    /// 可复现性押在这份映射上，改它是单独的口径决策（要连 `docs/contracts/trajectory-v1.md` 一起动）。
    /// </summary>
    public static EpisodeScenario ForSeed(int seed, int durationMs)
    {
        if (durationMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationMs), durationMs, "Episode duration must be positive.");

        // 三个参数从同一个哈希的三段互不重叠的位取：旧映射用
        // `mixed & 4` 选轴、又用 `mixed % 4` 选控制局面，两者完全相关，于是 40 个 seed
        // 只落在 8 个格子里、给出 13 个不同读数——配对区间因此把重复场景当独立样本。
        // 现在轴 5 档 × 控制 4 档 × 时长 201 档（±10 %），40 个 seed 基本两两不同。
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

    // 时长抖动 ±10 %（`[900, 1100]` 千分比）：这是把"同一格"的 seed 拆开的最便宜手段，
    // 也让读数不再只落在 (时间轴, 控制) 那 20 个组合上。整数算术，任何机器上逐位相同。
    private static int JitteredDuration(int durationMs, uint hash)
    {
        var ratio = 900 + (int)((hash >> 16) % 201);
        return (int)Math.Max(1_000, (long)durationMs * ratio / 1_000);
    }

    // 固定哈希（两轮 xorshift-multiply，与 `Random` 无关）：seed → 三段独立的位。
    private static uint Mix(uint value)
    {
        value ^= value >> 16;
        value *= 0x7FEB_352D;
        value ^= value >> 15;
        value *= 0x846C_A68B;
        value ^= value >> 16;
        return value;
    }

    // ── 运气剖面：三份固定脚本，训练族每代给每场钉一份 ────────────────────────────
    // 实测（默认 150 秒 free、shipped 权重、内置节拍）：47 个"有歌在唱"的 DoT 跳上诗心给了 38 次
    //（80.9 %；150 秒里唱了 4 段歌、最后一首被截断，合计 47 跳；一整首 45 秒歌约 15 跳）；63 发 GCD 里
    // 鹰眼 13 次（20.6 %；其中只有 41 发武器技能声明了鹰眼 proc，13/41 = 31.7 % ≈ 世界的"每第 3 发"）。
    //
    // 三档 = 观测值 ±1 个二项标准差：
    //  * 诗心：15 跳/首 × 80 % = 12，σ = √(15×0.8×0.2) = 1.55 → 每 15 跳 10 / 12 / 14 次；
    //  * 鹰眼：63 发里 13 次，σ = √(63×0.206×0.794) = 3.2 → 9.8 / 13 / 16.2 次。脚本按全部
    //   武器技能序号摆位置，而世界只在该发动作声明了 proc 时才发，所以按实测占比 41/63 折算成
    //   密度 0.239 / 0.317 / 0.395 → 每 64 个武器技能序号 15 / 20 / 25 次。
    // 位置逐块用显式 xorshift 抽（每块数量是定值，位置按跨度均匀铺开、块内抖动并整体旋转）：
    // 任何前缀里的发放数都贴着目标密度，不会出现"某一场恰好特别欧"。
    private const uint LuckSeed = 0x00A5_5EED;
    private const int HawkBlockOrdinals = 64;
    private const int HawkBlocks = 16;              // 1024 个武器技能序号：600 秒 ≈ 240 发 GCD
    private const int RepertoireSongs = 24;         // 600 秒 ≈ 14 首；留一倍余量（死亡会让序号重起）
    private const int RepertoireBlockTicks = 15;    // 45 秒歌 ÷ 3 秒 DoT 节拍 = 15 跳
    private const int RepertoireBlocksPerSong = 2;  // 一首歌边界上最多 16 跳，第二块只兜底

    private static readonly int[] RepertoireGrantsPerBlock = [10, 12, 14];
    private static readonly int[] HawkGrantsPerBlock = [15, 20, 25];

    /// <summary>
    /// 三份固定运气脚本（0 = pessimistic / 1 = typical / 2 = optimistic）。训练族每代给每场钉一份，
    /// 同一代里所有候选看到的是同一份——这就是"候选之间运气不同"这条噪声消失的原因。
    /// 生成用固定种子 + 显式 xorshift（不用 `Random`），所以任何机器、任何一次运行都逐位相同。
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

    // 从长度 `length` 的窗口里恰好抽 `grants` 个位置：位置按跨度均匀铺开，块内用 xorshift
    // 抖动并整体旋转。为什么不纯均匀抽：150 秒 ≈ 一个 64 发的块，纯抽样会成簇、块内前缀的运气
    // 偏得厉害；均匀铺开后"这一场大概有几次"才贴着标定密度。
    // 不分配额外集合、不用 `Random`；同样的状态一定给同样的位置。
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

    // 带时间轴的场次：时长 = 时间轴声明的总长 × killScale（Boss 可能提前倒），
    // 否则十分钟的场次会被 120 秒截断、或者永远跑完整份时间轴（后者反而不真实）。
    private static EpisodeScenario Windowed(string name, FightSchedule schedule, double killScale, double weight) =>
        new(name, Schedule: schedule,
            DurationMs: (int)Math.Max(60_000, (long)(FightSchedules.DurationFor(schedule) * killScale)),
            FitnessWeight: weight);

    // 已复核的 boss 轴（`Schedules/*.json` 数据文件）：宿主 `LoadDirectory` 注册过才取得到；
    // 没注册 `Resolve` 当场抛——静默退回木桩会让"我明明给了真实轴"查不出来。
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

    // 每代抽两个不同的技能。用显式 xorshift 而不是 `Random`：训练的可复现性不该依赖 BCL 的内部算法。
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

