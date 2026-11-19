using System.Globalization;
using System.Text.Json;
using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `--proc-script=&lt;path&gt;` 的读写器：把一份很小的 JSON 读成 <see cref="SimulatedProcScript"/>，
/// 也能把推出来的脚本写回同一份格式。
///
/// 文件形状（两个字段都可缺省，缺省 = 那个接缝不声明、世界按内置节拍）：
/// <code>
/// {"hawksEyeAfterWeaponUse":[3,7],"repertoirePerSong":[[true,false,true],[true,true]]}
/// </code>
/// 严格解析：字段名写错、类型不对、序号不是 ≥1 的整数、序号重复、逐次判定数组里不是 bool ——
/// 一律 <see cref="InvalidDataException"/> 并点名出错字段的下标；不存在"读一半"的返回值。
/// 这一层只做格式校验，不猜语义：脚本本身就是运气，读错一个数字等于换了一套运气，
/// 静默兜底会让报告里的"同一套运气"变成假的。写的一侧同样不静默丢信息：两字段表达不了的
/// 通道当场拒绝，不落一份看起来完好、其实换过运气的脚本。
/// </summary>
public static class ProcScriptFile
{
    private const string HawksEyeField = "hawksEyeAfterWeaponUse";
    private const string RepertoireField = "repertoirePerSong";

    /// <summary>逐 parse 脚本目录里每份脚本的名字：写出端与读取端共用，避免两侧命名分叉。</summary>
    internal static string FileNameFor(string reportId, int fightId) =>
        string.Format(CultureInfo.InvariantCulture, "{0}-f{1}.json", reportId, fightId);

    /// <summary>
    /// 把脚本写成 <see cref="Load"/> 能原样读回的两字段 JSON。序号升序、目录自动建、逐字节确定。
    /// 只有两个接缝（武器技能序号 + 逐首逐跳）能进这份格式；逐发通道或观测级证据表达不了，
    /// 遇到就抛 <see cref="InvalidOperationException"/>，不静默截断。
    /// </summary>
    public static void Write(string path, SimulatedProcScript script)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(script);

        if (script.HawksEyeAfterActionUse.Count > 0 || script.HawksEyeEvidence == SimulatedProcEvidence.GrantObserved)
            throw new InvalidOperationException(
                "The two-field proc-script format cannot carry per-action hawks-eye grants or observed-grant evidence.");

        var ordinals = new List<int>(script.HawksEyeAfterWeaponUse);
        ordinals.Sort();

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteStartArray(HawksEyeField);
        foreach (var ordinal in ordinals)
            writer.WriteNumberValue(ordinal);
        writer.WriteEndArray();
        writer.WriteStartArray(RepertoireField);
        foreach (var song in script.RepertoirePerSong)
        {
            writer.WriteStartArray();
            foreach (var tick in song)
                writer.WriteBooleanValue(tick);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>读一个脚本文件。文件不存在 / JSON 语法坏 / 字段坏都当场抛，消息里带文件名。</summary>
    public static SimulatedProcScript Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Proc script file not found: '{path}'.", path);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"'{path}' is not valid JSON: {exception.Message}", exception);
        }

        using (document)
            return Parse(document.RootElement, path);
    }

    private static SimulatedProcScript Parse(JsonElement root, string source)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(
                $"'{source}' must contain a JSON object with '{HawksEyeField}' and/or '{RepertoireField}', "
                + $"not a {root.ValueKind}.");

        List<int>? hawksEye = null;
        List<IEnumerable<bool>>? repertoire = null;
        foreach (var property in root.EnumerateObject())
        {
            switch (property.Name)
            {
                case HawksEyeField:
                    hawksEye = ReadHawksEye(property.Value, source);
                    break;
                case RepertoireField:
                    repertoire = ReadRepertoire(property.Value, source);
                    break;
                default:
                    throw new InvalidDataException(
                        $"'{source}' has unknown field '{property.Name}' "
                        + $"(expected '{HawksEyeField}' and/or '{RepertoireField}').");
            }
        }

        return new SimulatedProcScript(hawksEye, repertoire);
    }

    private static List<int> ReadHawksEye(JsonElement element, string source)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException(
                $"'{source}': '{HawksEyeField}' must be an array of 1-based weapon-use ordinals, not a {element.ValueKind}.");

        var ordinals = new List<int>(element.GetArrayLength());
        var seen = new HashSet<int>();
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var ordinal))
                throw new InvalidDataException($"'{source}': '{HawksEyeField}[{index}]' must be an integer, not {item.ValueKind}.");
            if (ordinal < 1)
                throw new InvalidDataException(
                    $"'{source}': '{HawksEyeField}[{index}]' is {ordinal}; weapon-use ordinals are 1-based, so it must be >= 1.");
            if (!seen.Add(ordinal))
                throw new InvalidDataException(
                    $"'{source}': '{HawksEyeField}[{index}]' repeats weapon-use ordinal {ordinal}.");

            ordinals.Add(ordinal);
            index++;
        }

        return ordinals;
    }

    private static List<IEnumerable<bool>> ReadRepertoire(JsonElement element, string source)
    {
        if (element.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException(
                $"'{source}': '{RepertoireField}' must be an array of per-song boolean arrays, not a {element.ValueKind}.");

        var songs = new List<IEnumerable<bool>>(element.GetArrayLength());
        var songIndex = 0;
        foreach (var song in element.EnumerateArray())
        {
            if (song.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException(
                    $"'{source}': '{RepertoireField}[{songIndex}]' must be an array of booleans, not a {song.ValueKind}.");

            var ticks = new bool[song.GetArrayLength()];
            var tickIndex = 0;
            foreach (var tick in song.EnumerateArray())
            {
                ticks[tickIndex] = tick.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw new InvalidDataException(
                        $"'{source}': '{RepertoireField}[{songIndex}][{tickIndex}]' must be true or false, not a {tick.ValueKind}.")
                };
                tickIndex++;
            }

            songs.Add(ticks);
            songIndex++;
        }

        return songs;
    }
}
