using System.Text.Json;

namespace AEAssist4.CombatRoutine.Tests;

// `config/fflogs-top20.json` 的读取面：每场副本的国服 FFLogs top-20 统计（20 份 parse 在同一套
// 模拟世界里重放的 simPriced 威力，按 120 秒折算）。判定只认这一份外部读数。
internal static class FflogsTop20
{
    private static readonly Lazy<Dictionary<string, Fight>> Fights = new(Load, isThreadSafe: true);

    internal static double PotencyPer120s(string fight)
    {
        if (!Fights.Value.TryGetValue(fight, out var row))
            throw new InvalidOperationException($"config/fflogs-top20.json has no fight '{fight}'.");
        return row.PotencyPer120s;
    }

    internal static int Parses(string fight)
    {
        if (!Fights.Value.TryGetValue(fight, out var row))
            throw new InvalidOperationException($"config/fflogs-top20.json has no fight '{fight}'.");
        return row.Parses;
    }

    private static Dictionary<string, Fight> Load()
    {
        var path = Path.Combine(RepositoryRoot.Find(), "config", "fflogs-top20.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var fights = new Dictionary<string, Fight>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.GetProperty("fights").EnumerateObject())
        {
            fights[property.Name] = new Fight(
                property.Value.GetProperty("parses").GetInt32(),
                property.Value.GetProperty("potencyPer120s").GetDouble());
        }

        return fights;
    }

    private readonly record struct Fight(int Parses, double PotencyPer120s);
}
