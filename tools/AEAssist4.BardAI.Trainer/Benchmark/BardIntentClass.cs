using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 意图分类的**唯一一处**：FFLogs 的 guid 与包内的动作 key 都在这里落到同一个 <see cref="BardIntent"/>。
/// 意图一致率的两侧（重放的解析臂 / 我们的策略臂）都调 <see cref="Classify"/>，不各写一张表——
/// 两张表迟早会漂，而漂了之后读数只会变得"更好看"，不会有任何东西红。
///
/// 口径来自 `tools/AEAssist4.BardAI.Trainer/AGENTS.md` §1：
///   * 只看 GCD（调用方先按 lane 过滤；oGCD 是 A3 的事）；
///   * 按**动作类别**判，不看这一发是否落在爆发窗里——窗只用来分桶；
///   * `Filler` 是"其余 GCD"的默认值，所以表外的 GCD 一定是 Filler，不是"未知"。
///
/// 防御类五个动作在我们的 catalog 里是 oGCD，进不了 GCD lane，所以它们在混淆矩阵里恒为 0；
/// 表里保留它们是为了口径完整（"解析里几乎不出现"不等于分类表可以缺一类）。
/// </summary>
public static class BardIntentClass
{
    /// <summary>表里的一行：规范动作 id、包内 key、意图。id 是游戏 guid，两侧取的是同一个数。</summary>
    public readonly record struct Entry(uint CanonicalId, string Key, BardIntent Intent);

    /// <summary>guid / key 对照表。顺序不影响分类，只影响这一行读起来顺不顺。</summary>
    public static readonly IReadOnlyList<Entry> Entries =
    [
        // 爆发 GCD：动作类别本身就是爆发，与是否在窗内无关。
        new(16496, "apex-arrow", BardIntent.Burst),
        new(25784, "blast-arrow", BardIntent.Burst),
        new(36976, "resonant-arrow", BardIntent.Burst),
        new(36977, "radiant-encore", BardIntent.Burst),
        // DoT 动作：两条 DoT + 一次刷两条的伶牙俐齿。
        new(7407, "stormbite", BardIntent.Maintain),
        new(7406, "caustic-bite", BardIntent.Maintain),
        new(3560, "iron-jaws", BardIntent.Maintain),
        // 防御动作（我们的 catalog 里那五个）。解析里几乎不出现，但口径要完整。
        new(7405, "troubadour", BardIntent.Defend),
        new(7408, "natures-minne", BardIntent.Defend),
        new(3561, "wardens-paean", BardIntent.Defend),
        new(7541, "second-wind", BardIntent.Defend),
        new(7548, "arms-length", BardIntent.Defend),
        // 填充：spec 点名的那三条。碎心箭（36975）在 spec 的 Filler 行里，但它在我们的 catalog 里是
        // oGCD，所以它实际不会出现在任何一侧的 GCD 记录里；留着它是为了把 spec 那张表照抄完整。
        new(16495, "burst-shot", BardIntent.Filler),
        new(36975, "heartbreak-shot", BardIntent.Filler),
        new(7409, "refulgent-arrow", BardIntent.Filler),
    ];

    private static readonly Dictionary<uint, Entry> ById = BuildById();
    private static readonly Dictionary<string, Entry> ByKey = BuildByKey();

    /// <summary>意图数量（矩阵的行列数）。顺序就是 <see cref="BardIntent"/> 的枚举序号。</summary>
    public static int IntentCount => Enum.GetValues<BardIntent>().Length;

    /// <summary>按规范动作 id 分类。表外 = 其余 GCD = <see cref="BardIntent.Filler"/>。</summary>
    public static BardIntent Classify(uint canonicalId) =>
        ById.TryGetValue(canonicalId, out var entry) ? entry.Intent : BardIntent.Filler;

    /// <summary>按包内 key 分类。生产路径走 id，这条只给测试与人工核对。</summary>
    public static bool TryClassify(string key, out BardIntent intent)
    {
        if (ByKey.TryGetValue(key, out var entry))
        {
            intent = entry.Intent;
            return true;
        }

        intent = BardIntent.Filler;
        return false;
    }

    // 同 id / 同 key 写两次就是表本身矛盾：`Add` 会抛（静态构造失败），而不是让后一行静默覆盖前一行。
    private static Dictionary<uint, Entry> BuildById()
    {
        var map = new Dictionary<uint, Entry>(Entries.Count);
        foreach (var entry in Entries)
            map.Add(entry.CanonicalId, entry);
        return map;
    }

    private static Dictionary<string, Entry> BuildByKey()
    {
        var map = new Dictionary<string, Entry>(Entries.Count, StringComparer.Ordinal);
        foreach (var entry in Entries)
            map.Add(entry.Key, entry);
        return map;
    }
}
