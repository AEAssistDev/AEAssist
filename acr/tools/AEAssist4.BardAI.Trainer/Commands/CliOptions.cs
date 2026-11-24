using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;
using AEAssist.ACR.BardAI.Bard;
using BardLockProfileKind = AEAssist4.JobPack.Bard.BardLockProfileKind;

namespace AEAssist4.BardAI.Trainer;

// 所有子命令共用的参数面：`Program.Main` 在分发子命令之前先调 `Parse`。
// 单命令私有的开关（`--bosses` / `--death-ms` / `--seeds`）也在这里解析，散进各命令只会把同一张 switch 拆成几份。

/// <summary>命令行参数。坏值当场抛，不静默退回默认值。</summary>
internal sealed class CliOptions
{
    public int Seed { get; private set; } = 12_345;
    public int Threads { get; private set; } = Environment.ProcessorCount;
    public int Repeats { get; private set; } = 1;

    // 默认不起手 plan：生产包 `BardAiRotationEntry` 没有 `.Plans(...)`，起手与预拉都由规划器自己签
    // （`PlanFirstIntentToken.IsPrePull`）。要量固定起手显式给 `--opener=3g100`。
    public EpisodeOptions Episode { get; private set; } = new(150_000, 100, 2);
    public string? OutputPath { get; private set; }

    /// <summary>`eval kpi --json=path`：契约 JSON 的落盘路径；不给只打印控制台表。</summary>
    public string? JsonPath { get; private set; }

    /// <summary>`eval kpi --tag=name`：写进 JSON 顶层 <c>tag</c> 的基线标签（默认空串）。</summary>
    public string? Tag { get; private set; }

    /// <summary>`eval kpi-reference --sets=a,b,c`：要跑的参考集；顺序 = 报告顺序。</summary>
    public IReadOnlyList<string> Sets { get; private set; } = DefaultReferenceSets;

    /// <summary>`eval kpi-reference --limit=N`：每个集只算前 N 条（0 = 全部）。</summary>
    public int Limit { get; private set; }

    /// <summary>`eval kpi-reference --require-full`：有被跳过的 parse 时退出码 1（默认只报不判）。</summary>
    public bool RequireFull { get; private set; }

    /// <summary>`--sets` 是否被显式给过：`eval kpi-thresholds` 不给时用汇总里的全部集。</summary>
    public bool SetsSpecified { get; private set; }

    /// <summary>`eval kpi-thresholds --summary=<path>`：输入参考侧汇总（必填）。</summary>
    public string? SummaryPath { get; private set; }

    /// <summary>`eval kpi-thresholds --version=7.5`：只用于文件名与 JSON 的 `gameVersion`（必填）。</summary>
    public string? ThresholdVersion { get; private set; }

    /// <summary>`eval kpi-thresholds --generated-on=YYYY-MM-DD`：生成日期（必填，不读墙钟）。</summary>
    public string? GeneratedOn { get; private set; }

    /// <summary>`eval kpi-thresholds --config-out=<path>`：进 git 的镜像路径。</summary>
    public string? ConfigOutPath { get; private set; }

    /// <summary>`eval kpi-thresholds --fight-map=set=fight,...`：集 → 副本 id；null = 计算器的默认表。</summary>
    public IReadOnlyDictionary<string, string>? FightMap { get; private set; }

    /// <summary>`eval kpi --thresholds=<path>`：只读比较用的门槛文件；null = 按 `config/thresholds-*.json` 发现。</summary>
    public string? ThresholdsPath { get; private set; }

    /// <summary>`eval kpi --fail-on-regression`：任一回归 → 退出码 1（默认只读，退出 0）。</summary>
    public bool FailOnRegression { get; private set; }

    /// <summary>`eval kpi --audit-warn`：>5 % 偏差的 ledger 检查降级为只提示；提交前必须不带它跑一次。</summary>
    public bool AuditWarnOnly { get; private set; }

    /// <summary>`eval kpi --fight=lindwurm|m1s|m2s`：只跑参考套件里的那一场；提交前必须跑全量。</summary>
    public string? FightName { get; private set; }

    private static readonly string[] DefaultReferenceSets = ["reference", "reference-101", "reference-102"];

    /// <summary>`--proc-script`：运气脚本来源。`fflogs-benchmark` 收 `derived|off|路径|目录`；`eval` 只收路径或 `off`。</summary>
    public string? ProcScriptPath { get; private set; }

    /// <summary>`--fail-below=<score>`：`eval` 的可选门，分数严格小于它 → 退出码 1；null = 不判。</summary>
    public double? FailBelow { get; private set; }

    /// <summary>`--worst-weight`：`eval --suite=` 尾部读数里 worst 的权重；只影响打印，不改判优。</summary>
    public double WorstWeight { get; private set; } = SuiteTailScore.DefaultWorstWeight;

    /// <summary>`--stdev-weight`：尾部读数里方差惩罚的权重；只影响打印。</summary>
    public double StdevWeight { get; private set; } = SuiteTailScore.DefaultStdevWeight;

    /// <summary>`--worst-weight` / `--stdev-weight` 是否被显式给过（只服务"别的子命令不许带"这条门）。</summary>
    public bool TailWeightsGiven { get; private set; }

    /// <summary>`--fail-on-floors`：让 `eval` 的硬下限门真的咬人（默认关 = advisory，退出码只看 `--fail-below`）。</summary>
    public bool FailOnFloors { get; private set; }

    /// <summary>`--in`：FFLogs v2 下载目录或参考序列输入目录。</summary>
    public string? InputPath { get; private set; }

    /// <summary>`--axis`：`fflogs-benchmark` 用的 boss 轴 id（默认 `lindwurm`）。</summary>
    public string? AxisName { get; private set; }

    /// <summary>命令行回显（报告用；原文，含子命令）。</summary>
    public string CommandLine { get; private set; } = string.Empty;

    /// <summary>`--verify`：只用来给旧命令行一句"这个子命令没了"（`Program` 里统一判 2）。</summary>
    public bool VerifyDecisions { get; private set; }

    /// <summary>`--regret=N`：同上，只做参数解析与报错；0 = 没给。</summary>
    public int RegretLimit { get; private set; }

    public bool LockBurst { get; private set; }
    public bool LockDot { get; private set; }
    public string? BanKeys { get; private set; }

    /// <summary>允许用未校准的机制 profile 跑；当前只有研究 profile。</summary>
    public bool AllowResearch { get; private set; }

    /// <summary>AoE 口径（`--aoe=single|excluded`）：excluded 是旧 π₀ 排除口径，只用于复现旧读数。</summary>
    public AoeHandling Aoe { get; private set; } = AoeHandling.SingleTargetUniform;

    /// <summary>这一场的时间轴（`--schedule=free|demo|immune|mix1..mix8|<boss-id>`）。</summary>
    public FightSchedule Schedule { get; private set; } = FightSchedules.Free;

    /// <summary>`--schedule` 的原始参数（null = 没给）。</summary>
    public string? ScheduleName { get; private set; }

    /// <summary>`--no-timeline`：把时间轴从策略的输入里拿掉（世界仍按它拦动作）。</summary>
    public bool NoTimeline { get; private set; }

    /// <summary>`--single-target`：评测用单目标视图，AI 帧里只保留当前目标为可选中敌对；世界结算不变。</summary>
    public bool SingleTarget { get; private set; }

    /// <summary>`--suite=train|heldout|selection|reference|death|phase`：跑整个场次族，报均值与跨度。</summary>
    public string? SuiteName { get; private set; }

    /// <summary>`--against=path`：配对比较用的另一份权重。</summary>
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
    private bool _episodeMsExplicit;

    /// <summary>显式给了非 free 的 `--schedule`：`ResolveScenarios` 据此放开控制场景钉死的 150 秒。</summary>
    private bool _scheduleExplicit;

    /// <summary>`--opener` 的原始取值（null = 没给，用默认的 `none`；生产不声明 plan）。</summary>
    public string? OpenerName { get; private set; }

    /// <summary>`--target-burst-gcd`：双团辅落第几拍这个期望（0 = 没给）；不请求固定序列。</summary>
    public byte TargetBurstGcd { get; private set; }

    /// <summary>`--party-shift-ms`：队友爆发窗与支援窗整体平移（正 = 更晚；0 = 没给）。</summary>
    public long PartyShiftMs { get; private set; }

    /// <summary>`--opener-potion=on|off`：起手这一段喝不喝药；null = 用策略默认。</summary>
    public bool? OpenerUsePotion { get; private set; }

    /// <summary>`--skill-speed=1000..1300`：复唱基准；null = 2500 ms。</summary>
    public uint? SkillSpeed { get; private set; }

    /// <summary>`--song-cycle-slack=0..5000`：歌轴切点提前量；null = 排班表原样。</summary>
    public long? SongCycleSlackMs { get; private set; }

    /// <summary>`--gcd-jitter-ms`：每格在基准复唱上加 0..N 毫秒；0 = 关。</summary>
    public int GcdJitterMs { get; private set; }

    /// <summary>`--lock-profile=default|stress` 的动画锁档位。</summary>
    public BardLockProfileKind LockProfile { get; private set; } = BardLockProfileKind.Default;

    /// <summary>`--soul=0|65|100` 的起手灵魂之声。</summary>
    public byte StartSoulVoice { get; private set; }

    /// <summary>`--rep=0|3` 的起手诗心层数。</summary>
    public byte StartRepertoire { get; private set; }

    /// <summary>`--codas=0..3` 的起手尾声层数（放浪神 / 贤者 / 军神 顺序填前 N 个槽）。</summary>
    public byte StartCodas { get; private set; }

    /// <summary>`--potion=off`：整场不喝药（与只压起手一段的 `--opener-potion` 不是同一个维度）。</summary>
    public bool SuppressPotion { get; private set; }

    /// <summary>`--rotation` 的原始取值（null = 没给，默认 AI）。</summary>
    public string? RotationName { get; private set; }

    /// <summary>`death-recovery --bosses=lindwurm,m1s,m2s`：boss 轴 id 列表（顺序 = 报告顺序）；空表当场抛。</summary>
    public IReadOnlyList<string>? BossList { get; private set; }

    /// <summary>`death-recovery --death-ms=8000`：死亡窗长度（毫秒），矩阵里每一格都用它。</summary>
    public int DeathWindowMs { get; private set; } = DeathRecoveryMatrix.DefaultDeathWindowMs;

    /// <summary>`death-recovery --matrix=default|extended`：轴集（见 <see cref="DeathRecoveryAxes"/>）。</summary>
    public string Matrix { get; private set; } = DeathRecoveryAxes.DefaultMatrix;

    /// <summary>按命令行给的限制参数决定跑哪几个场景；没给限制时按调用方的默认。</summary>
    public IReadOnlyList<EpisodeScenario> ResolveScenarios(bool allWhenUnspecified)
    {
        // 显式 --schedule（非 free）时，没自带时间轴的控制场景不再钉自己的时长，否则带窗口的轴
        // 永远被 Free 场景截在前 150 秒。训练路径不走这里（`EpisodeScenarios.Training` 自带时长）。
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
                    var partyShiftMs = CliOptionParsing.ParseInt(key, value);
                    options.PartyShiftMs = partyShiftMs;
                    options.Episode = options.Episode with { PartyShiftMs = partyShiftMs };
                    break;
                case "opener-potion":
                    var openerPotion = CliOptionParsing.ResolveToggle(key, value);
                    options.OpenerUsePotion = openerPotion;
                    options.Episode = options.Episode with { OpenerUsePotion = openerPotion };
                    break;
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
                    // 只改歌轴切点提前量；爆发网格仍跟队伍支援窗的 120 秒走。
                    var songCycleSlackMs = CliOptionParsing.ParseInt(key, value);
                    if (songCycleSlackMs is < 0 or > 5_000)
                        throw new ArgumentException("--song-cycle-slack must be within 0..5000.");
                    options.SongCycleSlackMs = songCycleSlackMs;
                    options.Episode = options.Episode with { SongCycleSlackMs = songCycleSlackMs };
                    break;
                case "gcd-jitter-ms":
                    var gcdJitterMs = CliOptionParsing.ParseInt(key, value);
                    if (gcdJitterMs < 0)
                        throw new ArgumentException("--gcd-jitter-ms must not be negative.");
                    options.GcdJitterMs = gcdJitterMs;
                    options.Episode = options.Episode with { GcdJitterMs = gcdJitterMs };
                    break;
                case "lock-profile":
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
                    // 0/65/100 覆盖 Apex Arrow（20）与 Blast Arrow（80）两个门槛。
                    var soul = CliOptionParsing.ParseInt(key, value);
                    if (soul is not (0 or 65 or 100))
                        throw new ArgumentException("--soul must be 0, 65, or 100.");
                    options.StartSoulVoice = (byte)soul;
                    options.Episode = options.Episode with { StartSoulVoice = (byte)soul };
                    break;
                case "rep":
                    // 0 = 空量谱；3 = 放浪神满层上限。
                    var repertoire = CliOptionParsing.ParseInt(key, value);
                    if (repertoire is not (0 or 3))
                        throw new ArgumentException("--rep must be 0 or 3.");
                    options.StartRepertoire = (byte)repertoire;
                    options.Episode = options.Episode with { StartRepertoire = (byte)repertoire };
                    break;
                case "codas":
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
                    // 显式给了非 free 的时间轴：控制场景不再钉 150 秒，时长由时间轴定。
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
                case "fail-on-floors": options.FailOnFloors = true; break;
                case "out": options.OutputPath = CliOptionParsing.Require(key, value); break;
                case "json": options.JsonPath = CliOptionParsing.Require(key, value); break;
                case "tag": options.Tag = CliOptionParsing.Require(key, value); break;
                case "sets":
                    options.Sets = CliOptionParsing.ParseSetList(CliOptionParsing.Require(key, value));
                    options.SetsSpecified = true;
                    break;
                case "limit": options.Limit = CliOptionParsing.ParseInt(key, value); break;
                case "require-full": options.RequireFull = true; break;
                case "summary": options.SummaryPath = CliOptionParsing.Require(key, value); break;
                case "version": options.ThresholdVersion = CliOptionParsing.Require(key, value); break;
                case "generated-on": options.GeneratedOn = CliOptionParsing.Require(key, value); break;
                case "config-out": options.ConfigOutPath = CliOptionParsing.Require(key, value); break;
                case "fight-map": options.FightMap = CliOptionParsing.ParseFightMap(CliOptionParsing.Require(key, value)); break;
                case "thresholds": options.ThresholdsPath = CliOptionParsing.Require(key, value); break;
                case "fail-on-regression": options.FailOnRegression = true; break;
                case "audit-warn": options.AuditWarnOnly = true; break;
                case "in": options.InputPath = CliOptionParsing.Require(key, value); break;
                case "axis": options.AxisName = CliOptionParsing.Require(key, value); break;
                case "verify": options.VerifyDecisions = true; break;
                case "regret": options.RegretLimit = CliOptionParsing.ParseInt(key, value); break;
                case "lock-burst": options.LockBurst = true; break;
                case "lock-dot": options.LockDot = true; break;
                case "ban": options.BanKeys = CliOptionParsing.Require(key, value); break;
                case "allow-research": options.AllowResearch = true; break;
                case "kpi":
                    // 打开只读 KPI 采样（`EpisodeOptions.CollectKpi`）；关闭时读数逐位不变。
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
                case "lookahead":
                {
                    // 前瞻只剩单通道：`beam` 仍接受（旧脚本兼容），其它值一律抛，不静默回落。
                    var lookaheadName = CliOptionParsing.Require(key, value).Trim();
                    if (!string.Equals(lookaheadName, "beam", StringComparison.OrdinalIgnoreCase))
                        throw new NotSupportedException($"不支持：--lookahead={lookaheadName}；只剩 beam 一条通道。");
                    break;
                }
                case "song-plan":
                    // 只剩一个含义：复活后要不要主动续歌（`BardSongPlan`）。
                    options.Episode = options.Episode with { SongPlan = CliOptionParsing.ResolveSongPlan(CliOptionParsing.Require(key, value)) };
                    break;
                case "seeds":
                {
                    var range = CliOptionParsing.Require(key, value).Split(':');
                    if (range.Length != 2 || !int.TryParse(range[0], out var seedFrom) || !int.TryParse(range[1], out var seedTo))
                        throw new ArgumentException("--seeds must be written as from:to.");
                    options.SeedFrom = seedFrom;
                    options.SeedTo = seedTo;
                    break;
                }
                case "bosses": options.BossList = CliOptionParsing.ParseBossList(CliOptionParsing.Require(key, value)); break;
                case "death-ms": options.DeathWindowMs = CliOptionParsing.ParseInt(key, value); break;
                case "matrix":
                    var matrix = CliOptionParsing.Require(key, value);
                    if (!DeathRecoveryAxes.IsKnown(matrix))
                        throw new ArgumentException(
                            $"--matrix expects {DeathRecoveryAxes.DefaultMatrix}|{DeathRecoveryAxes.ExtendedMatrix}.");
                    options.Matrix = matrix;
                    break;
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
        if (options.Limit < 0)
            throw new ArgumentException("--limit must not be negative (0 = all).");
        if (options.RegretLimit < 0)
            throw new ArgumentException("--regret must not be negative (0 = off).");

        // 时间轴在最后统一解析：`--episode-ms` 没给时按它推一个够用的长度，否则十分钟的战斗只跑前
        // 120 秒。boss 轴是 `Schedules/*.json` 数据文件，解析名字之前先注册（加载是幂等的）。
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
            // 显式 `--episode-ms` 才盖过场景自带的时长（free 今天钉 150000 ms）。
            DurationOverride = options._episodeMsExplicit,
        };
        return options;
    }
}
