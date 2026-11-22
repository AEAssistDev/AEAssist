using System.Globalization;

using AEAssist4.BardAI.Trainer.Genome;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// `search genome`：只读的基因组账目（dry-run，不跑任何评估）。
///
/// <para>
/// 打三样东西：六项基因的两列表（每维的今天取值、离散域或区间、pending 理由）、
/// declared/searchable 维度对比、以及可搜索离散维的组合总数。带上 `--space=` 时再报
/// space 文件对该基因组的覆盖，方便核对「搜索器认的维度」与「设计写的维度」是不是同一份。
/// </para>
/// </summary>
internal static class GenomeCommand
{
    /// <summary>入口：`search genome [--space=&lt;path&gt;] [--allow-research]`。</summary>
    /// <param name="args">完整命令行。</param>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        try
        {
            string? spacePath = null;
            var allowResearch = false;
            foreach (var arg in args[2..])
            {
                if (string.Equals(arg, "--allow-research", StringComparison.Ordinal))
                {
                    allowResearch = true;
                }
                else if (TryValue(arg, "--space", out var value))
                {
                    spacePath = value;
                }
                else
                {
                    throw new ArgumentException($"unknown option '{arg}' for 'search genome'.");
                }
            }

            if (allowResearch)
            {
                TrainingWorld.Configure(true);
            }

            var genome = StrategyGenome.Default;
            if (spacePath is not null)
            {
                StrategyGenomeSpace.RejectPendingKnobNames(spacePath, genome);
            }

            var space = spacePath is null ? null : SearchSpace.Load(spacePath);
            var genomeSpace = new StrategyGenomeSpace(genome, space);
            var counts = genomeSpace.Counts();

            Console.WriteLine($"genome space={(spacePath is null ? "-" : RepositoryPath.Display(RepositoryPath.Resolve(spacePath)))} "
                + $"spaceKnobs={(space?.Knobs.Count ?? 0)}");
            Console.WriteLine("genome table:");
            Console.WriteLine(genome.Describe());
            Console.WriteLine($"genome counts {counts.Describe()}");
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"genome searchable={counts.SearchableDimensions} pending={counts.PendingDimensions} "
                + $"discretePoints={counts.DiscretePoints} searchablePoints={counts.SearchablePoints}"));
            foreach (var over in genomeSpace.Overrides)
            {
                Console.WriteLine($"genome override {over}");
            }

            Console.WriteLine($"genome pending count={counts.PendingDimensions} names={counts.DescribePending()}");
            Console.WriteLine(
                "genome note=pending dims have no writable point in the production assembly, "
                + "so no optimizer may use them as a dimension");
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    private static bool TryValue(string arg, string name, out string value)
    {
        var prefix = name + "=";
        if (!arg.StartsWith(prefix, StringComparison.Ordinal))
        {
            value = string.Empty;
            return false;
        }

        value = arg[prefix.Length..].Trim();
        if (value.Length == 0)
        {
            throw new ArgumentException($"{name} expects a value.");
        }

        return true;
    }
}
