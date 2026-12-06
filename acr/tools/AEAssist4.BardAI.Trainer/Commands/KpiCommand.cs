using System.Globalization;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval kpi` 子命令：按请求的场景各跑一场 AI episode（强制 <see cref="EpisodeOptions.CollectKpi"/>），
/// 用 <see cref="BardKpiCalculator"/> 算五原则 KPI 表并打印；给了 <c>--json=path</c> 时再落一份
/// 契约 JSON（<see cref="BardKpiJson"/>）。手写对照臂没有策略估值口径、采不到 KPI，直接拒绝；
/// <c>--fail-below</c> 不属于本命令。
///
/// KPI 只读门（可选）：<c>--thresholds=&lt;path&gt;</c> 只读比较（恒退出 0）；
/// 再加 <c>--fail-on-regression</c> 时任一回归退出 1。两个都不给时行为与没有门时逐位相同
/// （不读阈值、不打印门、退出 0）。
/// </summary>
internal static class KpiCommand
{
    internal static int Run(CliOptions options)
    {
        // KPI 采样由策略的观测层产出；手写臂没有这条观测面（KpiSamples = null），必须明确拒绝，
        // 不能让它跑出一份全 untested 的报告。
        if (string.Equals(options.RotationName, "handwritten", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "eval kpi needs the AI policy's valuation; --rotation=handwritten has no KPI observation.");
        }

        // `--fail-below` 是 eval 的分数门；KPI 的门是另一套（--fail-on-regression），
        // 收下这个开关会让人以为门生效了。
        if (options.FailBelow is not null)
            throw new ArgumentException("--fail-below is not supported by eval kpi (use --fail-on-regression).");

        // 需要门时先把阈值读进来——坏文件在跑任何 episode 之前就以退出码 2 结束。
        var thresholds = options.ThresholdsPath is not null || options.FailOnRegression
            ? KpiGateThresholdsFile.Load(options.ThresholdsPath)
            : null;

        var procScript = ProcScriptLoader.LoadProcScript(options);
        ProcScriptLoader.ReportProcScript(options, procScript);

        var episode = ProcScriptLoader.WithProcScript(options.Episode, procScript) with { CollectKpi = true };
        // `--suite` 与 `eval` 共用同一份场次映射；不给时按场景/限制参数走 `ResolveScenarios`。
        var scenarios = options.SuiteName is { } suiteName
            ? EvalCommand.ResolveSuite(options, suiteName)
            : options.ResolveScenarios(allWhenUnspecified: true).ToArray();
        if (options.FightName is { } fightName)
        {
            // 实验期的单副本迭代（`--fight=lindwurm`）：三场各跑一次约 3–4 分钟，
            // 只判一场能把一轮压到 1 分钟出头。名字必须与套件里的场景名逐字相同。
            var available = scenarios.Select(scenario => scenario.Name).ToArray();
            scenarios = scenarios.Where(scenario => scenario.Name == fightName).ToArray();
            if (scenarios.Length == 0)
            {
                throw new ArgumentException(
                    $"--fight '{fightName}' matched no scenario; available: {string.Join(", ", available)}");
            }
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"kpi policy scheduleHash={ScheduleFingerprint.ProductionDefault} "
            + $"profileHash={ProfileFingerprint.Default} "
            + $"songCutWeaveLeadMs={BardPolicyParameters.Default.SongCutWeaveLeadMs} "
            + $"burstStepSkipGraceMs={BardPolicyParameters.Default.BurstStepSkipGraceMs}"));
        // 场景之间互相独立：按索引并行评估，主线程按原顺序算表与打印，保证 100% 确定性。
        var workers = Math.Clamp(options.Threads, 1, Environment.ProcessorCount);
        var results = EpisodeEvaluation.EvaluateIndependent(episode, scenarios, workers);
        var reports = new List<BardKpiReport>(scenarios.Length);
        for (var index = 0; index < scenarios.Length; index++)
        {
            var report = BardKpiCalculator.Calculate(BardKpiInput.From(scenarios[index], results[index]));
            reports.Add(report);
            BardKpiTable.Print(report);
            Console.WriteLine();
        }

        if (options.JsonPath is { } jsonPath)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(jsonPath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(jsonPath, BardKpiJson.Build(reports, options.Tag ?? string.Empty));
            Console.WriteLine($"kpi-json={jsonPath}");
        }

        if (thresholds is null)
            return 0;

        var gateScenarios = new BardKpiGateScenario[scenarios.Length];
        for (var index = 0; index < scenarios.Length; index++)
            gateScenarios[index] = new BardKpiGateScenario(scenarios[index].Name, reports[index], scenarios[index].DotBlocked);

        // 门的退出码与偏差审计的退出码是两件事：门判"回归"，审计判"超过 5% 却没有解释"。
        // 两者都非 0 时以审计的 2 优先（那是流程错误，不是读数问题）。
        var gateCode = RunGate(gateScenarios, thresholds, options.FailOnRegression);
        var auditCode = RunDeviationAudit(gateScenarios, thresholds, options.AuditWarnOnly);
        return auditCode != 0 ? auditCode : gateCode;
    }

    /// <summary>
    /// 偏差审计（>5 % 必须逐条有ledger判定）：打印每一条，未登记的行让 `eval kpi` 判 2。
    /// `warnOnly`（`--audit-warn`）只提示不失败，给实验期用；提交前必须关掉。
    /// </summary>
    internal static int RunDeviationAudit(
        IReadOnlyList<BardKpiGateScenario> scenarios,
        BardThresholds thresholds,
        bool warnOnly,
        BardKpiDeviationLedger? ledger = null)
    {
        var rows = BardKpiDeviationAudit.Evaluate(scenarios, thresholds, ledger ?? BardKpiDeviationLedger.LoadDefault());
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            Console.WriteLine(row.ToLine());
            if (row.Note is { } note && !string.IsNullOrEmpty(note))
                Console.WriteLine($"deviation-note fight={row.Fight} metric={row.Metric} note={note}");
        }

        var unledgered = BardKpiDeviationAudit.Unledgered(rows);
        if (unledgered.Count == 0)
        {
            Console.WriteLine($"deviation-audit=ok rows={rows.Count}");
            return 0;
        }

        Console.Error.WriteLine(
            $"deviation-audit=unledgered rows={unledgered.Count}; add (fight, metric, verdict, note) to {BardKpiDeviationLedger.DefaultRelativePath}.");
        for (var index = 0; index < unledgered.Count; index++)
            Console.WriteLine(unledgered[index].ToLine());

        return warnOnly ? 0 : 2;
    }

    /// <summary>
    /// 门本体（可单独测）：比较 → 打印 → 退出码。`failOnRegression` 为假时只读：
    /// 有回归也返回 0（只报不判）。
    /// </summary>
    internal static int RunGate(
        IReadOnlyList<BardKpiGateScenario> scenarios,
        BardThresholds thresholds,
        bool failOnRegression)
    {
        var report = BardKpiGate.Evaluate(scenarios, thresholds);
        PrintGate(report, failOnRegression);
        return failOnRegression && report.HasRegression ? 1 : 0;
    }

    private static void PrintGate(BardKpiGateReport report, bool failOnRegression)
    {
        for (var index = 0; index < report.Rows.Count; index++)
        {
            var row = report.Rows[index];
            var line = string.Create(
                CultureInfo.InvariantCulture,
                $"gate {StatusToken(row.Status)} scenario={row.Scenario} metric={row.Id}");
            if (row.Action is { } action)
                line += string.Create(CultureInfo.InvariantCulture, $" action={action}");
            line += string.Create(CultureInfo.InvariantCulture, $" judge={row.Judge}");
            if (row.Ours is { } ours && row.R is { } reference)
            {
                line += string.Create(
                    CultureInfo.InvariantCulture,
                    $" ours={Number(ours)} r={Number(reference)} dir={row.Direction}");
            }

            if (row.Reason is { } reason)
                line += string.Create(CultureInfo.InvariantCulture, $" reason={reason}");
            Console.WriteLine(line);
        }

        // 计数按行：硬项与相对门槛各占一行（dot-uptime 会各出现一次）；missing 不并入 skip。
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"gate rows={report.Rows.Count} pass={report.Pass} below-mean={report.BelowMean} regression={report.Regression} skip={report.Skip} no-reference={report.NoReference} missing={report.Missing} mode={(failOnRegression ? "fail-on-regression" : "read-only")}"));

        if (report.Regression == 0)
            return;
        for (var index = 0; index < report.Rows.Count; index++)
        {
            var row = report.Rows[index];
            if (!string.Equals(row.Status, BardKpiGate.RegressionStatus, StringComparison.Ordinal))
                continue;
            var line = string.Create(
                CultureInfo.InvariantCulture,
                $"gate-regression: scenario={row.Scenario} metric={row.Id}");
            if (row.Action is { } action)
                line += string.Create(CultureInfo.InvariantCulture, $" action={action}");
            line += string.Create(
                CultureInfo.InvariantCulture,
                $" judge={row.Judge} ours={Number(row.Ours!.Value)} r={Number(row.R!.Value)} dir={row.Direction}");
            Console.WriteLine(line);
        }
    }

    private static string StatusToken(string status) => status switch
    {
        BardKpiGate.PassStatus => "PASS",
        BardKpiGate.BelowMeanStatus => "BELOW-MEAN",
        BardKpiGate.RegressionStatus => "REGRESSION",
        BardKpiGate.SkipStatus => "SKIP",
        BardKpiGate.NoReferenceStatus => "NO-REFERENCE",
        BardKpiGate.MissingStatus => "MISSING",
        _ => status.ToUpperInvariant(),
    };

    private static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
