using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 一集的**尺子来源**：轴名、轴文件路径、文件内容哈希（SHA-256），以及非 free 时的轴本体。
///
/// <para>
/// 从 <see cref="ScenarioEvalCommand"/> 里提出来，是因为配对评估（<see cref="PairedScenarioCommand"/>）
/// 必须与单侧读数用**同一份**尺子解析：两侧各解析一次就可能一边绑到轴、一边退回 free，
/// 而那种配对算出来的 Δ 不是效应，是换了分母。属性名不叫 `File`：那会在 `Resolve` 里把
/// `System.IO.File` 遮住（同名静态类解析成实例属性）。
/// </para>
/// </summary>
/// <param name="Name">尺子名（`free` 或 boss id）。</param>
/// <param name="Schedule">轴本体；`free` 时 null。</param>
/// <param name="AxisFile">轴文件路径；`free` 时 null。</param>
/// <param name="Hash">轴文件内容 SHA-256；`free` 时 null。</param>
/// <param name="ResponsePlan">这条轴配对解析出的排班；`free` 时出厂默认。</param>
internal sealed record LandscapeSource(
    string Name,
    FightSchedule? Schedule,
    string? AxisFile,
    string? Hash,
    ResponsePlanResolution? ResponsePlan = null)
{
    /// <summary>排班解析结果；null（`free` 与手写解析）就是出厂默认。</summary>
    public ResponsePlanResolution ResolvedPlan => ResponsePlan ?? ResponsePlanResolution.Default;

    /// <summary>
    /// 解析 `--landscape`：`free` → 旧口径；`auto` → 按 <c>DefaultFightMap</c> 从集名推 boss id；其余当 boss id。
    /// 映射缺失、文件读不到、文件 id 与名字不符都抛（调用方转成退出码 2），绝不静默退回 free。
    /// </summary>
    /// <param name="set">集名。</param>
    /// <param name="landscape">`free` / `auto` / boss id。</param>
    public static LandscapeSource Resolve(string set, string landscape, string? axisFile = null)
    {
        if (!string.IsNullOrWhiteSpace(axisFile))
            return FromFile(axisFile);

        if (string.Equals(landscape, "free", StringComparison.Ordinal))
            return new LandscapeSource("free", null, null, null);

        var bossId = string.Equals(landscape, "auto", StringComparison.Ordinal) ? RequireMapping(set) : landscape;
        var path = Path.Combine(TrainingWorld.SchedulesDirectory, bossId + ".json");
        if (!File.Exists(path))
            throw new ArgumentException($"fight schedule '{bossId}.json' not found under {TrainingWorld.SchedulesDirectory}.");
        return FromFile(path, bossId);
    }

    /// <summary>
    /// 直接读一份轴文件（`--axis-file` 与求解器写出的候选轴都走这里）。
    /// 名字取文件自己声明的 id：候选轴的文件名是哈希，与 id 不是一回事。
    /// </summary>
    /// <param name="path">轴文件路径。</param>
    /// <param name="expectedId">给了就核对文件里的 id，不符即抛。</param>
    public static LandscapeSource FromFile(string path, string? expectedId = null)
    {
        if (!File.Exists(path))
            throw new ArgumentException($"fight schedule file '{path}' does not exist.");
        var bytes = File.ReadAllBytes(path);
        var json = Encoding.UTF8.GetString(bytes);
        // 轴文件里有带 UTF-8 BOM 的（m3s/m4s1/m4s2）：`File.ReadAllBytes` 不解码 BOM，
        // 直接交给 `JsonDocument.Parse` 会把首个 `{` 判成非法字节。
        if (json.Length > 0 && json[0] == '\uFEFF')
            json = json[1..];
        var responseJson = ReadResponseOrNull(path);
        var file = FightScheduleFile.Parse(json, path, responseJson, FightScheduleFile.ResponsePath(path));
        if (expectedId is not null && !string.Equals(file.Id, expectedId, StringComparison.Ordinal))
            throw new InvalidDataException($"fight schedule {path} declares id '{file.Id}', not '{expectedId}'.");
        // 排班来自应对轴（与生产同一条 store 判据）；没有应对轴就是出厂默认。
        // 传给 store 的必须是副本轴本体：`file.Schedule.Timeline` 已经贴回爆发时段，
        // 拿它去哈希会恒落 `HashMismatch`。
        var responsePlan = ResponsePlanSource.Resolve(
            ReadCopyAxis(json, path), responseJson, FightScheduleFile.ResponsePath(path));
        return new LandscapeSource(
            file.Id, file.Schedule, path,
            Convert.ToHexStringLower(SHA256.HashData(bytes)),
            responsePlan);
    }

    // 只取出 `schedule` 段（不含应对轴贴回的爆发时段），用来算内容哈希。
    internal static TimelineSchedule? ReadCopyAxis(string json, string path)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("schedule", out var schedule)
                ? TimelineScheduleReader.Read(schedule, path)
                : null;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Fight schedule {path} is not valid JSON: {exception.Message}", exception);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException($"Fight schedule {path} has an invalid schedule: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// 读轴文件旁的应对轴全文（`Schedules/responses/&lt;id&gt;.json` 或 `acr/config/responses/&lt;id&gt;.json`）；
    /// 没有就返回 null。副本轴 schema 3 不带爆发时段，窗口全部来自这里。
    /// </summary>
    internal static string? ReadResponseOrNull(string axisPath)
    {
        var sibling = FightScheduleFile.ResponsePath(axisPath);
        if (File.Exists(sibling))
            return File.ReadAllText(sibling);

        var shared = RepositoryPath.Resolve(Path.Combine(ScenarioConstants.SharedResponseDirectory, Path.GetFileName(sibling)));
        return File.Exists(shared) ? File.ReadAllText(shared) : null;
    }

    /// <summary>集名 → boss id；没有映射就抛，不猜。</summary>
    private static string RequireMapping(string set)
    {
        if (!BardThresholdsCalculator.DefaultFightMap.TryGetValue(set, out var bossId) || string.IsNullOrWhiteSpace(bossId))
        {
            throw new ArgumentException(
                $"--landscape=auto has no fight mapping for set '{set}'; pass --landscape=<boss-id> or --landscape=free explicitly.");
        }

        return bossId;
    }
}
