using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;
using AEAssist.ACR.BardAI.Bard;
using BardLockProfileKind = AEAssist4.JobPack.Bard.BardLockProfileKind;

namespace AEAssist4.BardAI.Trainer;

// 命令面：`Program.Main` 在分发任何子命令之前先调 `CliOptions.Parse`，所以这一份是所有子命令
// 共用的参数面；单命令私有的开关形状（`--bosses` / `--seeds`）也在这里解析，
// 它们只被 `Parse` 调用，散进各命令只会把同一张 switch 拆成几份。

/// <summary>命令行参数。坏值当场抛，不静默退回默认值。</summary>
internal sealed class CliOptions
{

    public int Seed { get; private set; } = 12_345;
    public int Threads { get; private set; } = Environment.ProcessorCount;
    public int Repeats { get; private set; } = 1;
    // 默认不请求起手 plan：生产包 `BardAiRotationEntry` 已经没有
    // `.Plans(...)`，起手与预拉都由规划器自己签（`PlanFirstIntentToken.IsPrePull`）。
    // 训练器里再钉一份 45 秒写死序列，量的就不是出厂策略：实测 lindwurm 上它把
    // `dot-clip-per-min` 从 10.7 秒/分顶到 16.95（单条 `caustic-bite` 12.64 vs 参考 10.67），
    // 那 5 秒/分的差全是 plan 第 04 步在 3.8 秒时重铺毒咬、把还剩 42.5 秒的那跳顶掉。
    // 要量固定起手仍然显式写 `--opener=3g100`。
    public EpisodeOptions Episode { get; private set; } = new(150_000, 100, 2);
    public string? OutputPath { get; private set; }

    /// <summary>`eval kpi --json=path`：契约 JSON 的落盘路径（不给时只打印控制台表）。</summary>
    public string? JsonPath { get; private set; }

    /// <summary>`eval kpi --tag=name`：写进 JSON 顶层 <c>tag</c> 的基线标签（默认空串）。</summary>
    public string? Tag { get; private set; }

    /// <summary>`eval kpi-reference --sets=a,b,c`：要跑的参考集（默认三个）。顺序 = 报告顺序。</summary>
    public IReadOnlyList<string> Sets { get; private set; } = DefaultReferenceSets;

    /// <summary>`eval kpi-reference --limit=N`：每个集只算前 N 条（0 = 全部；调试用）。</summary>
    public int Limit { get; private set; }

    /// <summary>`eval kpi-reference --require-full`：有被跳过的 parse 时退出码 1（默认只报不判）。</summary>
    public bool RequireFull { get; private set; }

    /// <summary>`--sets` 是否被显式给过：`eval kpi-thresholds` 不给时默认用汇总里的全部集。</summary>
    public bool SetsSpecified { get; private set; }

    /// <summary>`eval kpi-thresholds --summary=<path>`：输入参考侧汇总（必填，version 2）。</summary>
    public string? SummaryPath { get; private set; }

    /// <summary>`eval kpi-thresholds --version=7.5`：只用于文件名与 JSON 的 `gameVersion`（必填）。</summary>
    public string? ThresholdVersion { get; private set; }

    /// <summary>`eval kpi-thresholds --generated-on=YYYY-MM-DD`：生成日期（必填，不读墙钟）。</summary>
    public string? GeneratedOn { get; private set; }

    /// <summary>`eval kpi-thresholds --config-out=<path>`：进 git 的镜像路径（默认 `config/thresholds-*.json`）。</summary>
    public string? ConfigOutPath { get; private set; }

    /// <summary>`eval kpi-thresholds --fight-map=set=fight,...`：集 → 副本 id；null = 计算器的默认表。</summary>
    public IReadOnlyDictionary<string, string>? FightMap { get; private set; }

    /// <summary>`eval kpi --thresholds=<path>`：只读比较用的门槛文件；null = 按 `config/thresholds-*.json` 发现。</summary>
    public string? ThresholdsPath { get; private set; }

    /// <summary>`eval kpi --fail-on-regression`：任一回归 → 退出码 1（默认只读，退出 0）。</summary>
    public bool FailOnRegression { get; private set; }

    /// <summary>
    /// `eval kpi --audit-warn`：把 >5 % 偏差的ledger检查降级为只提示（默认未登记行判 2）。
    /// 只给实验期用；提交前必须不带这个开关跑一次。
    /// </summary>
    public bool AuditWarnOnly { get; private set; }

    /// <summary>
    /// `eval kpi --fight=lindwurm|m1s|m2s`：只跑参考套件里的那一场。
    /// <para>
    /// 调一个副本的常量时不必每次跑满三场（三场虚拟时间合计约 25 分钟，实测 3–4 分钟一轮），
    /// 迭代速度 ×3。判据仍按该副本自己的门槛行走，所以"这一场过没过"与跑满三场同源；
    /// 里程碑与提交前必须不带这个开关跑一次全量。
    /// </para>
    /// </summary>
    public string? FightName { get; private set; }

    private static readonly string[] DefaultReferenceSets = ["reference", "reference-101", "reference-102"];

    /// <summary>
    /// `--proc-script`：运气脚本的来源。`fflogs-benchmark` 收 `derived`（默认，逐 parse 从记录推）/ `off` /
    /// 单份 JSON 路径 / 脚本目录（按 parse 的 `<report>-f<fight>.json` 各取一份）；
    /// `eval` 只收路径或 `off`（没有记录序列可推）。见 `ProcScriptDeriver`。
    /// </summary>
    public string? ProcScriptPath { get; private set; }

    /// <summary>
    /// `--fail-below=<score>`：`eval` 的可选门。报完分数之后判，分数严格小于它 → 退出码 1
    /// （相等通过）；null = 没给，`eval` 仍恒返回 0。其它子命令不收它（`Main` 里当场抛）。
    /// </summary>
    public double? FailBelow { get; private set; }

    /// <summary>
    /// `--worst-weight`：`eval --suite=` 尾部读数里 worst-case 的权重（默认 0.5，允许 0）。
    /// 只影响 `tail score=` 那一行的打印，不改 objective、不改任何判优。
    /// 大于 1 表示把读数外推到 worst 之下（`score` 会低于 worst 本身）。
    /// </summary>
    public double WorstWeight { get; private set; } = SuiteTailScore.DefaultWorstWeight;

    /// <summary>
    /// `--stdev-weight`：`eval --suite=` 尾部读数里方差惩罚的权重（默认 0.5，允许 0）。
    /// 与 <see cref="WorstWeight"/> 一样只服务打印；大于 1 表示把方差外推得更狠。
    /// </summary>
    public double StdevWeight { get; private set; } = SuiteTailScore.DefaultStdevWeight;

    /// <summary>`--worst-weight` / `--stdev-weight` 是否被显式给过（只服务"别的子命令不许带"这条门）。</summary>
    public bool TailWeightsGiven { get; private set; }

    /// <summary>
    /// `--fail-on-floors`：让 `eval` 的硬下限门真的咬人。默认关——门是 advisory，报告里只给 PASS/FAIL，
    /// 退出码仍只看 `--fail-below` 判的 aggregate。打开后任一条门 FAIL → 退出码 1。
    /// </summary>
    public bool FailOnFloors { get; private set; }

    /// <summary>`--in`：FFLogs v2 下载目录或参考序列输入目录。</summary>
    public string? InputPath { get; private set; }

    /// <summary>`--axis`：`fflogs-benchmark` 用的 boss 轴 id（默认 `lindwurm`；与 `--schedule` 分开，不动既有命令）。</summary>
    public string? AxisName { get; private set; }

    /// <summary>命令行回显（`death-recovery` / `ogcd-loss` 的报告用；原文，含子命令）。</summary>
    public string CommandLine { get; private set; } = string.Empty;

    /// <summary>
    /// `eval decisions --verify` / `--regret=N` 的残留开关：子命令已经不存在，两个开关现在只用来
    /// 让老命令行拿到一句"这个子命令没了"（`Program` 里统一报错），不再参与任何评测。
    /// </summary>
    public bool VerifyDecisions { get; private set; }

    /// <summary>
    /// `eval decisions --regret=N`：每条 parse 最多对 N 个不一致决策点算后悔（0 = 不算）。
    /// 抽样是确定性的等距抽样，报告里写明 n 与抽样规则。
    /// </summary>
    public int RegretLimit { get; private set; }

    /// <summary>`--horizon`：续跑视界（毫秒）。只做参数解析，当前没有命令消费它。</summary>
    public int SiblingHorizonMs { get; private set; }

    /// <summary>`--oracle-budget`：只做参数解析，当前没有命令消费它。</summary>
    public int OracleBudget { get; private set; }

    /// <summary>`--oracle-actions`：只做参数解析，当前没有命令消费它。</summary>
    public int OracleActions { get; private set; }

    /// <summary>`--oracle-waits`：只做参数解析，当前没有命令消费它。</summary>
    public int OracleWaits { get; private set; }

    /// <summary>`--points`：每条轨迹最多采多少个决策点。只做参数解析，当前没有命令消费它。</summary>
    public int DeviantPoints { get; private set; }

    /// <summary>`--pairs`：除了错误清单，还把每个决策点的全部候选读数落进 `--json`。只做参数解析，当前没有命令消费它。</summary>
    public bool DeviantPairs { get; private set; }

    /// <summary>`--search-continuation`：续跑改用生产的截止期搜索，而不是单步贪心。只做参数解析，当前没有命令消费它。</summary>
    public bool DeviantSearchContinuation { get; private set; }

    /// <summary>`--split-seed`：小于它的种子进训练段，其余留出。只做参数解析，当前没有命令消费它。</summary>
    public int CandidateFitSplitSeed { get; private set; }

    public string? ExportPath { get; private set; }
    public bool LockBurst { get; private set; }
    public bool LockDot { get; private set; }
    public string? BanKeys { get; private set; }

    /// <summary>允许用未校准的机制 profile 跑；当前只有研究 profile，所以每个子命令都要显式带它。</summary>
    public bool AllowResearch { get; private set; }

    /// <summary>`oracle --script`：用确定性优先级排方案，而不是束搜索。</summary>
    public bool OracleScript { get; private set; }

    /// <summary>AoE 口径（`--aoe=single|excluded`，默认 single：AoE 按单体结算并进入候选域；excluded 为旧 π₀ 排除口径，用于复现旧读数）。</summary>
    public AoeHandling Aoe { get; private set; } = AoeHandling.SingleTargetUniform;

    /// <summary>标签目录（`--labels=`）：只做参数解析，当前没有命令消费它。</summary>
    public string? LabelsPath { get; private set; }

    /// <summary>这一场的时间轴（`--schedule=free|demo|immune|mix1..mix8|<boss-id>`；boss-id 是 `Schedules/*.json` 的 id）。</summary>
    public FightSchedule Schedule { get; private set; } = FightSchedules.Free;

    /// <summary>`--schedule` 的原始参数（null = 没给）。</summary>
    public string? ScheduleName { get; private set; }

    /// <summary>`--no-timeline`：把时间轴从策略的输入里拿掉（世界仍然按它拦动作）。</summary>
    public bool NoTimeline { get; private set; }

    /// <summary>`--single-target`：评测用单目标视图，AI 帧里只保留当前目标为可选中敌对（覆盖/敌对计数恒 1）；世界结算不变，生产代码不动。</summary>
    public bool SingleTarget { get; private set; }

    /// <summary>`--suite=train|heldout|selection|reference|death|phase`：跑整个场次族，报均值与跨度（不跑单个 `--schedule`）。</summary>
    public string? SuiteName { get; private set; }

    /// <summary>`--against=path`：配对比较用的另一份权重（同一批场次、同一顺序）。</summary>
    public string? AgainstPath { get; private set; }

    /// <summary>`--split`：seed 的分区；给了就要求与 seed 的实际分区一致。</summary>
    public string? SplitName { get; private set; }

    /// <summary>`--trace-jsonl`：单场轨迹落盘路径（一行一条记录）。</summary>
    public string? TraceJsonlPath { get; private set; }

    /// <summary>`--lead-time`：打印提交提前量表（默认关，关闭时输出逐字节不变）。</summary>
    public bool LeadTime { get; private set; }

    /// <summary>`--lead-time-json=path`：提前量报告的落盘路径；null = `artifacts/reports/lead-time/&lt;scope&gt;.json`。</summary>
    public string? LeadTimeJsonPath { get; private set; }




    /// <summary>`--seeds=from:to`：连续 seed 区间（`to` 不含）。</summary>
    public int? SeedFrom { get; private set; }

    /// <summary>`--seeds=from:to` 的上界（不含）。</summary>
    public int? SeedTo { get; private set; }

    /// <summary>`--episode-ms` 是否被显式给过：没给时按时间轴推一个够用的长度。</summary>
    public bool EpisodeMsExplicit => _episodeMsExplicit;

    private bool _episodeMsExplicit;

    // 显式给了非 free 的 `--schedule`：`ResolveScenarios` 据此放开控制场景钉死的 150 秒。
    private bool _scheduleExplicit;

    /// <summary>`--opener` 的原始取值（null = 没给，用默认的 `none`；生产不声明 plan）。</summary>
    public string? OpenerName { get; private set; }

    /// <summary>
    /// `--target-burst-gcd` 的取值（= <see cref="EpisodeOptions.TargetBurstGcd"/>）；0 = 没给。
    /// 与 `--opener` 的区别：这里只给"双团辅落第几拍"这个期望，不请求固定序列。
    /// </summary>
    public byte TargetBurstGcd { get; private set; }

    /// <summary>
    /// `--party-shift-ms` 的取值（= <see cref="EpisodeOptions.PartyShiftMs"/>）；0 = 没给。
    /// 正数 = 队友的爆发窗与支援窗整体更晚，用来问"这套起手适合哪支队伍"。
    /// </summary>
    public long PartyShiftMs { get; private set; }

    /// <summary>
    /// `--opener-potion=on|off` 的取值（= <see cref="EpisodeOptions.OpenerUsePotion"/>）；null = 没给，
    /// 用策略默认（起手这一段喝）。这是起手的第二个期望维度。
    /// </summary>
    public bool? OpenerUsePotion { get; private set; }

    /// <summary>`--skill-speed=1000..1300` 的取值（= <see cref="EpisodeOptions.SkillSpeed"/>）；null = 2500ms 基准。</summary>
    public uint? SkillSpeed { get; private set; }

    /// <summary>
    /// `--song-cycle-slack=0..5000` 的取值（= <see cref="EpisodeOptions.SongCycleSlackMs"/>）；
    /// null = 没给（用排班表原样，逐位不变）。只换歌轴切点提前量，不动爆发窗头。
    /// </summary>
    public long? SongCycleSlackMs { get; private set; }

    /// <summary>`--gcd-jitter-ms` 的取值（= <see cref="EpisodeOptions.GcdJitterMs"/>）；0 = 关。</summary>
    public int GcdJitterMs { get; private set; }

    /// <summary>`--lock-profile=default|stress` 的取值（= <see cref="EpisodeOptions.LockProfile"/>）。</summary>
    public BardLockProfileKind LockProfile { get; private set; } = BardLockProfileKind.Default;

    /// <summary>`--soul=0|65|100` 的起手灵魂之声（= <see cref="EpisodeOptions.StartSoulVoice"/>）。</summary>
    public byte StartSoulVoice { get; private set; }

    /// <summary>`--rep=0|3` 的起手诗心层数（= <see cref="EpisodeOptions.StartRepertoire"/>）。</summary>
    public byte StartRepertoire { get; private set; }

    /// <summary>`--codas=0..3` 的起手尾声层数（= <see cref="EpisodeOptions.StartCodas"/>）。</summary>
    public byte StartCodas { get; private set; }

    /// <summary>
    /// `--potion=on|off` 的取值（= <see cref="EpisodeOptions.SuppressPotion"/>）：off = 整场不喝药。
    /// 与 `--opener-potion` 不同——后者只压起手那一段，之后仍会在下一个爆发窗补喝。
    /// </summary>
    public bool SuppressPotion { get; private set; }

    /// <summary>`--rotation` 的原始取值（null = 没给，默认 AI）。</summary>
    public string? RotationName { get; private set; }

    /// <summary>`--free-only`：只做参数解析，当前没有命令消费它。</summary>
    public bool FreeOnly { get; private set; }

    /// <summary>
    /// `--death-family`：候选 fitness 用 <see cref="EpisodeScenarios.TrainingWithDeaths"/>（shipped 训练族
    /// + 三条死亡轴，14 场）。选优仍然用固定选择集 `Selection()`，shipped 的 `Training` 不变。
    /// </summary>
    public bool DeathFamily { get; private set; }

    /// <summary>
    /// `death-recovery --bosses=lindwurm,m1s,m2s` 与 `ogcd-loss --bosses=...`：boss 轴 id 列表
    /// （顺序 = 报告顺序）。null = 各命令自带的默认 boss 表；空表当场抛（空矩阵会静默给出 PASS）。
    /// </summary>
    public IReadOnlyList<string>? BossList { get; private set; }

    /// <summary>`death-recovery --death-ms=8000`：死亡窗长度（毫秒）；矩阵里每一格都用它。</summary>
    public int DeathWindowMs { get; private set; } = DeathRecoveryMatrix.DefaultDeathWindowMs;

    /// <summary>
    /// `death-recovery --matrix=default|extended`：默认矩阵（8 时刻 × 3 boss × 1/2 目标 = 48 格）
    /// 或扩展矩阵（9 时刻 × 3 死亡时长 × 4 长度 × 3 boss × 1/2 目标 = 648 格，轴见
    /// <see cref="DeathRecoveryAxes"/>）。默认值 = `default`，于是老命令逐格不变。
    /// </summary>
    public string Matrix { get; private set; } = DeathRecoveryAxes.DefaultMatrix;

    /// <summary>`ogcd-loss --targets=1|2`：这一场用几个目标（默认 1）。2 = 两个对称 focus。</summary>
    public int OgcdLossTargets { get; private set; } = 1;

    /// <summary>按命令行给的限制参数决定跑哪几个场景；没给限制时按调用方的默认。</summary>
    public IReadOnlyList<EpisodeScenario> ResolveScenarios(bool allWhenUnspecified)
    {
        // 显式 --schedule（非 free）时，没自带时间轴的控制场景不再钉自己的时长——
        // 时长交给时间轴（`DurationFor`）。带窗口的轴否则永远被 Free 场景截在前 150 秒，
        // "我明明给了十分钟的轴"却一个窗口都没走到。训练路径不走这里（`EpisodeScenarios.Training`
        // 自带 Schedule+DurationMs），所以默认训练口径一个字不变。
        if (!LockBurst && !LockDot && BanKeys is null)
        {
            var scenarios = allWhenUnspecified ? EpisodeScenarios.Standard : [EpisodeScenario.Free];
            return _scheduleExplicit ? EpisodeScenarios.RespectScheduleDuration(scenarios) : scenarios;
        }

        var banned = BanKeys is null
            ? 0UL
            : EpisodeScenarios.Mask(BanKeys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var name = (LockBurst, LockDot) switch
        {
            (true, true) => "burst+dot-locked",
            (true, false) => "burst-locked",
            (false, true) => "dot-locked",
            _ => "banned",
        };
        // 受限场景本来就不钉时长（DurationMs=null），显式时间轴自然生效。
        return [new EpisodeScenario(name, LockBurst, LockDot, banned)];
    }

    public static CliOptions Parse(string[] args)
    {
        var options = new CliOptions();
        // 命令回显（`death-recovery` / `ogcd-loss` 的报告用）：只记录、不参与解析。
        options.CommandLine = string.Join(' ', args);
        foreach (var argument in args)
        {
            if (!argument.StartsWith("--", StringComparison.Ordinal))
                continue;
            var separator = argument.IndexOf('=');
            var key = separator < 0 ? argument[2..] : argument[2..separator];
            var value = separator < 0 ? null : argument[(separator + 1)..];
            switch (key)
            {
                case "seed": options.Seed = CliOptionParsing.ParseInt(key, value); break;
                case "repeats": options.Repeats = CliOptionParsing.ParseInt(key, value); break;
                case "opener":
                    var openerName = CliOptionParsing.Require(key, value).Trim().ToLowerInvariant();
                    options.OpenerName = openerName;
                    options.Episode = options.Episode with { OpenerPlanKey = CliOptionParsing.ResolveOpener(openerName) };
                    break;
                case "target-burst-gcd":
                    // 只给"期望"：不请求固定序列，只让候选门压住三件增伤直到这一拍。
                    var targetBurstGcd = CliOptionParsing.ResolveTargetBurstGcd(CliOptionParsing.Require(key, value));
                    options.TargetBurstGcd = targetBurstGcd;
                    options.Episode = options.Episode with { TargetBurstGcd = targetBurstGcd };
                    break;
                case "party-shift-ms":
                    // 队伍相位平移：正 = 队友的爆发窗与支援窗整体更晚（问"这套起手适合哪支队伍"）。
                    var partyShiftMs = CliOptionParsing.ParseInt(key, value);
                    options.PartyShiftMs = partyShiftMs;
                    options.Episode = options.Episode with { PartyShiftMs = partyShiftMs };
                    break;
                case "opener-potion":
                    // 起手的第二个期望维度：这一段喝不喝爆发药。
                    var openerPotion = CliOptionParsing.ResolveToggle(key, value);
                    options.OpenerUsePotion = openerPotion;
                    options.Episode = options.Episode with { OpenerUsePotion = openerPotion };
                    break;
                // `--potion` 是整场的药水开关：off = 这一场不喝（固定起手里的药水步也去掉），
                // 与只压起手一段的 `--opener-potion` 不是同一个维度。
                case "potion":
                    var potion = CliOptionParsing.ResolveToggle(key, value);
                    options.SuppressPotion = !potion;
                    options.Episode = options.Episode with { SuppressPotion = !potion };
                    break;
                case "skill-speed":
                    var skillSpeed = CliOptionParsing.ParseInt(key, value);
                    if (skillSpeed is < 1000 or > 1300)
                        throw new ArgumentException("--skill-speed must be within 1000..1300.");
                    options.SkillSpeed = (uint)skillSpeed;
                    options.Episode = options.Episode with { SkillSpeed = (uint)skillSpeed };
                    break;
                case "song-cycle-slack":
                    // 歌轴余量（毫秒）：0 = 切点与复唱就绪重合（旧行为），2500 = 出厂值。
                    // 只改歌轴切点提前量；爆发网格仍跟队伍支援窗的 120 秒走。
                    var songCycleSlackMs = CliOptionParsing.ParseInt(key, value);
                    if (songCycleSlackMs is < 0 or > 5_000)
                        throw new ArgumentException("--song-cycle-slack must be within 0..5000.");
                    options.SongCycleSlackMs = songCycleSlackMs;
                    options.Episode = options.Episode with { SongCycleSlackMs = songCycleSlackMs };
                    break;
                case "gcd-jitter-ms":
                    // 非负；0 = 关（与不传逐位一致）。每格在基准复唱上加 0..N 毫秒。
                    var gcdJitterMs = CliOptionParsing.ParseInt(key, value);
                    if (gcdJitterMs < 0)
                        throw new ArgumentException("--gcd-jitter-ms must not be negative.");
                    options.GcdJitterMs = gcdJitterMs;
                    options.Episode = options.Episode with { GcdJitterMs = gcdJitterMs };
                    break;
                case "lock-profile":
                    // 动画锁档位：default 与今天的动作表逐位一致；stress 是压力档。
                    var lockProfileName = CliOptionParsing.Require(key, value).Trim().ToLowerInvariant();
                    var lockProfile = lockProfileName switch
                    {
                        "default" => BardLockProfileKind.Default,
                        "stress" => BardLockProfileKind.Stress,
                        _ => throw new ArgumentException(
                            $"Unknown --lock-profile '{lockProfileName}' (expected default|stress)."),
                    };
                    options.LockProfile = lockProfile;
                    options.Episode = options.Episode with { LockProfile = lockProfile };
                    break;
                case "soul":
                    // 起手灵魂之声：0/65/100（Apex Arrow 门槛 20、Blast Arrow 门槛 80 都能覆盖到）。
                    var soul = CliOptionParsing.ParseInt(key, value);
                    if (soul is not (0 or 65 or 100))
                        throw new ArgumentException("--soul must be 0, 65, or 100.");
                    options.StartSoulVoice = (byte)soul;
                    options.Episode = options.Episode with { StartSoulVoice = (byte)soul };
                    break;
                case "rep":
                    // 起手诗心层数：0 或 3（0 = 今天的空量谱；3 = 放浪神满层上限）。
                    var repertoire = CliOptionParsing.ParseInt(key, value);
                    if (repertoire is not (0 or 3))
                        throw new ArgumentException("--rep must be 0 or 3.");
                    options.StartRepertoire = (byte)repertoire;
                    options.Episode = options.Episode with { StartRepertoire = (byte)repertoire };
                    break;
                case "codas":
                    // 起手尾声层数：0..3，按 放浪神 / 贤者 / 军神 的顺序填前 N 个槽。
                    var codas = CliOptionParsing.ParseInt(key, value);
                    if (codas is < 0 or > 3)
                        throw new ArgumentException("--codas must be within 0..3.");
                    options.StartCodas = (byte)codas;
                    options.Episode = options.Episode with { StartCodas = (byte)codas };
                    break;
                case "rotation":
                    var rotationName = CliOptionParsing.Require(key, value).Trim().ToLowerInvariant();
                    options.RotationName = rotationName;
                    options.Episode = options.Episode with { Rotation = CliOptionParsing.ResolveRotation(rotationName) };
                    break;
                case "runway":
                    var runwayName = CliOptionParsing.Require(key, value).Trim().ToLowerInvariant();
                    options.Episode = options.Episode with
                    {
                        PullReady = runwayName switch
                        {
                            "pull" => true,
                            "rolling" => false,
                            _ => throw new ArgumentException($"Unknown --runway '{runwayName}' (expected pull|rolling)."),
                        }
                    };
                    break;
                case "episode-ms":
                    options.Episode = options.Episode with { DurationMs = CliOptionParsing.ParseInt(key, value) };
                    options._episodeMsExplicit = true;
                    break;
                case "schedule":
                    options.ScheduleName = CliOptionParsing.Require(key, value);
                    // 显式给了非 free 的时间轴：控制场景不再钉 150 秒木桩时长，
                    // 时长由时间轴定（否则带窗口的轴永远被 `EpisodeScenario.Free` 截在前 150 秒）。
                    options._scheduleExplicit = options.ScheduleName.Trim().ToLowerInvariant()
                        is not ("" or "free" or "none");
                    break;
                case "step-ms": options.Episode = options.Episode with { StepMs = CliOptionParsing.ParseInt(key, value) }; break;
                case "evals": options.Episode = options.Episode with { EvaluationsPerStep = CliOptionParsing.ParseInt(key, value) }; break;
                case "proc-script": options.ProcScriptPath = CliOptionParsing.Require(key, value); break;
                case "fail-below": options.FailBelow = CliOptionParsing.ParseDouble(key, value); break;
                case "worst-weight":
                    options.WorstWeight = CliOptionParsing.ParseWeight(key, value);
                    options.TailWeightsGiven = true;
                    break;
                case "stdev-weight":
                    options.StdevWeight = CliOptionParsing.ParseWeight(key, value);
                    options.TailWeightsGiven = true;
                    break;
                // 硬下限门的开关（默认关 = advisory）。只被 `eval` 的子命令收。
                case "fail-on-floors": options.FailOnFloors = true; break;
                case "out": options.OutputPath = CliOptionParsing.Require(key, value); break;
                // eval kpi：契约 JSON 路径 + 基线标签（只被 KpiCommand 消费）。
                case "json": options.JsonPath = CliOptionParsing.Require(key, value); break;
                case "tag": options.Tag = CliOptionParsing.Require(key, value); break;
                // eval kpi-reference：参考集列表 / 每集条数上限 / 缺失即判红。
                case "sets":
                    options.Sets = CliOptionParsing.ParseSetList(CliOptionParsing.Require(key, value));
                    options.SetsSpecified = true;
                    break;
                case "limit": options.Limit = CliOptionParsing.ParseInt(key, value); break;
                case "require-full": options.RequireFull = true; break;
                // eval kpi-thresholds：输入汇总 / 版本 / 生成日期 / git 镜像路径 / 集到副本的映射。
                case "summary": options.SummaryPath = CliOptionParsing.Require(key, value); break;
                case "version": options.ThresholdVersion = CliOptionParsing.Require(key, value); break;
                case "generated-on": options.GeneratedOn = CliOptionParsing.Require(key, value); break;
                case "config-out": options.ConfigOutPath = CliOptionParsing.Require(key, value); break;
                case "fight-map": options.FightMap = CliOptionParsing.ParseFightMap(CliOptionParsing.Require(key, value)); break;
                // eval kpi 的只读门：只读比较用的门槛 + 回归判红开关。
                case "thresholds": options.ThresholdsPath = CliOptionParsing.Require(key, value); break;
                case "fail-on-regression": options.FailOnRegression = true; break;
        case "audit-warn": options.AuditWarnOnly = true; break;
                case "in": options.InputPath = CliOptionParsing.Require(key, value); break;
                case "axis": options.AxisName = CliOptionParsing.Require(key, value); break;
                // eval decisions 的两个开关：子命令已经不存在，但参数仍要能解析出来，
                // 好让 `Program` 给出"没有对应物"，而不是让解析就此失败。
                case "verify": options.VerifyDecisions = true; break;
                case "regret": options.RegretLimit = CliOptionParsing.ParseInt(key, value); break;
                // 这几个开关的子命令已经不存在，只做参数解析。
                case "horizon": options.SiblingHorizonMs = CliOptionParsing.ParseInt(key, value); break;
                case "oracle-budget": options.OracleBudget = CliOptionParsing.ParseInt(key, value); break;
                case "oracle-actions": options.OracleActions = CliOptionParsing.ParseInt(key, value); break;
                case "oracle-waits": options.OracleWaits = CliOptionParsing.ParseInt(key, value); break;
                // 采集点数：子命令已经不存在，只做参数解析。
                case "points": options.DeviantPoints = CliOptionParsing.ParseInt(key, value); break;
                // 候选读数落盘：子命令已经不存在，只做参数解析。
                case "pairs": options.DeviantPairs = true; break;
                case "search-continuation": options.DeviantSearchContinuation = true; break;
                // 候选级打分器的子命令已经不存在：`--split-seed` 只剩解析，
                // `--l2` 走墓碑（同 `--plans` / `--policy`：传入即退出码 2）。
                // 键名也不能收回成 `--lambda`：那个名字是更早的墓碑（下面会抛 NotSupportedException），
                // 复活它会悄悄改变"这个开关被删除过"的语义。
                case "l2":
                    // L2 强度只服务已经下线的候选级线性打分链，没有替代语义。
                    throw new NotSupportedException(
                        "--l2 was removed with the candidate-scoring chain; no L2 strength exists.");
                case "split-seed": options.CandidateFitSplitSeed = CliOptionParsing.ParseInt(key, value); break;
                case "export": options.ExportPath = CliOptionParsing.Require(key, value); break;
                case "lock-burst": options.LockBurst = true; break;
                case "lock-dot": options.LockDot = true; break;
                case "ban": options.BanKeys = CliOptionParsing.Require(key, value); break;
                case "allow-research": options.AllowResearch = true; break;
                case "script": options.OracleScript = true; break;
                case "kpi":
                    // 打开只读 KPI 采样（`EpisodeOptions.CollectKpi`）。默认关，关掉时读数逐位不变。
                    options.Episode = options.Episode with { CollectKpi = true };
                    break;
                case "no-timeline": options.NoTimeline = true; break;
                case "single-target": options.SingleTarget = true; SingleTargetScope.Set(true); break;
                case "suite": options.SuiteName = CliOptionParsing.Require(key, value); break;
            case "fight": options.FightName = CliOptionParsing.Require(key, value); break;
                case "against": options.AgainstPath = CliOptionParsing.Require(key, value); break;
                case "split": options.SplitName = CliOptionParsing.Require(key, value); break;
                case "trace-jsonl": options.TraceJsonlPath = CliOptionParsing.Require(key, value); break;
            case "lead-time": options.LeadTime = true; break;
            case "lead-time-json": options.LeadTimeJsonPath = CliOptionParsing.Require(key, value); break;
                case "plans":
                    // 训练器没有 plan 层，这个开关没有替代语义。
                    throw new NotSupportedException(
                        "--plans was removed in X0; the plan layer no longer exists.");
                case "windows":
                case "arms":
                case "beam":
                case "candidates":
                case "parses":
                    // 这几个开关不属于任何现存实验，没有替代语义。
                    throw new NotSupportedException(
                        $"已删除 X2：--{key} 只服务已删除的 dot-timing / window-order 实验。");
                case "gcd-arbitration":
                    // GCD 仲裁臂只存在于 plan 层，没有替代语义。
                    throw new NotSupportedException(
                        "--gcd-arbitration was removed in X0 together with the plan layer.");
                case "dot-pricing":
                    // DoT 定价没有 A/B 臂：三条 DoT 恒按倍率快照口径定价。
                    throw new NotSupportedException(
                        "--dot-pricing was removed in A8b-2; DoT pricing is always the snapshot basis.");
                case "legacy-pad":
                    // 旧填充臂（占位/补齐路径）不存在，也没有替代语义；
                    // 这里补上墓碑，免得它落到 `Unknown option`（两者都退出 2，但文案不同）。
                    throw new NotSupportedException(
                        "--legacy-pad was removed in A8b-4; no padding arm exists.");
                case "party-buffs":
                case "party-buffs-quantile":
                    // 逐 parse 相位已撤销：队友 buff 只剩世界那份固定窗。
                    // 留墓碑是为了让旧命令行的报错说出原因，而不是只回一句 `Unknown option`。
                    throw new NotSupportedException(
                        $"--{key} was removed on 2026-10-26: party buffs are one uniform fixed window "
                        + "(SimulatedPartySpec.Default, [5 s, 25 s) x1.15); see negative-results section 18.");
                case "lookahead":
                {
                    // 前瞻臂只剩单通道：`beam` 仍接受（大小写不敏感）以便旧脚本不炸，
                    // 但它不再进 `EpisodeOptions`——发布包没有 greedy 臂。
                    // `greedy` 与其它值一律抛，不静默回落到单通道。
                    var lookaheadName = CliOptionParsing.Require(key, value).Trim();
                    if (!string.Equals(lookaheadName, "beam", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new NotSupportedException(
                            $"已删除：只剩 Model + Beam 一条通道（S3）；--lookahead={lookaheadName} 不再存在。"
                            + " The greedy lookahead arm was removed in S3.");
                    }

                    break;
                }
                case "beam-depth":
                case "beam-width":
                case "ogcd-per-slot":
                case "gcd-branches":
                case "candidate-prior":
                case "force-window-ms":
                case "window-plan":
                    // 束搜索的六个展开面参数 + 开窗时机 + 候选先验：全部没有对应语义。
                    // 策略层没有束、没有候选先验，换歌与开窗由时间轴与约束集决定。
                    throw new NotSupportedException(
                        $"不支持：--{key}={value} 属于束搜索参数；"
                        + " 换歌与开窗由时间轴与约束集决定，没有搜索宽度可调。"
                        + " The beam-search knobs are not supported by the decision layer.");
                case "song-plan":
                    // 歌轴开关只剩一个含义：复活后要不要主动续歌（`BardSongPlan`）。
                    // 正常换歌由候选收益与时间轴回答，这里读不到。
                    options.Episode = options.Episode with { SongPlan = CliOptionParsing.ResolveSongPlan(CliOptionParsing.Require(key, value)) };
                    break;
                case "ogcd-hold":
                    // oGCD 留没有对应语义：选法改成集合枚举，"留一发"由集合分支回答。
                    throw new NotSupportedException(
                        "--ogcd-hold was removed in B1b; oGCD sets are enumerated by the search.");
                case "ogcd-commit":
                    // oGCD 周期承诺是冗余通道：实测它与关闭时 planned/recovered/replaced/lost
                    // 逐位相同——第二发由下一帧的正常选择提交。
                    throw new NotSupportedException(
                        $"已删除：S4，承诺是冗余通道；--ogcd-commit={value} 不再存在。"
                        + " The oGCD commitment channel was removed in S4.");
                case "terminal-value":
                    // 学习版终端价值 V 实测 −3.01 %（aggregate 28 723.04），
                    // 比固定终端价值更差，整条臂连同 `fit-terminal-value` 都不存在。
                    throw new NotSupportedException(
                        $"已删除 S3b：V 实测 −3.01 %（aggregate 28 723.04）；--terminal-value={value} 不再存在。"
                        + " The learned terminal value arm was removed in S3b.");
                case "lambda":
                    // `fit-terminal-value --lambda=` 没有对应语义（V 不存在，没有拟合）。
                    throw new NotSupportedException(
                        $"已删除 S3b：V 实测 −3.01 %；--lambda={value} 只服务已删除的 fit-terminal-value。");
                case "policy":
                    // 决策通道没有对应语义：只剩模型评分器一条通道。
                    throw new NotSupportedException(
                        "--policy was removed in A8b-4; the only channel is the model scorer.");
                case "seeds":
                {
                    var range = CliOptionParsing.Require(key, value).Split(':');
                    if (range.Length != 2 || !int.TryParse(range[0], out var seedFrom) || !int.TryParse(range[1], out var seedTo))
                        throw new ArgumentException("--seeds must be written as from:to.");
                    options.SeedFrom = seedFrom;
                    options.SeedTo = seedTo;
                    break;
                }
                case "free-only": options.FreeOnly = true; break;
                case "death-family": options.DeathFamily = true; break;
                // 死亡恢复矩阵 / oGCD 损失 的 boss 列表；不给时各命令用自己的默认表。
                case "bosses": options.BossList = CliOptionParsing.ParseBossList(CliOptionParsing.Require(key, value)); break;
                case "death-ms": options.DeathWindowMs = CliOptionParsing.ParseInt(key, value); break;
                // 死亡恢复矩阵的轴：default（8 时刻，T8 的回归基准）/ extended（9 时刻 × 3 死亡时长 × 4 长度）。
                case "matrix":
                    var matrix = CliOptionParsing.Require(key, value);
                    if (!DeathRecoveryAxes.IsKnown(matrix))
                        throw new ArgumentException(
                            $"--matrix expects {DeathRecoveryAxes.DefaultMatrix}|{DeathRecoveryAxes.ExtendedMatrix}.");
                    options.Matrix = matrix;
                    break;
                // oGCD 损失：这一场用几个目标（1 默认；2 = 两个对称 focus）。
                case "targets": options.OgcdLossTargets = CliOptionParsing.ParseInt(key, value); break;
                // AoE 口径：single（默认，按单体结算并进候选）/ excluded（旧 π₀ 排除）。进程级静态值同步写入。
                // 标签目录：只做参数解析，当前没有命令消费它。
                case "labels": options.LabelsPath = CliOptionParsing.Require(key, value); break;
                case "aoe":
                    if (!AoeHandlingScope.TryParse(CliOptionParsing.Require(key, value), out var aoeMode))
                        throw new ArgumentException("--aoe expects single|excluded.");
                    options.Aoe = aoeMode;
                    AoeHandlingScope.Set(aoeMode);
                    break;
                default: throw new ArgumentException($"Unknown option '--{key}'.");
            }
        }

        if (options.DeathWindowMs <= 0)
            throw new ArgumentException("--death-ms must be positive.");
        if (options.OgcdLossTargets is not (1 or 2))
            throw new ArgumentException("--targets must be 1 or 2.");
        if (options.Limit < 0)
            throw new ArgumentException("--limit must not be negative (0 = all).");
        if (options.RegretLimit < 0)
            throw new ArgumentException("--regret must not be negative (0 = off).");
        if (options.SiblingHorizonMs < 0)
            throw new ArgumentException("--horizon must not be negative (0 = default).");
        if (options.OracleBudget < 0)
            throw new ArgumentException("--oracle-budget must not be negative (0 = default).");
        if (options.OracleActions < 0)
            throw new ArgumentException("--oracle-actions must not be negative (0 = default).");
        if (options.OracleWaits < 0)
            throw new ArgumentException("--oracle-waits must not be negative (0 = default).");
        if (options.DeviantPoints < 0)
            throw new ArgumentException("--points must not be negative (0 = default).");

        // 时间轴在最后统一解析：`--episode-ms` 没给时按它推一个够用的长度（否则十分钟的战斗
        // 只跑前 120 秒，"窗口一个都没走到"而读数看着正常）。boss 轴是 `Schedules/*.json`
        // 数据文件（一个 boss 一份），解析名字之前先注册——加载是幂等的，Parse 被调几次都安全。
        if (!Directory.Exists(TrainingWorld.SchedulesDirectory))
            throw new ArgumentException($"Boss schedule directory not found: '{TrainingWorld.SchedulesDirectory}'.");
        FightSchedules.LoadDirectory(TrainingWorld.SchedulesDirectory);
        options.Schedule = FightSchedules.Resolve(options.ScheduleName);
        options.Episode = options.Episode with
        {
            DurationMs = options._episodeMsExplicit
                ? options.Episode.DurationMs
                : FightSchedules.DurationFor(options.Schedule),
            Schedule = options.Schedule,
            FeedTimeline = !options.NoTimeline,
            // 显式 `--episode-ms` 才盖过场景自带的时长（free 今天钉 150000ms）；不传时保持旧行为。
            DurationOverride = options._episodeMsExplicit,
        };
        return options;
    }

    // `--fights`：逗号分隔的 Selection 场景名。去重但保留命令行顺序（报告顺序 = 给定顺序）；
    // 空表当场抛——空 fight 表会一个决策点都不跑却"退出码 0"。
    private static IReadOnlyList<string> ParseFightList(string key, string? value)    {
        var text = CliOptionParsing.Require(key, value);
        var fights = new List<string>();
        foreach (var name in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!fights.Contains(name, StringComparer.OrdinalIgnoreCase))
                fights.Add(name);
        }

        if (fights.Count == 0)
            throw new ArgumentException("--fights needs at least one Selection fight name.");
        return fights;
    }
}

