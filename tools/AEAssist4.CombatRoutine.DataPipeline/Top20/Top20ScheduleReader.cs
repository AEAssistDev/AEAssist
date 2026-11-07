using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Cache;

namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 读取模拟器的 schedule 文件，取出它声明的 `id` / `encounter` / `zone` / `patch`。
/// 清单用这份读取结果去核对 <see cref="Top20Declarations"/>：声明对不上就是 FAIL，
/// 因为内部名字（`lindwurm` / `m1s`）不是战斗身份，只有文件里的数值才是。
/// </summary>
public static class Top20ScheduleReader
{
    /// <summary>读取一个 schedule 文件；文件缺失、不是合法 JSON、根不是对象都是结构化错误。</summary>
    public static Top20ScheduleFacts Read(string path, string origin)
    {
        if (!File.Exists(path))
            throw new InvalidDataException($"schedule not found: {path}");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            throw new InvalidDataException($"{origin}: not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{origin}: root must be an object.");

            return new Top20ScheduleFacts(
                Id: FflogsCacheJson.ReadString(root, "id") ?? string.Empty,
                Encounter: FflogsCacheJson.ReadInt(root, "encounter"),
                Zone: FflogsCacheJson.ReadInt(root, "zone"),
                Patch: FflogsCacheJson.ReadString(root, "patch"));
        }
    }
}

/// <summary>一个 schedule 文件声明的战斗身份；缺字段为 null，不补默认值。</summary>
public sealed record Top20ScheduleFacts(string Id, int? Encounter, int? Zone, string? Patch);
