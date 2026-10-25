using System.Text;
using System.Text.Json.Nodes;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;

namespace AEAssist4.Framework.Diagnostics;

// 把全部 IDebugStateProvider 的 section 合成一棵有界的投影树。
//
// 两条不变量：
// 1. **逐 section 隔离**：任一 provider 抛异常只让自己那段降级成 ProviderFault，其余照常出来。
//    查我的人正是在查一个已经出问题的系统——最不该发生的就是把唯一的取数通道一起搭进去。
// 2. **封顶与 provider 怎么写无关**：provider 被要求用传进来的 limits 自己先截（那是省），
//    投影器最后仍跑一遍兜底裁剪（那是保证）。只有后者是机制。
[Service]
internal sealed class DebugProjector
{
    private readonly Dictionary<string, IDebugStateProvider> _bySection = new(StringComparer.Ordinal);
    private readonly List<DebugSectionInfo> _sections = [];

    public DebugProjector(IEnumerable<IDebugStateProvider> providers)
    {
        foreach (var provider in providers)
        {
            foreach (var info in provider.Sections)
            {
                // 重名会让 /query 的 path 有歧义。这里**不抛**：本类型由 CoreEntry 的引导路径间接解析，
                // 在构造里抛等于"一个调试端点把整个插件打死"。先注册的胜出，后面的记一条 Warning。
                if (!_bySection.TryAdd(info.Name, provider))
                {
                    CoreLogger.Warning($"Duplicate debug section name '{info.Name}' ignored.");
                    continue;
                }

                _sections.Add(info);
            }
        }
    }

    // 全部可用的 section，按注册顺序。
    public IReadOnlyList<DebugSectionInfo> Sections => _sections;

    public DebugProjection Project(DebugProjectionLimits? limits = null)
    {
        var effective = limits ?? DebugProjectionLimits.Default;
        var sections = new JsonObject();
        var failures = new List<DebugSectionFailure>();
        var truncated = new List<string>();
        var totalBytes = 0;

        foreach (var info in _sections)
        {
            var provider = _bySection[info.Name];
            JsonObject body;
            try
            {
                body = new JsonObject();
                if (!provider.Project(info.Name, body, effective))
                {
                    failures.Add(new(info.Name, DebugSectionUnavailableReason.NotPublished));
                    continue;
                }
            }
            catch (Exception exception)
            {
                failures.Add(new(info.Name, DebugSectionUnavailableReason.ProviderFault));
                CoreLogger.Warning($"Debug section '{info.Name}' threw while projecting: {exception}");
                continue;
            }

            Trim(body, effective, depth: 0);

            var bytes = ByteCount(body);
            if (bytes > effective.MaxSectionBytes)
            {
                // 不截半个 JSON 出去：整段换成占位，并如实报出它本来多大。
                var replacement = new JsonObject
                {
                    ["unavailable"] = nameof(DebugSectionUnavailableReason.ProviderFault),
                    ["oversizeBytes"] = bytes
                };
                sections[info.Name] = replacement;
                totalBytes += ByteCount(replacement);
                continue;
            }

            if (totalBytes + bytes > effective.MaxTotalBytes)
            {
                truncated.Add(info.Name);
                continue;
            }

            sections[info.Name] = body;
            totalBytes += bytes;
        }

        return new(sections, failures, truncated);
    }

    // 逐层导航。path 用 '.' 分段，空 path 返回根（也就是 section 表本身）。
    public DebugQueryResult Query(string path, DebugProjectionLimits? limits = null)
    {
        var effective = limits ?? DebugProjectionLimits.Default;
        JsonNode current = Project(effective).Sections;
        var keys = KeysOf(current, effective);

        if (string.IsNullOrEmpty(path))
            return new(true, current, keys);

        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current is not JsonObject owner
                || !owner.TryGetPropertyValue(segment, out var next)
                || next is null)
            {
                // 报"最后成功那一层"的键，不是空列表——调用方靠它继续往下问。
                return new(false, null, keys);
            }

            current = next;
            keys = KeysOf(current, effective);
        }

        return new(true, current, keys);
    }

    // 数组不给键：它没有键可枚举，长度就在响应里。给一串编造的 "#0/#1" 只会让调用方以为那是可查询的键。
    private static IReadOnlyList<string> KeysOf(JsonNode node, DebugProjectionLimits limits) => node switch
    {
        JsonObject obj => obj.Select(pair => pair.Key).Take(limits.MaxCollectionItems).ToArray(),
        _ => []
    };

    // 兜底裁剪：超过 MaxDepth 的子树砍掉、超过 MaxCollectionItems 的数组截断，
    // **两种都把标记挂在父对象上、键名 `<子键>Truncated`**（数组不能给自己挂键，这就是选父对象的原因）。
    private static void Trim(JsonObject obj, DebugProjectionLimits limits, int depth)
    {
        if (depth >= limits.MaxDepth)
        {
            if (obj.Count == 0)
                return;

            var dropped = obj.Select(pair => pair.Key).ToArray();
            obj.Clear();
            foreach (var key in dropped)
                obj[$"{key}Truncated"] = true;
            return;
        }

        foreach (var key in obj.Select(pair => pair.Key).ToArray())
        {
            switch (obj[key])
            {
                case JsonArray array:
                    if (array.Count > limits.MaxCollectionItems)
                    {
                        while (array.Count > limits.MaxCollectionItems)
                            array.RemoveAt(array.Count - 1);
                        obj[$"{key}Truncated"] = true;
                    }

                    foreach (var item in array)
                        if (item is JsonObject child)
                            Trim(child, limits, depth + 1);
                    break;

                case JsonObject child:
                    Trim(child, limits, depth + 1);
                    break;
            }
        }
    }

    // 名字里是 Bytes 就真的按字节算：ToJsonString().Length 对非 ASCII 会少算一倍以上，
    // 而"封顶"这件事一旦按字符算就等于没封。
    private static int ByteCount(JsonNode node) => Encoding.UTF8.GetByteCount(node.ToJsonString());
}
