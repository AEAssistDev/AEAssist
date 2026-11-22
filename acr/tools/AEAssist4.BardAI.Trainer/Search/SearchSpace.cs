using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 搜索空间的一份声明：哪些旋钮参与搜索、每个旋钮允许取哪些值、最多扫几轮。
///
/// <para>
/// 它是**数据**，不是代码：换一份 JSON 就换一次探索，而探索的每一次试跑都进日志，
/// 所以"这次涨的 0.2% 是不是在第 37 次尝试里挑出来的"永远查得到。
/// </para>
/// <para>
/// 三条硬校验：schema 必须对上、旋钮名必须是闭集里的（不认识就报错，不许跳过）、
/// 每个值必须在该旋钮的形状范围内。校验放在加载时，因为一次搜索要跑几十次评估，
/// 让一个拼错的名字跑到几十次评估之后才炸，等于白烧十分钟。
/// </para>
/// </summary>
internal sealed record SearchSpace(string Schema, int MaxRounds, IReadOnlyList<SearchKnobRange> Knobs)
{
    /// <summary>本文件的 schema 名。</summary>
    public const string SchemaVersion = "bard-search-space-v1";

    /// <summary>读一份空间文件。</summary>
    /// <param name="path">文件路径。</param>
    public static SearchSpace Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var resolved = RepositoryPath.Resolve(path);
        if (!File.Exists(resolved))
            throw new InvalidDataException($"search space file not found: {RepositoryPath.Display(resolved)}.");
        return Parse(File.ReadAllText(resolved), RepositoryPath.Display(resolved));
    }

    /// <summary>解析并校验；<paramref name="origin"/> 只用来把错误指回文件。</summary>
    /// <param name="json">文件正文。</param>
    /// <param name="origin">人读来源（错误信息里带上）。</param>
    public static SearchSpace Parse(string json, string origin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        SearchSpaceFile? file;
        try
        {
            file = JsonSerializer.Deserialize<SearchSpaceFile>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{origin}: not valid JSON ({exception.Message}).", exception);
        }

        if (file is null)
            throw new InvalidDataException($"{origin}: empty search space.");

        if (file.Schema is null || !string.Equals(file.Schema, SchemaVersion, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"{origin}: schema '{file.Schema ?? "<missing>"}' is not '{SchemaVersion}'.");
        }

        if (file.MaxRounds is < 1 or > 10)
            throw new InvalidDataException($"{origin}: maxRounds must be within [1, 10] (got {file.MaxRounds}).");

        if (file.Knobs is null || file.Knobs.Count == 0)
            throw new InvalidDataException($"{origin}: the space declares no knobs.");

        var seen = new HashSet<SearchKnob>();
        var ranges = new List<SearchKnobRange>(file.Knobs.Count);
        foreach (var entry in file.Knobs)
        {
            if (string.IsNullOrWhiteSpace(entry.Knob))
                throw new InvalidDataException($"{origin}: a knob entry has no name.");

            if (!SearchKnobs.TryParse(entry.Knob, out var knob))
            {
                throw new InvalidDataException(
                    $"{origin}: unknown knob '{entry.Knob}'. Known: {string.Join(", ", SearchKnobs.All.Select(SearchKnobs.Name))}.");
            }

            if (!seen.Add(knob))
                throw new InvalidDataException($"{origin}: knob '{entry.Knob}' is declared twice.");

            if (entry.Values is null || entry.Values.Count == 0)
                throw new InvalidDataException($"{origin}: knob '{entry.Knob}' declares no values.");

            var (min, max) = SearchKnobs.Range(knob);
            var values = new List<long>(entry.Values.Count);
            foreach (var value in entry.Values)
            {
                if (value < min || value > max)
                {
                    throw new InvalidDataException(
                        $"{origin}: knob '{entry.Knob}' value {value} is outside [{min}, {max}].");
                }

                if (values.Contains(value))
                    throw new InvalidDataException($"{origin}: knob '{entry.Knob}' repeats the value {value}.");

                values.Add(value);
            }

            ranges.Add(new SearchKnobRange(knob, values));
        }

        return new SearchSpace(file.Schema, file.MaxRounds, ranges);    }

    /// <summary>本空间的评估预算下界：至少要把每个旋钮的每个值和当前值比一遍。</summary>
    public int MinimumTrials => Knobs.Sum(range => range.Values.Count - 1);

    /// <summary>一行描述，打在搜索开头，让日志自带"这次允许了什么"。</summary>
    public string Describe() => string.Join(
        "; ",
        Knobs.Select(range => $"{SearchKnobs.Name(range.Knob)}={string.Join('/', range.Values)}"));

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>文件形状（与 <see cref="SearchSpace"/> 分开，好让校验集中在 <see cref="Parse"/>）。</summary>
    private sealed record SearchSpaceFile(
        [property: JsonPropertyName("schema")] string? Schema,
        [property: JsonPropertyName("maxRounds")] int MaxRounds,
        [property: JsonPropertyName("knobs")] IReadOnlyList<SearchKnobFile>? Knobs);

    /// <summary>一条旋钮声明。</summary>
    private sealed record SearchKnobFile(
        [property: JsonPropertyName("knob")] string? Knob,
        [property: JsonPropertyName("values")] IReadOnlyList<long>? Values);
}

/// <summary>一个旋钮允许取的值（按声明顺序尝试）。</summary>
/// <param name="Knob">旋钮。</param>
/// <param name="Values">允许的值。</param>
internal sealed record SearchKnobRange(SearchKnob Knob, IReadOnlyList<long> Values);
