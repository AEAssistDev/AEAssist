using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Cache;

namespace AEAssist4.CombatRoutine.DataPipeline.Facts;

/// <summary>
/// 从 `artifacts/codegen/facts.json` 读出的动作类别表，供参考序列归一化判 `kind` / `mapped`。
///
/// <para>
/// 为什么读文件而不是引用技能表：本工程只允许 BCL（`DataBoundaryTests` 钉住），
/// 而 `SimulatedActionSpecs.BardDefaults` 在模拟世界里——引用它就是循环论证。
/// facts.json 是 `facts-export` 从那张表导出的产物，读产物不违反边界，
/// 也不会出现第二份判据：`kind` 只有这一个来源。
/// </para>
/// <para>
/// 口径与 `FflogsSequenceImporter.Classify` 逐条对齐（同一个 guid 必须给同一个答案）：
/// 表内 ⇒ 按表声明的类别、`mapped=true`；表外 ⇒ guid ≥ <see cref="ItemGuidFloor"/> 记 `item`、
/// 否则记 `unknown`，两者 `mapped=false`。facts.json 只导出 gcd / ogcd 两类，
/// 所以表内类别就是这两档。
/// </para>
/// </summary>
public sealed class FactsActionTable
{
    /// <summary>`facts-export` 的默认产物路径（与 `FactsCodegen.DefaultInput` 同一个数）。</summary>
    public const string DefaultPath = "artifacts/codegen/facts.json";

    /// <summary>大 guid 视作道具的下界（与 `FflogsSequenceImporter.ItemGuidFloor` 同值）。</summary>
    public const long ItemGuidFloor = 1_000_000;

    private readonly Dictionary<uint, string> _kinds;

    private FactsActionTable(string factsHash, string gameVersion, Dictionary<uint, string> kinds)
    {
        FactsHash = factsHash;
        GameVersion = gameVersion;
        _kinds = kinds;
    }

    /// <summary>facts.json 自报的 `factsHash`（空 = 文件里没有这一栏，不猜）。</summary>
    public string FactsHash { get; }

    /// <summary>facts.json 自报的 `gameVersion`（空 = 文件里没有这一栏）。</summary>
    public string GameVersion { get; }

    /// <summary>表内动作条数。</summary>
    public int Count => _kinds.Count;

    /// <summary>只读快照（哈希与统计用；顺序不保证，调用方自己排）。</summary>
    public IReadOnlyDictionary<uint, string> Entries => _kinds;

    /// <summary>读一份 facts.json；形状不对就带路径抛出，不猜默认值。</summary>
    public static FactsActionTable Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new InvalidDataException($"facts file not found: {path}");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{path} is not valid JSON.", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{path}: root must be an object.");
            if (!root.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{path}: missing 'actions' array.");

            var kinds = new Dictionary<uint, string>();
            var index = 0;
            foreach (var action in actions.EnumerateArray())
            {
                index++;
                if (action.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{path}: actions[{index}] is not an object.");

                var id = FflogsCacheJson.ReadUInt(action, "id")
                    ?? throw new InvalidDataException($"{path}: actions[{index}] has no numeric id.");
                var kind = FflogsCacheJson.ReadString(action, "kind");
                if (kind is not ("gcd" or "ogcd" or "item" or "potion"))
                {
                    throw new InvalidDataException(
                        $"{path}: actions[{index}] (id={id}) has unsupported kind '{kind}'.");
                }

                // 同 id 重复声明是表自己的 bug；覆盖即可见（与 `SpecTable` 同样的取舍）。
                kinds[id] = kind;
            }

            if (kinds.Count == 0)
                throw new InvalidDataException($"{path}: 'actions' is empty.");

            return new FactsActionTable(
                FflogsCacheJson.ReadString(root, "factsHash") ?? string.Empty,
                FflogsCacheJson.ReadString(root, "gameVersion") ?? string.Empty,
                kinds);
        }
    }

    /// <summary>guid → (kind, mapped)。表内按表声明；表外按 <see cref="ItemGuidFloor"/> 分 item / unknown。</summary>
    public (string Kind, bool Mapped) Classify(long guid)
    {
        if (guid is > 0 and <= uint.MaxValue && _kinds.TryGetValue((uint)guid, out var kind))
            return (kind, true);

        return (guid >= ItemGuidFloor ? "item" : "unknown", false);
    }
}
