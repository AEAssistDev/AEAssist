using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

// 命令面：`Program.Main` 在分发任何子命令之前先调 `CliOptions.Parse`，所以这一份是**所有**子命令
// 共用的参数面；单命令私有的开关形状（`--bosses` / `--seeds`）也在这里解析，
// 它们只被 `Parse` 调用，散进各命令只会把同一张 switch 拆成几份。

/// <summary>命令行参数。坏值当场抛，不静默退回默认值。</summary>
internal sealed class CliOptions
{
    public int Generations { get; private set; } = 200;
    public int Population { get; private set; } = 24;
    public float Sigma { get; private set; } = 0.05f;
    public float Lr { get; private set; } = 0.05f;

    public int Seed { get; private set; } = 12_345;
    public int Threads { get; private set; } = Environment.ProcessorCount;
    public int LogEvery { get; private set; } = 1;
    public int Repeats { get; private set; } = 1;
    // **默认不请求起手 plan**（P2.1，2026-11-05）：生产包 `BardAiRotationEntry` 已经没有
    // `.Plans(...)`，起手与预拉都由规划器自己签（`PlanFirstIntentToken.IsPrePull`）。
    // 训练器里再钉一份 45 秒写死序列，量的就不是出厂策略：实测 lindwurm 上它把
    // `dot-clip-per-min` 从 10.7 秒/分顶到 16.95（单条 `caustic-bite` 12.64 vs 参考 10.67），
    // 那 5 秒/分的差全是 plan 第 04 步在 3.8 秒时重铺毒咬、把还剩 42.5 秒的那跳顶掉。
    // 要量固定起手仍然显式写 `--opener=3g100`。
    public EpisodeOptions Episode { get; private set; } = new(150_000, 100, 2);
    public string? WeightsPath { get; private set; }
    public string? OutputPath { get; private set; }

    /// <summary>
    /// `plan-model-reading --model=path`：要量的候选价值模型产物。
    ///
    /// <para>
    /// 只有那条命令读它：**其它命令都不装模型**。理由不是省事——训练/评估/基准的读数要与历史
    /// 逐位可比，而 `ValueModel` 一旦非 null 就换掉了 <c>EstimateReturnToGo</c> 那一支，
    /// 读数会整体平移。要测装了模型之后打多少，就显式跑那条命令。
    /// </para>
    /// </summary>
    public string? ModelPath { get; private set; }

    /// <summary>`eval kpi --json=path`：契约 JSON 的落盘路径（不给时只打印控制台表）。</summary>
    public string? JsonPath { get; private set; }

    /// <summary>`eval kpi --tag=name`：写进 JSON 顶层 <c>tag</c> 的基线轮次标签（默认空串）。</summary>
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

    private static readonly string[] DefaultReferenceSets = ["reference", "reference-101", "reference-102"];

    /// <summary>
    /// `--proc-script`：运气脚本的来源。`fflogs-benchmark` 收 `derived`（默认，逐 parse 从记录推）/ `off` /
    /// 显式 JSON 路径；`eval` 只收路径或 `off`（没有记录序列可推）。见 `ProcScriptDeriver`。
    /// </summary>
    public string? ProcScriptPath { get; private set; }

    /// <summary>
    /// `--fail-below=<score>`：`eval` 的**可选门**。报完分数之后判，分数严格小于它 → 退出码 1
    /// （相等通过）；null = 没给，`eval` 仍恒返回 0。其它子命令不收它（`Main` 里当场抛）。
    /// </summary>
    public double? FailBelow { get; private set; }

    /// <summary>`--in`：FFLogs v2 下载目录或参考序列输入目录。</summary>
    public string? InputPath { get; private set; }

    /// <summary>`--axis`：`fflogs-benchmark` 用的 boss 轴 id（默认 `lindwurm`；与 `--schedule` 分开，不动既有命令）。</summary>
    public string? AxisName { get; private set; }

    /// <summary>命令行回显（`death-recovery` / `ogcd-loss` 的报告用；原文，含子命令）。</summary>
    public string CommandLine { get; private set; } = string.Empty;

    /// <summary>`eval ceiling --fights=free,lindwurm`：要测的 Selection 场景（默认计划写死的两场）。</summary>
    public IReadOnlyList<string> CeilingFights { get; private set; } = CeilingCommand.DefaultFights;

    /// <summary>`eval ceiling --decisions=N`：每场最多取前 N 个决策点（null = 全部）。</summary>
    public int? DecisionLimit { get; private set; }

    /// <summary>`eval ceiling --subsample=0.25`：D0b 的决策点子样比例（默认 25 %）。</summary>
    public double CeilingSubsample { get; private set; } = 0.25d;

    /// <summary>`eval ceiling --workers=N`：并行跑候选续跑的 worker 数（默认 min(8, 逻辑核数)）。</summary>
    public int CeilingWorkers { get; private set; } = Math.Min(8, Environment.ProcessorCount);

    /// <summary>`--workers` 是否被显式给过：`eval structure` 没给时按满核跑（配对样本之间互相独立）。</summary>
    public bool WorkersSpecified { get; private set; }

    /// <summary>`eval decisions --verify`：同一条 parse 重放两次，比对 JSONL 全文与 10 帧抽样（D1 的门）。</summary>
    public bool VerifyDecisions { get; private set; }

    /// <summary>
    /// `eval decisions --regret=N`：每条 parse 最多对 N 个不一致决策点算后悔（D2；0 = 不算）。
    /// 抽样是确定性的等距抽样，报告里写明 n 与抽样规则。
    /// </summary>
    public int RegretLimit { get; private set; }

    /// <summary>
    /// `eval siblings` 的续跑视界（毫秒，0 = 用命令自己的缺省）。
    ///
    /// <para>
    /// 它存在的理由是一条实测：60 秒视界 + 8 个动作的 oracle 在交战夹具上
    /// **每一条候选都撞满节点预算**（expanded=150 009、BudgetReached=true、OptimalityProven=false）。
    /// 于是"教师值"根本不是最优值，只是一个被剪断的最优候选，贪心续跑超过它成了常态。
    /// 要让读数有意义，必须能把视界缩到 oracle 真能证明最优的那一档，并且**把证明状态印出来**。
    /// </para>
    /// </summary>
    public int SiblingHorizonMs { get; private set; }

    /// <summary>`eval siblings` 的 oracle 节点预算（0 = 用命令自己的缺省）。</summary>
    public int OracleBudget { get; private set; }

    /// <summary>`eval siblings` 的 oracle 动作数上限（0 = 用命令自己的缺省）。</summary>
    public int OracleActions { get; private set; }

    /// <summary>`eval siblings` 的 oracle 等待数上限（0 = 用命令自己的缺省）。</summary>
    public int OracleWaits { get; private set; }

    /// <summary>
    /// `eval deviants` 每条轨迹最多采多少个决策点（0 = 用命令自己的缺省 40）。
    ///
    /// <para>
    /// 存在的理由是可重复：决策点越多，一条轨迹上的局面越接近相邻帧的重复，
    /// 而"同一个错误被数十遍"会把错误清单的排序变成采样密度的排序。
    /// </para>
    /// </summary>
    public int DeviantPoints { get; private set; }

    /// <summary>
    /// `eval deviants --pairs`：除了错误清单，还把每个决策点的**全部候选读数**落进 `--json`。
    ///
    /// <para>
    /// 错误清单只留"闭式挑错的那一行"，对训练没有用——训练要的是同一父状态下**所有**候选的
    /// 实测回报，这样才有组内可比性（同父成对）。不开这个开关就维持旧输出与旧文件大小。
    /// </para>
    /// </summary>
    public bool DeviantPairs { get; private set; }

    /// <summary>
    /// `eval deviants --search-continuation`：续跑改用生产的截止期搜索，而不是单步贪心。
    ///
    /// <para>
    /// 成对标签的全部意义是"如果我这一发这么打，后面按生产策略走能得多少"。单步贪心
    /// （<c>PlanGreedyRollout.TryChoose</c>）与生产（<c>PlanDeadlineSearch.Run</c>）**不是同一个策略**：
    /// 贪心只看一步加尾项估值，实测它从不唱歌、从不用 barrage/碎心箭，于是"强制这一发"
    /// 会把这些动作的全部未来价值都记成收益——标签因此偏向策略本来就不用的动作。
    /// 这个开关把续跑换成与 <c>BardPlannerBridge</c> 同一条装配（同一视界、同一节点预算），
    /// 让"后面按生产策略走"这句话字面成立。代价是每一步都要搜一次，采样慢一到两个数量级。
    /// </para>
    /// </summary>
    public bool DeviantSearchContinuation { get; private set; }

    /// <summary>`eval fit-candidates --lambda=`：候选级线性打分器的 L2 强度。</summary>
    public float CandidateFitLambda { get; private set; }

    /// <summary>`eval fit-candidates --split-seed=`：小于它的种子进训练段，其余留出。</summary>
    public int CandidateFitSplitSeed { get; private set; }

    public string? ExportPath { get; private set; }
    public bool LockBurst { get; private set; }
    public bool LockDot { get; private set; }
    public string? BanKeys { get; private set; }

    /// <summary>允许用未校准的机制 profile 跑；当前只有研究 profile，所以每个子命令都要显式带它。</summary>
    public bool AllowResearch { get; private set; }

    /// <summary>AoE 口径（`--aoe=single|excluded`，默认 single：AoE 按单体结算并进入候选域；excluded 为旧 π₀ 排除口径，用于复现旧读数）。</summary>
    public AoeHandling Aoe { get; private set; } = AoeHandling.SingleTargetUniform;

    /// <summary>P2 标签目录（`--labels=`，只被 `eval p2-train` 消费；不给时用 LearnedPolicyConstants.LabelsDirectory）。</summary>
    public string? LabelsPath { get; private set; }

    /// <summary>这一场的时间轴（`--schedule=free|demo|immune|mix1..mix8|<boss-id>`；boss-id 是 `Schedules/*.json` 的 id）。</summary>
    public FightSchedule Schedule { get; private set; } = FightSchedules.Free;

    /// <summary>`--schedule` 的原始参数（null = 没给）。</summary>
    public string? ScheduleName { get; private set; }

    /// <summary>`--no-timeline`：把时间轴从策略的输入里拿掉（世界仍然按它拦动作）。</summary>
    public bool NoTimeline { get; private set; }

    /// <summary>`--suite=train|heldout|selection|reference|death`：跑整个场次族，报均值与跨度（不跑单个 `--schedule`）。</summary>
    public string? SuiteName { get; private set; }

    /// <summary>`--against=path`：配对比较用的另一份权重（同一批场次、同一顺序）。</summary>
    public string? AgainstPath { get; private set; }

    /// <summary>`--split`：seed 的分区；给了就要求与 seed 的实际分区一致。</summary>
    public string? SplitName { get; private set; }

    /// <summary>`--trace-jsonl`：单场轨迹落盘路径（一行一条记录）。</summary>
    public string? TraceJsonlPath { get; private set; }

    /// <summary>`--lead-time`：打印 B4 提交提前量表（默认关，关闭时输出逐字节不变）。</summary>
    public bool LeadTime { get; private set; }

    /// <summary>`--lead-time-json=path`：B4 报告的落盘路径；null = `artifacts/reports/lead-time/&lt;scope&gt;.json`。</summary>
    public string? LeadTimeJsonPath { get; private set; }

    /// <summary>`--bootstrap`：同一批 seed 上的配对差值做置信区间。</summary>
    public bool Bootstrap { get; private set; }

    /// <summary>
    /// `train --perturb=<seed>`（C5）：训练侧世界扰动的固定种子；null = 关（默认）。
    /// 只由 `train` 消费；`Program.Main` 对其它子命令直接退出码 2（评估路径永不扰动）。
    /// </summary>
    public int? PerturbSeed { get; private set; }

    /// <summary>
    /// `--ruler=off|<from>:<to>`：**每代选优的配对尺子**（默认 `0:40` = 40 个 training seed）。
    /// 每代在**同一批 seed** 上把"这一代最好的候选"与"现任"各跑一遍，只有差值的 95% 下界 > 0
    /// 才换现任（`tools/AEAssist4.BardAI.Trainer/AGENTS.md` 的 P0.2）。
    /// </summary>
    public string Ruler { get; private set; } = "0:40";

    /// <summary>
    /// `--sigma-scale=off|auto|<path>`：每维步长（P2，见 <see cref="SigmaScale"/>）。`off`（默认）=
    /// 各向同性，与 P2 之前逐位相同；`auto` = 现量 10 维基因组敏感度并缓存到 `SigmaScale.DefaultPath`；
    /// 其余取值当缓存路径读（不测量）。
    /// </summary>
    public string SigmaScale { get; private set; } = "off";

    /// <summary>`--seeds=from:to`：连续 seed 区间（`to` 不含）。</summary>
    public int? SeedFrom { get; private set; }

    /// <summary>`--seeds=from:to` 的上界（不含）。</summary>
    public int? SeedTo { get; private set; }

    /// <summary>`--episode-ms` 是否被显式给过：没给时按时间轴推一个够用的长度。</summary>
    public bool EpisodeMsExplicit => _episodeMsExplicit;

    private bool _episodeMsExplicit;

    // 显式给了非 free 的 `--schedule`：`ResolveScenarios` 据此放开控制场景钉死的 150 秒。
    private bool _scheduleExplicit;

    /// <summary>`--opener` 的原始取值（null = 没给，用生产默认的 3G100）。</summary>
    public string? OpenerName { get; private set; }

    /// <summary>`--rotation` 的原始取值（null = 没给，默认 AI）。</summary>
    public string? RotationName { get; private set; }

    /// <summary>只用正常场景训练（第二阶段的"把木桩上限再往上推一点"）。</summary>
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

    /// <summary>`ogcd-loss --targets=1|2`：这一场用几个目标（默认 1）。2 = 两个对称 focus。</summary>
    public int OgcdLossTargets { get; private set; } = 1;

    /// <summary>按命令行给的限制参数决定跑哪几个场景；没给限制时按调用方的默认。</summary>
    public IReadOnlyList<EpisodeScenario> ResolveScenarios(bool allWhenUnspecified)
    {
        // 显式 --schedule（非 free）时，**没自带时间轴**的控制场景不再钉自己的时长——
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
                case "generations": options.Generations = CliOptionParsing.ParseInt(key, value); break;
                case "population": options.Population = CliOptionParsing.ParseInt(key, value); break;
                case "sigma": options.Sigma = CliOptionParsing.ParseFloat(key, value); break;
                case "lr": options.Lr = CliOptionParsing.ParseFloat(key, value); break;
                case "seed": options.Seed = CliOptionParsing.ParseInt(key, value); break;
                case "perturb":
                    // C5：训练期扰动的固定种子（不是 ES 的 --seed）。合法性由 `Program.Main` 按命令判。
                    options.PerturbSeed = CliOptionParsing.ParseInt(key, value);
                    options.Episode = options.Episode with { PerturbSeed = options.PerturbSeed };
                    break;
                case "threads": options.Threads = CliOptionParsing.ParseInt(key, value); break;
                case "log-every": options.LogEvery = CliOptionParsing.ParseInt(key, value); break;
                case "repeats": options.Repeats = CliOptionParsing.ParseInt(key, value); break;
                case "opener":
                    var openerName = CliOptionParsing.Require(key, value).Trim().ToLowerInvariant();
                    options.OpenerName = openerName;
                    options.Episode = options.Episode with { OpenerPlanKey = CliOptionParsing.ResolveOpener(openerName) };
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
                    // 显式给了**非 free** 的时间轴：控制场景不再钉 150 秒木桩时长，
                    // 时长由时间轴定（否则带窗口的轴永远被 `EpisodeScenario.Free` 截在前 150 秒）。
                    options._scheduleExplicit = options.ScheduleName.Trim().ToLowerInvariant()
                        is not ("" or "free" or "none");
                    break;
                case "step-ms": options.Episode = options.Episode with { StepMs = CliOptionParsing.ParseInt(key, value) }; break;
                case "evals": options.Episode = options.Episode with { EvaluationsPerStep = CliOptionParsing.ParseInt(key, value) }; break;
                case "weights": options.WeightsPath = CliOptionParsing.Require(key, value); break;
                case "model": options.ModelPath = CliOptionParsing.Require(key, value); break;
                case "proc-script": options.ProcScriptPath = CliOptionParsing.Require(key, value); break;
                case "fail-below": options.FailBelow = CliOptionParsing.ParseDouble(key, value); break;
                case "out": options.OutputPath = CliOptionParsing.Require(key, value); break;
                // eval kpi：契约 JSON 路径 + 基线轮次标签（只被 KpiCommand 消费）。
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
                // eval kpi 的 A7 门：只读比较用的门槛 + 回归判红开关。
                case "thresholds": options.ThresholdsPath = CliOptionParsing.Require(key, value); break;
                case "fail-on-regression": options.FailOnRegression = true; break;
                case "in": options.InputPath = CliOptionParsing.Require(key, value); break;
                case "axis": options.AxisName = CliOptionParsing.Require(key, value); break;
                // eval ceiling：D0 的 fight 列表 / 决策点上 cap / 子样比例 / worker 数。
                case "fights": options.CeilingFights = ParseFightList(key, value); break;
                case "decisions": options.DecisionLimit = CliOptionParsing.ParseInt(key, value); break;
                case "subsample": options.CeilingSubsample = CliOptionParsing.ParseDouble(key, value); break;
                case "workers":
                    options.CeilingWorkers = CliOptionParsing.ParseInt(key, value);
                    options.WorkersSpecified = true;
                    break;
                // eval decisions：两跑逐字节校验 + D2 的后悔评估上限。
                case "verify": options.VerifyDecisions = true; break;
                case "regret": options.RegretLimit = CliOptionParsing.ParseInt(key, value); break;
                // eval siblings：视界与 oracle 预算。两个都要能从命令行改，
                // 否则"oracle 到底证没证明最优"就只能靠改代码去试。
                case "horizon": options.SiblingHorizonMs = CliOptionParsing.ParseInt(key, value); break;
                case "oracle-budget": options.OracleBudget = CliOptionParsing.ParseInt(key, value); break;
                case "oracle-actions": options.OracleActions = CliOptionParsing.ParseInt(key, value); break;
                case "oracle-waits": options.OracleWaits = CliOptionParsing.ParseInt(key, value); break;
                // eval deviants：每条轨迹采多少个决策点。
                case "points": options.DeviantPoints = CliOptionParsing.ParseInt(key, value); break;
                // eval deviants：把全部候选读数（同父成对）也落进 --json，供候选级训练。
                case "pairs": options.DeviantPairs = true; break;
                case "search-continuation": options.DeviantSearchContinuation = true; break;
                // eval fit-candidates：L2 强度与训练/留出分段。
                // 名字**不能**叫 `--lambda`：那个键是 S3b 的墓碑（下面会抛 NotSupportedException），
                // 复活它会悄悄改变"这个开关被删除过"的语义。
                case "l2": options.CandidateFitLambda = (float)CliOptionParsing.ParseDouble(key, value); break;
                case "split-seed": options.CandidateFitSplitSeed = CliOptionParsing.ParseInt(key, value); break;
                case "export": options.ExportPath = CliOptionParsing.Require(key, value); break;
                case "lock-burst": options.LockBurst = true; break;
                case "lock-dot": options.LockDot = true; break;
                case "ban": options.BanKeys = CliOptionParsing.Require(key, value); break;
                case "allow-research": options.AllowResearch = true; break;
                case "kpi":
                    // A2：打开只读 KPI 采样（`EpisodeOptions.CollectKpi`）。默认关，关掉时读数逐位不变。
                    options.Episode = options.Episode with { CollectKpi = true };
                    break;
                case "no-timeline": options.NoTimeline = true; break;
                case "suite": options.SuiteName = CliOptionParsing.Require(key, value); break;
                case "against": options.AgainstPath = CliOptionParsing.Require(key, value); break;
                case "split": options.SplitName = CliOptionParsing.Require(key, value); break;
                case "trace-jsonl": options.TraceJsonlPath = CliOptionParsing.Require(key, value); break;
            case "lead-time": options.LeadTime = true; break;
            case "lead-time-json": options.LeadTimeJsonPath = CliOptionParsing.Require(key, value); break;
                case "bootstrap": options.Bootstrap = true; break;
                case "ruler": options.Ruler = CliOptionParsing.Require(key, value); break;
                case "sigma-scale": options.SigmaScale = CliOptionParsing.Require(key, value).Trim(); break;
                case "plans":
                    // P4 的 plan 层已整目录删除（X0）：包里没有这层，训练器也不再能打开它。
                    throw new NotSupportedException(
                        "--plans was removed in X0; the plan layer no longer exists.");
                case "windows":
                case "arms":
                case "beam":
                case "candidates":
                case "parses":
                    // X2：这几个开关只服务已删除的 dot-timing / window-order 实验，没有替代语义。
                    throw new NotSupportedException(
                        $"已删除 X2：--{key} 只服务已删除的 dot-timing / window-order 实验。");
                case "gcd-arbitration":
                    // W1 的 GCD 仲裁臂随 plan 层一起删除（X0）。
                    throw new NotSupportedException(
                        "--gcd-arbitration was removed in X0 together with the plan layer.");
                case "dot-pricing":
                    // W1 的 DoT 定价 A/B 臂已删除（A8b-2）：三条 DoT 恒按倍率快照口径定价。
                    throw new NotSupportedException(
                        "--dot-pricing was removed in A8b-2; DoT pricing is always the snapshot basis.");
                case "legacy-pad":
                    // 旧填充臂（A8b-4 之前的占位/补齐路径）已删除；文档把它列在"已删除的开关"里，
                    // 这里补上墓碑，免得它落到 `Unknown option`（两者都退出 2，但文案不同）。
                    throw new NotSupportedException(
                        "--legacy-pad was removed in A8b-4; no padding arm exists.");
                case "party-buffs":
                case "party-buffs-quantile":
                    // C3 的逐 parse 相位在 2026-10-26 撤销：队友 buff 只剩世界那份固定窗。
                    // 留墓碑是为了让旧命令行的报错说出原因，而不是只回一句 `Unknown option`。
                    throw new NotSupportedException(
                        $"--{key} was removed on 2026-10-26: party buffs are one uniform fixed window "
                        + "(SimulatedPartySpec.Default, [5 s, 25 s) x1.15); see negative-results section 18.");
                case "lookahead":
                {
                    // P3 的前瞻臂已收成单通道（S3）：`beam` 仍接受（大小写不敏感）以便旧脚本不炸，
                    // 但它不再进 `EpisodeOptions`——发布包的 `BardLookaheadMode` 与 greedy 臂都已删除。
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
                    // P4b：束搜索的深度（GCD 槽数）。只在 --lookahead=beam 下有效。
                    options.Episode = options.Episode with { BeamDepth = CliOptionParsing.ParseInt(key, value) };
                    break;
                case "ogcd-per-slot":
                    // D6：每槽 oGCD 预算（出厂 2）。只改搜索展开面，不给时逐位不变。
                    options.Episode = options.Episode with { OgcdPerSlot = CliOptionParsing.ParseInt(key, value) };
                    break;
                case "gcd-branches":
                    // D6：GCD 分支上限（出厂 6）。结构动作永远并进候选，不占这个额度。
                    options.Episode = options.Episode with { GcdBranches = CliOptionParsing.ParseInt(key, value) };
                    break;
                case "candidate-prior":
                    // 候选级线性先验（`eval fit-candidates` 的产物）。装上之后桥会在每帧
                    // 用先验给候选域打分、领先超余量就替换方案首步；不装时行为逐位不变。
                    options.Episode = options.Episode with
                    {
                        CandidatePrior = LoadCandidatePrior(value)
                            ?? throw new ArgumentException($"--candidate-prior={value} is not a candidate prior fit."),
                    };
                    break;
                case "force-window-ms":
                    // 诊断（P2b-fix3）：把某一轮爆发窗钉死在指定绝对时刻。要 --allow-research。
                    if (!options.AllowResearch)
                        throw new ArgumentException("--force-window-ms needs --allow-research.");
                    options.Episode = options.Episode with { ForceWindowMs = CliOptionParsing.ParseInt(key, value) };
                    break;
                case "window-plan":
                    // P2b：开窗时机。auto（默认）= 由 BardWindowPlanner 算窗口起点；
                    // off = P3b（到期的爆发开关就交）。只在 --lookahead=beam 下有效。
                    options.Episode = options.Episode with { WindowPlan = CliOptionParsing.ResolveWindowPlan(CliOptionParsing.Require(key, value)) };
                    break;
                case "song-plan":
                    // B：歌轴。off（默认）= 只在没歌在唱时唱歌（与改造前逐位相同）；
                    // auto = 放浪神复唱就绪且规划窗落在覆盖范围内时重唱放浪神（可顶掉当前歌）。
                    // 只在 --lookahead=beam --window-plan=auto 下有效。
                    options.Episode = options.Episode with { SongPlan = CliOptionParsing.ResolveSongPlan(CliOptionParsing.Require(key, value)) };
                    break;
                case "ogcd-hold":
                    // C 的 oGCD 留已删除：B1b 起选法改成集合枚举，"留一发"由搜索分支回答（方案 §3.4）。
                    throw new NotSupportedException(
                        "--ogcd-hold was removed in B1b; oGCD sets are enumerated by the search.");
                case "ogcd-commit":
                    // B1c 的 oGCD 周期承诺已删除（S4）：B1d 实测它与关闭时 planned/recovered/replaced/lost
                    // 逐位相同，是冗余的执行通道——第二发由下一帧的正常选择提交。
                    throw new NotSupportedException(
                        $"已删除：S4，承诺是冗余通道；--ogcd-commit={value} 不再存在。"
                        + " The oGCD commitment channel was removed in S4.");
                case "terminal-value":
                    // P4a② 的学习版终端价值 V 已删除（S3b）：实测 −3.01 %（aggregate 28 723.04），
                    // 比 P2 之前更差，整条臂连同 `fit-terminal-value` 一起移除。
                    throw new NotSupportedException(
                        $"已删除 S3b：V 实测 −3.01 %（aggregate 28 723.04）；--terminal-value={value} 不再存在。"
                        + " The learned terminal value arm was removed in S3b.");
                case "lambda":
                    // `fit-terminal-value --lambda=` 随 S3b 一起删除（V 已不存在，没有拟合）。
                    throw new NotSupportedException(
                        $"已删除 S3b：V 实测 −3.01 %；--lambda={value} 只服务已删除的 fit-terminal-value。");
                case "beam-width":
                    // P4b：束搜索的束宽。只在 --lookahead=beam 下有效。
                    options.Episode = options.Episode with { BeamWidth = CliOptionParsing.ParseInt(key, value) };
                    break;
                case "policy":
                    // P2 的决策通道已删除（A8b-4）：只剩模型评分器一条通道。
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
                // P2.5 死亡矩阵 / P4 ogcd-loss 的 boss 列表；不给时各命令用自己的默认表。
                case "bosses": options.BossList = CliOptionParsing.ParseBossList(CliOptionParsing.Require(key, value)); break;
                case "death-ms": options.DeathWindowMs = CliOptionParsing.ParseInt(key, value); break;
                // P4 ogcd-loss：这一场用几个目标（1 默认；2 = 两个对称 focus）。
                case "targets": options.OgcdLossTargets = CliOptionParsing.ParseInt(key, value); break;
                // AoE 口径：single（默认，按单体结算并进候选）/ excluded（旧 π₀ 排除）。进程级静态值同步写入。
                // P2 标签目录：p2-train 从这里读 reference / reference-101 / reference-102 的 JSONL（不给时读原产物目录）。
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

        if (options.Population < 2 || options.Population % 2 != 0)
            throw new ArgumentException("--population must be even and at least 2.");
        if (options.DeathWindowMs <= 0)
            throw new ArgumentException("--death-ms must be positive.");
        if (options.OgcdLossTargets is not (1 or 2))
            throw new ArgumentException("--targets must be 1 or 2.");
        if (options.Limit < 0)
            throw new ArgumentException("--limit must not be negative (0 = all).");
        if (options.DecisionLimit is <= 0)
            throw new ArgumentException("--decisions must be at least 1.");
        if (!(options.CeilingSubsample > 0d) || options.CeilingSubsample > 1d)
            throw new ArgumentException("--subsample must be in (0, 1].");
        if (options.CeilingWorkers < 1)
            throw new ArgumentException("--workers must be at least 1.");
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
        // D6 的两个结构整数：oGCD 预算超过一个集合的缓冲容量只是越界，GCD 分支超过动作总数只是空转。
        if (options.Episode.OgcdPerSlot is < 1 or > BardSequenceSearch.MaxOgcdOptions)
            throw new ArgumentException(
                $"--ogcd-per-slot must be in [1, {BardSequenceSearch.MaxOgcdOptions}].");
        if (options.Episode.GcdBranches is < 1 || options.Episode.GcdBranches > BardActions.Count)
            throw new ArgumentException($"--gcd-branches must be in [1, {BardActions.Count}].");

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

    // `--candidate-prior=<json>`：读一份 `eval fit-candidates` 的产物。
    // 读不出（文件不存在 / 形状不对）时返回 null，由调用点抛——**绝不静默当成"没有先验"**，
    // 那会让一次"装了但没生效"的对照实验看起来像"装了但没差别"。
    private static BardCandidatePrior? LoadCandidatePrior(string? value)
    {
        var path = CliOptionParsing.Require("candidate-prior", value);
        if (!File.Exists(path))
            throw new FileNotFoundException($"--candidate-prior={path} does not exist.", path);
        return BardCandidatePrior.TryParse(File.ReadAllText(path));
    }
}
