using System.Text.Json;

using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Policy;

/// <summary>应对轴的三种落空原因；`None` 只在命中时出现。</summary>
public enum BardResponseMiss
{
    /// <summary>命中。</summary>
    None,

    /// <summary>还没有副本轴（宿主没解析出来），无从比对。</summary>
    NoSchedule,

    /// <summary>目录里没有任何一份应对轴。</summary>
    NoResponse,

    /// <summary>有应对轴，但没有一份的 `scheduleHash` 对得上这份副本轴。</summary>
    HashMismatch,

    /// <summary>同一个哈希被两份内容不同的应对轴声明；两份都不采信。</summary>
    Duplicate
}

/// <summary>
/// 应对轴的运行期索引：按**副本轴内容哈希**查，不按副本 id 查。
///
/// <para>
/// 为什么按哈希：运行时拿到的只有 `ICombatTimeline.Current` 那份纯值快照，里面没有 id；
/// 而"这份应对轴是对着哪一份副本轴解出来的"恰恰是哈希能回答的问题。副本 id 只做文件索引与人读。
/// </para>
/// <para>
/// 这是纯容器：不读文件、不决定路径。加载由调用方（生产装配或训练器）做，测试直接塞值进来。
/// </para>
/// </summary>
public sealed class BardResponseStore
{
    /// <summary>空目录：任何查询都落 `NoResponse`。</summary>
    public static readonly BardResponseStore Empty = new([]);

    private readonly Dictionary<string, BardResponse> _byHash;
    private readonly HashSet<string> _duplicates;

    /// <summary>用一组已解析的应对轴建索引；同哈希不同内容的两份都不采信。</summary>
    public BardResponseStore(IEnumerable<BardResponse> responses)
    {
        ArgumentNullException.ThrowIfNull(responses);

        _byHash = new Dictionary<string, BardResponse>(StringComparer.Ordinal);
        _duplicates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var response in responses)
        {
            ArgumentNullException.ThrowIfNull(response);
            var hash = response.ScheduleHash;
            if (_byHash.TryGetValue(hash, out var existing))
            {
                if (!ReferenceEquals(existing, response))
                    _duplicates.Add(hash);
                continue;
            }

            _byHash.Add(hash, response);
        }
    }

    /// <summary>索引里有多少份可用的应对轴。</summary>
    public int Count => _byHash.Count - _duplicates.Count;

    /// <summary>按副本轴取应对轴。</summary>
    /// <param name="schedule">当前副本轴；null = 宿主还没解析出来。</param>
    /// <param name="response">命中的应对轴。</param>
    /// <param name="miss">落空原因。</param>
    public bool TryResolve(TimelineSchedule? schedule, out BardResponse? response, out BardResponseMiss miss)
    {
        response = null;

        if (schedule is null)
        {
            miss = BardResponseMiss.NoSchedule;
            return false;
        }

        if (_byHash.Count == 0)
        {
            miss = BardResponseMiss.NoResponse;
            return false;
        }

        var hash = BardResponseHash.Of(schedule);
        if (_duplicates.Contains(hash))
        {
            miss = BardResponseMiss.Duplicate;
            return false;
        }

        if (!_byHash.TryGetValue(hash, out var found))
        {
            miss = BardResponseMiss.HashMismatch;
            return false;
        }

        if (found.LengthMs != schedule.LengthMs)
        {
            // 哈希相等而长度不等是不可能的（长度进哈希）；留着是为了让"改哈希算法"这类改动当场红。
            miss = BardResponseMiss.HashMismatch;
            return false;
        }

        response = found;
        miss = BardResponseMiss.None;
        return true;
    }

    /// <summary>
    /// 从一个目录读全部 `*.json` 应对轴。解析失败的文件不抛、记进 <paramref name="errors"/>，
    /// 因为一份写坏的应对轴不该让整个包起不来——它会退回出厂排班，而那条路是可用的。
    /// </summary>
    /// <param name="directory">应对轴目录；不存在时返回空索引。</param>
    /// <param name="errors">每份解析失败的文件与原因（`path: message`）。</param>
    public static BardResponseStore FromDirectory(string directory, out IReadOnlyList<string> errors)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);

        var failures = new List<string>();
        errors = failures;
        if (!Directory.Exists(directory))
            return Empty;

        var responses = new List<BardResponse>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                responses.Add(BardResponseReader.Read(document.RootElement, path));
            }
            catch (Exception exception) when (exception is FormatException or JsonException or IOException)
            {
                failures.Add($"{path}: {exception.Message}");
            }
        }

        return new BardResponseStore(responses);
    }
}
