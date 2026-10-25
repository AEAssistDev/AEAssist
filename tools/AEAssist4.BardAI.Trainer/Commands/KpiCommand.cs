namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval kpi` 子命令：按请求的场景各跑一场 AI episode（强制 <see cref="EpisodeOptions.CollectKpi"/>），
/// 用 <see cref="BardKpiCalculator"/> 算五原则 KPI 表并打印；给了 <c>--json=path</c> 时再落一份
/// 契约 JSON（<see cref="BardKpiJson"/>）。手写对照臂没有策略估值口径、采不到 KPI，直接拒绝；
/// <c>--fail-below</c> 不属于本命令（A7 才加 <c>--fail-on-regression</c>）。退出码恒 0。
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

        // `--fail-below` 是 eval 的分数门；KPI 的门是另一套（A7 的 --fail-on-regression），
        // 收下这个开关会让人以为门生效了。
        if (options.FailBelow is not null)
            throw new ArgumentException("--fail-below is not supported by eval kpi (gates arrive with A7).");

        var procScript = GenomeLoader.LoadProcScript(options);
        GenomeLoader.ReportProcScript(options, procScript);
        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        var episode = GenomeLoader.WithProcScript(options.Episode, procScript) with { CollectKpi = true };
        // `--suite` 与 `eval` 共用同一份场次映射；不给时按场景/限制参数走 `ResolveScenarios`。
        var scenarios = options.SuiteName is { } suiteName
            ? EvalCommand.ResolveSuite(options, suiteName)
            : options.ResolveScenarios(allWhenUnspecified: true).ToArray();

        var reports = new List<BardKpiReport>(scenarios.Length);
        foreach (var scenario in scenarios)
        {
            var result = EpisodeEvaluation.Evaluate(weights, episode, scenario);
            var report = BardKpiCalculator.Calculate(BardKpiInput.From(scenario, result));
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

        return 0;
    }
}
