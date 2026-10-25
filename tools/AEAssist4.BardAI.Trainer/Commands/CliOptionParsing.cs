using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `CliOptions.Parse` 用到的取值层：必填校验、短名映射（`--opener` / `--rotation` / `--window-plan` /
/// `--song-plan`）与标量/列表解析。只被 `CliOptions.Parse` 调用，坏值一律当场抛；与 `CliOptions`
/// 分两个文件是因为后者（属性 + `Parse` + 场景解析）单独就已经接近单文件行数上限。
/// </summary>
internal static class CliOptionParsing
{
    internal static string Require(string key, string? value) =>
        value ?? throw new ArgumentException($"--{key} requires a value.");

    // `--opener=none` 表示"连起手也交给策略"；其余短名走包内同一张表（未知值当场抛，不静默回退成 3G100）。
    internal static string? ResolveOpener(string name) => name switch
    {
        "none" => null,
        "1g100" or "2g100" or "3g100" or "3g7080" or "5g70" or "fr100" or "prepull" =>
            BardAiRotationEntry.OpenerPlanKey(name),
        _ => throw new ArgumentException(
            $"Unknown --opener '{name}' (expected none|1g100|2g100|3g100|3g7080|5g70|fr100|prepull)."),
    };

    internal static TrainerRotation ResolveRotation(string name) => name switch
    {
        "ai" => TrainerRotation.Ai,
        "handwritten" => TrainerRotation.Handwritten,
        _ => throw new ArgumentException($"Unknown --rotation '{name}' (expected ai|handwritten)."),
    };

    // `--plans` / `--gcd-arbitration` 已随 A8b-3 移入包的 `Experimental/`，解析分支只留墓碑。

    // `--dot-pricing=legacy|snapshot` 已删除（A8b-2）：三条 DoT 恒按倍率快照口径定价。

    // `--policy` 已删除（A8b-4）：只剩模型评分器一条通道，解析分支只留墓碑。

    // `--lookahead=greedy` 已删除（S3）：只剩 Model + Beam 一条通道，解析分支只留墓碑
    // （`beam` 仍在解析分支里接受，见上）。
    // --window-plan=off|auto（P2b）：模型臂的开窗时机。uto（默认）= BardWindowPlanner 算窗口起点；
    // off = P3b（到期的爆发开关就交）。
    internal static BardWindowPlan ResolveWindowPlan(string name) => name.Trim().ToLowerInvariant() switch
    {
        "auto" => BardWindowPlan.Auto,
        "off" => BardWindowPlan.Off,
        _ => throw new ArgumentException($"Unknown --window-plan '{name}' (expected off|auto)."),
    };

    // --song-plan=off|auto（B）：模型臂的歌轴。off（默认）= 只在没歌在唱时唱歌，与改造前逐位相同；
    // auto = 放浪神复唱就绪且规划窗落在覆盖范围内时重唱放浪神（可顶掉当前歌）。
    internal static BardSongPlan ResolveSongPlan(string name) => name.Trim().ToLowerInvariant() switch
    {
        "auto" => BardSongPlan.Auto,
        "off" => BardSongPlan.Off,
        _ => throw new ArgumentException($"Unknown --song-plan '{name}' (expected off|auto)."),
    };

    // `--ogcd-commit=off|on` 已删除（S4）：承诺是冗余通道（B1d 的 planned/recovered/replaced/lost 与
    // 关闭时逐位相同），解析分支只留墓碑。

    // `--terminal-value=off|auto` 已删除（S3b）：学习版终端价值 V 实测 −3.01 %（aggregate 28 723.04）、
    // `lindwurm` dotUptime 90.6 %，两项都没过门；解析分支只留墓碑（见上）。

    // `--arms`：逗号分隔，未知名字当场抛（不静默跑默认），去重后**按给定顺序**报告。
    // 三个臂是预注册的：跑哪些由命令行决定，不按结果挑。
    internal static IReadOnlyList<DotTimingExperiment.DotArm> ParseArms(string text)
    {
        var arms = new List<DotTimingExperiment.DotArm>();
        foreach (var name in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var arm = name.ToLowerInvariant() switch
            {
                "move-force" => DotTimingExperiment.DotArm.MoveForce,
                "move-natural" => DotTimingExperiment.DotArm.MoveNatural,
                "clip" => DotTimingExperiment.DotArm.Clip,
                _ => throw new ArgumentException(
                    $"Unknown --arms entry '{name}' (expected move-force|move-natural|clip)."),
            };
            if (!arms.Contains(arm))
                arms.Add(arm);
        }

        if (arms.Count == 0)
            throw new ArgumentException("--arms needs at least one of move-force|move-natural|clip.");
        return arms;
    }

    // `--bosses`：逗号分隔的 boss 轴 id。去重但保留命令行顺序（报告顺序 = 给定顺序）；
    // 空表当场抛——空矩阵会零格通过，那是最糟的"假绿"。
    internal static IReadOnlyList<string> ParseBossList(string text)
    {
        var bosses = new List<string>();
        foreach (var name in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var id = name.ToLowerInvariant();
            if (!bosses.Contains(id))
                bosses.Add(id);
        }

        if (bosses.Count == 0)
            throw new ArgumentException("--bosses needs at least one boss schedule id.");
        return bosses;
    }

    // `--sets`：逗号分隔的参考集名（目录名）。去重但保留命令行顺序；空表当场抛——
    // 空集列表会一条都不跑却"退出码 0"，那是最糟的假绿。
    internal static IReadOnlyList<string> ParseSetList(string text)
    {
        var sets = new List<string>();
        foreach (var name in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!sets.Contains(name, StringComparer.Ordinal))
                sets.Add(name);
        }

        if (sets.Count == 0)
            throw new ArgumentException("--sets needs at least one reference set name.");
        return sets;
    }

    // `--fight-map`：逗号分隔的 `set=fight` 对（例如 `reference=lindwurm`）。空表 / 重复集 / 缺 `=` 当场抛——
    // 猜一个副本会把门槛挂到错的轴上。
    internal static IReadOnlyDictionary<string, string> ParseFightMap(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = entry.IndexOf('=');
            if (separator <= 0 || separator == entry.Length - 1)
                throw new ArgumentException($"--fight-map entry '{entry}' must be written as <set>=<fight>.");
            var setName = entry[..separator].Trim();
            var fight = entry[(separator + 1)..].Trim();
            if (setName.Length == 0 || fight.Length == 0)
                throw new ArgumentException($"--fight-map entry '{entry}' must be written as <set>=<fight>.");
            if (!map.TryAdd(setName, fight))
                throw new ArgumentException($"--fight-map has duplicate set '{setName}'.");
        }

        if (map.Count == 0)
            throw new ArgumentException("--fight-map needs at least one <set>=<fight> pair.");
        return map;
    }

    internal static int ParseInt(string key, string? value) =>
        int.TryParse(Require(key, value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new ArgumentException($"--{key} must be an integer.");

    internal static float ParseFloat(string key, string? value) =>
        float.TryParse(Require(key, value), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new ArgumentException($"--{key} must be a number.");

    internal static double ParseDouble(string key, string? value) =>
        double.TryParse(Require(key, value), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new ArgumentException($"--{key} must be a number.");
}
