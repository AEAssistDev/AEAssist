using System.Globalization;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze priority-facts`：打印并落盘「纯事实动作效果账」。
///
/// <para>
/// 用法：<c>analyze priority-facts [--out=artifacts/analysis/priority-facts.md]</c>。
/// 只读：不跑世界、不改策略数据。退出码：参数错误 / facts 缺行 / 写文件失败 → 2。
/// </para>
/// </summary>
internal static class PriorityFactsCommand
{
    /// <summary>默认落盘位置。</summary>
    public const string DefaultOutputPath = "artifacts/analysis/priority-facts.md";

    /// <summary>入口（args[0] = "analyze"，args[1] = "priority-facts"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        string? output;
        try
        {
            output = Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        ActionEffectModel model;
        IReadOnlyList<PriorityFactsRow> rows;
        try
        {
            model = ActionEffectModel.Build();
            rows = PriorityFactsTable.Build(model);
        }
        catch (InvalidDataException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        string path;
        try
        {
            path = RepositoryPath.Resolve(output ?? DefaultOutputPath);
            PriorityFactsMarkdown.Write(model, path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        Print(model, rows, path);
        return 0;
    }

    // 参数解析：只认 --out；未知选项、缺值都按用法错误处理（退出码 2）。
    private static string? Parse(string[] args)
    {
        string? output = null;
        for (var index = 2; index < args.Length; index++)
        {
            var argument = args[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"unexpected argument '{argument}'.");
            var separator = argument.IndexOf('=');
            var key = separator < 0 ? argument[2..] : argument[2..separator];
            var inline = separator < 0 ? null : argument[(separator + 1)..];
            switch (key)
            {
                case "out":
                    output = inline ?? NextValue(args, ref index, key);
                    break;
                default:
                    throw new ArgumentException($"Unknown option '--{key}'.");
            }
        }

        return output;
    }

    private static string NextValue(string[] args, ref int index, string key)
    {
        if (index + 1 >= args.Length)
            throw new ArgumentException($"--{key} requires a value.");
        return args[++index];
    }

    // 控制台摘要：英文，便于 CI 日志检索；完整表在 markdown 里。三段：效果账 / 折算率 / 静态投影。
    private static void Print(ActionEffectModel model, IReadOnlyList<PriorityFactsRow> rows, string path)
    {
        foreach (var action in model.Actions)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"effect key={action.Key} category={action.Category} base={action.BasePotency:0.#} "
                + $"grants=[{Grants(action)}] gauge=[{action.Resource}] consumes=[{List(action.Consumes)}] "
                + $"requirement={action.Requirement} tiers=[{Tiers(action)}] "
                + $"enabledBy=[{List(action.EnabledBy)}] enables=[{List(action.Enables)}] note={action.Note}"));
        }

        foreach (var row in rows.Where(row => row.BasePotency > 0))
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"rate key={row.Key} recastMs={row.RecastMs:0} rate={row.RecastRate:0.##} basis={row.RateBasis}"));
        }

        foreach (var row in rows.Where(row => row.BasePotency > 0))
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"projection key={row.Key} immediate={row.BasePotency:0.#} dotNew={row.DotNewPotency:0.#} "
                + $"dotRefreshOnly={row.DotRefreshOnlyPotency:0.#} application={row.ApplicationPotency:0.#}"));
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"facts rows={rows.Count} edges={model.Dependencies.Count} gaps={model.Gaps.Count} hash={GeneratedFacts.FactsHash}"));
        Console.WriteLine($"markdown={RepositoryPath.Display(path)}");
    }

    private static string Grants(ActionEffect action)
    {
        if (action.Grants.Count == 0)
            return "none";
        return string.Join(
            "; ",
            action.Grants.Select(grant => string.Create(
                CultureInfo.InvariantCulture,
                $"{grant.StatusId} {grant.DurationMs / 1000.0:0.#}s{(grant.RefreshOnly ? " refresh-only" : string.Empty)} {grant.Effect}")));
    }

    private static string Tiers(ActionEffect action)
    {
        if (action.Tiers.Count == 0)
            return "flat";
        return string.Join(
            ",",
            action.Tiers.Select(tier => tier.Condition.StartsWith("linear ", StringComparison.Ordinal)
                ? tier.Condition
                : string.Create(CultureInfo.InvariantCulture, $"{tier.Condition}={tier.Potency:0.#}")));
    }

    private static string List(IReadOnlyList<string> values) =>
        values.Count == 0 ? "none" : string.Join(";", values);
}
