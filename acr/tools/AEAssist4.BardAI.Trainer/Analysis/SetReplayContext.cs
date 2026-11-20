using System.Security.Cryptography;
using System.Text;
using AEAssist4.BardAI.Trainer.Scenario;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze *` 各命令共用的场景装载：集名 → 第一条 parse（按 Rank 升序，与 `eval scenario --copies=1` 同口径），
/// 尺子请求 → 绑定好的 <see cref="ScenarioLandscape"/>。
///
/// <para>
/// 抽出来是因为偏离测量与三槽穷举必须吃同一份场景：两份各自装载，「同一个集」就会在
/// parse 选择与轴绑定上悄悄分叉，而两侧各自都有合理读数。
/// </para>
/// </summary>
internal static class SetReplayContext
{
    /// <summary>读取某集的第一条 parse（按 rank 升序）。</summary>
    public static FflogsReferenceSequence LoadParse(string set)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(set);
        var root = RepositoryPath.Resolve(ScenarioConstants.DataRoot);
        var path = Path.Combine(root, set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(path))
            throw new ArgumentException($"no sequences file for set '{set}' under {path}.");

        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        if (sequences.Count == 0)
            throw new InvalidDataException($"set '{set}' has no parses under {path}.");
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        return sequences[0];
    }

    /// <summary>尺子解析：free / auto（按集名映射）/ 显式 boss id；读不到轴一律报错，不静默退回 free。</summary>
    public static LandscapeResolution Resolve(string request, string set, FflogsReferenceSequence parse)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request);
        ArgumentNullException.ThrowIfNull(parse);

        if (string.Equals(request, "free", StringComparison.Ordinal))
            return new LandscapeResolution(ScenarioLandscape.Free(), "free", null, null);

        var bossId = string.Equals(request, "auto", StringComparison.Ordinal) ? RequireMapping(set) : request;
        var path = Path.Combine(TrainingWorld.SchedulesDirectory, bossId + ".json");
        if (!File.Exists(path))
            throw new ArgumentException($"fight schedule '{bossId}.json' not found under {TrainingWorld.SchedulesDirectory}.");

        var bytes = File.ReadAllBytes(path);
        var json = Encoding.UTF8.GetString(bytes);
        // 轴文件里有带 UTF-8 BOM 的（m3s/m4s1/m4s2）：`File.ReadAllBytes` 不解码 BOM，
        // 直接交给 `JsonDocument.Parse` 会把首个 `{` 判成非法字节。
        if (json.Length > 0 && json[0] == '\uFEFF')
            json = json[1..];
        var file = FightScheduleFile.Parse(json, path);
        if (!string.Equals(file.Id, bossId, StringComparison.Ordinal))
            throw new InvalidDataException($"fight schedule {path} declares id '{file.Id}', not '{bossId}'.");
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        // 排班与生产同一条来源；这条路径不吃应对轴的窗口（`Parse` 没贴），所以只用它翻排班。
        var responsePlan = ResponsePlanSource.Resolve(
            LandscapeSource.ReadCopyAxis(json, path),
            LandscapeSource.ReadResponseOrNull(path),
            FightScheduleFile.ResponsePath(path));
        var scale = ScenarioLandscape.Bind(parse, bossId, file.Schedule, path, hash, responsePlan);
        return new LandscapeResolution(scale, bossId, path, hash);
    }

    // 集名到 boss id 的映射与场景链路同一张表。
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

/// <summary>尺子的溯源信息：绑定后的尺子、名字、轴文件与它的 SHA-256。</summary>
internal sealed record LandscapeResolution(
    ScenarioLandscape Scale,
    string Name,
    string? ScheduleFile,
    string? ScheduleHash);
