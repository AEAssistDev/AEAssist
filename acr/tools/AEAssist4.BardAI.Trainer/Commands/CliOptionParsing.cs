using System.Globalization;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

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
    //
    // `prepull` 不再是合法取值：本包没有只钉倒计时 1.5 秒狂风蚀箭的起手 plan，
    // 倒计时期间的出手全由规划器按落地延迟算。
    // 这里让它落进 `_` 分支当场抛，比"静默回退成 3G100"好：后者会让一个仍在用旧脚本的
    // 基线口径被悄悄换成另一套起手，而读数上看不出任何变化。
    internal static string? ResolveOpener(string name) => name switch
    {
        "none" => null,
        "2g100" or "3g100" or "4g100" =>
            BardAiRotationEntry.OpenerPlanKey(name),
        "prepull" => throw new ArgumentException(
            "--opener=prepull no longer exists: the pre-pull decision moved into the planner "
            + "(the countdown is projected into PlannerState and the kernel's pre-pull landing guard "
            + "decides which action may land before the pull). Use none|2g100|3g100|4g100."),
        _ => throw new ArgumentException(
            $"Unknown --opener '{name}' (expected none|2g100|3g100|4g100)."),
    };

    // `--target-burst-gcd=N`：只给"双团辅落在第几拍"这个**期望**，
    // 不请求固定序列——具体打哪个动作、每拍打什么仍由候选收益与排班项算。0 不接受：那等于没给期望。
    //
    // 上限 16 而不是 4：用户提的是 2/3/4，但"队伍第几个 GCD 才吃增益"没有理由停在 4——
    // 开打 20 秒后才开团辅的队伍客观存在，而这一维要么能表达它、要么训练永远搜不到那一段。
    internal static byte ResolveTargetBurstGcd(string value) =>
        byte.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
        && parsed is >= 2 and <= 16
            ? parsed
            : throw new ArgumentException(
                $"--target-burst-gcd '{value}' is not supported (expected an integer in 2..16).");

    internal static TrainerRotation ResolveRotation(string name) => name switch
    {
        "ai" => TrainerRotation.Ai,
        "handwritten" => TrainerRotation.Handwritten,
        _ => throw new ArgumentException($"Unknown --rotation '{name}' (expected ai|handwritten)."),
    };

    // `--opener-potion=on|off`：起手的第二个期望维度。不认 `true`/`1`
    // 这类同义词——CLI 面只留两个词，拼错当场抛，别让它静默落回默认。
    internal static bool ResolveToggle(string key, string? value) =>
        Require(key, value).Trim().ToLowerInvariant() switch
        {
            "on" => true,
            "off" => false,
            var other => throw new ArgumentException($"--{key} '{other}' is not supported (expected on|off)."),
        };

    // `--plans` / `--gcd-arbitration` 没有对应语义：plan 层整个不存在，解析分支只留墓碑。

    // `--dot-pricing=legacy|snapshot` 没有对应语义：三条 DoT 恒按倍率快照口径定价。

    // `--policy` 没有对应语义：只剩模型评分器一条通道，解析分支只留墓碑。

    // `--lookahead=greedy` 没有对应语义：只剩 Model + Beam 一条通道，解析分支只留墓碑
    // （`beam` 仍在解析分支里接受，见上）。
    // `--window-plan=off|auto` 没有对应语义：开窗时机由时间轴与 `Policy/SchedulePlan` 的排班项决定。

    // `--song-plan=off|auto` 只影响复活后要不要主动续歌（`BardSongPlan`）；正常换歌归排班项与候选域。
    internal static BardSongPlan ResolveSongPlan(string name) => name.Trim().ToLowerInvariant() switch
    {
        "auto" => BardSongPlan.Auto,
        "off" => BardSongPlan.Off,
        _ => throw new ArgumentException($"Unknown --song-plan '{name}' (expected off|auto)."),
    };

    // `--ogcd-commit=off|on` 没有对应语义：承诺是冗余通道（planned/recovered/replaced/lost 与
    // 关闭时逐位相同），解析分支只留墓碑。

    // `--terminal-value=off|auto` 没有对应语义：学习版终端价值 V 实测 −3.01 %（aggregate 28 723.04）、
    // `lindwurm` dotUptime 90.6 %，两项都没过门；解析分支只留墓碑（见上）。

    // `--arms` 没有对应语义：dot-timing 的预注册臂（move-force / move-natural / clip）不存在。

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

    // `--worst-weight` / `--stdev-weight`：尾部读数的两个系数。必须有限且非负
    // （0 合法——等于把那一项关掉，worst=0 时 `Score` 退化成均值）；负数、NaN、∞ 当场抛，
    // 由 `Main` 翻成退出码 2。不设上界：它们是线性组合的系数，>1 只是"更怕尾部"。
    internal static double ParseWeight(string key, string? value)
    {
        var parsed = ParseDouble(key, value);
        return double.IsFinite(parsed) && parsed >= 0
            ? parsed
            : throw new ArgumentException($"--{key} must be a finite, non-negative number.");
    }
}

