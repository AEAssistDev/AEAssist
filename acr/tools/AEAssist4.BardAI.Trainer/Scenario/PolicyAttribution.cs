using System.Globalization;

using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>归因账里的一格：一个动作 / 一个客观时间片上的原始威力（<c>DamageLog.Potency</c> 之和）。</summary>
/// <param name="Key">动作名（DoT 带 <c>dot:</c> 前缀）或零填充的客观时间片标签。</param>
/// <param name="Potency">落进这一格的全部伤害事件的原始威力之和。</param>
public sealed record AttributionSlice(string Key, double Potency);

/// <summary>配对归因差的一行：两侧在同一格上的原始威力与 Δ（候选 − 基线）。</summary>
/// <param name="Dimension">固定为 <c>action</c> 或 <c>window</c>。</param>
/// <param name="Delta">候选 − 基线；只在两侧整账都可读时才有这一行。</param>
public sealed record AttributionDelta(
    string Dimension,
    string Key,
    double BaselinePotency,
    double CandidatePotency,
    double Delta);

/// <summary>
/// C（尺子归因）的单副本**只读**账：把同一批 <see cref="DiagnosticDamageEvent"/> 按「动作」与
/// 「客观时间片」各切一刀。两刀都互斥且穷尽覆盖全部事件，所以
/// <c>Σ ByAction = Σ ByWindow = Total = Σ DamageLog.Potency = PolicyPotency</c>——
/// 这条恒等式是它敢当读数用的唯一依据（范本 <c>PlanRewardSplit.cs:7-10</c>）。
///
/// <para>
/// <c>judge=none</c>：只写进 <c>scenario-report.json</c> / <c>paired-report.json</c>，让人看见
/// 「一发延后 EA / 一个被浪费的 GCD」落在哪个动作、哪一段时间片；不进
/// <see cref="AEAssist4.BardAI.Trainer.EpisodeResult.ObjectiveValue"/>、不进配对判决、不替代整场 Δ、不改任何策略或世界时序。
/// 逐窗取事件 <c>AtMs</c> 所在的固定宽度时间片，两侧同一把尺子同一网格，不来自策略可见量、
/// 不是爆发窗、不新增 <c>if</c> 分支当策略。
/// </para>
/// </summary>
/// <param name="ByAction">逐动作切片，按动作名序数排序。</param>
/// <param name="ByWindow">逐客观时间片切片，按片起点升序。</param>
/// <param name="Total">整场威力；与 <c>SumPotency</c> 同一遍历顺序，逐位等于 <c>PolicyPotency</c>。</param>
/// <param name="WindowMs">客观时间片宽度（毫秒），两侧一致。</param>
/// <param name="IsReadable">false = 没接这条账（错误副本 / 老构造点），三段一起不可读，不补 0。</param>
public sealed record PolicyAttribution(
    IReadOnlyList<AttributionSlice> ByAction,
    IReadOnlyList<AttributionSlice> ByWindow,
    double Total,
    long WindowMs,
    bool IsReadable)
{
    /// <summary>客观时间片宽度（毫秒）；固定值保证两侧同一网格、配对可比、报告可复现。</summary>
    public const long DefaultWindowMs = 30_000;

    /// <summary>没接这条账的读数形状：空切片、Total 为 NaN、不可读。</summary>
    public static PolicyAttribution Unreadable { get; } =
        new([], [], double.NaN, DefaultWindowMs, false);

    /// <summary>
    /// 单遍遍历 <paramref name="log"/>，两刀同时切；动作命名委托与 <c>Tally</c> 同源
    /// （调用方传 <c>ScenarioRunner.ActionName</c>），保证逐动作口径与既有 <c>PolicyActions</c> 一致。
    /// 纯函数，不读世界、不采样、不额外跑重放。
    /// </summary>
    public static PolicyAttribution From(
        IReadOnlyList<DiagnosticDamageEvent> log,
        Func<long, bool, string> actionName,
        long windowMs = DefaultWindowMs)
    {
        var actions = new Dictionary<string, double>(StringComparer.Ordinal);
        var windows = new Dictionary<long, double>();
        // 与 ScenarioRunner.SumPotency 同一遍历顺序：Total 因此逐位等于 PolicyPotency。
        var total = 0d;
        foreach (var damage in log)
        {
            total += damage.Potency;
            var actionKey = actionName(damage.SourceId, damage.IsDot);
            actions.TryGetValue(actionKey, out var actionSum);
            actions[actionKey] = actionSum + damage.Potency;
            var start = damage.AtMs / windowMs * windowMs;
            windows.TryGetValue(start, out var windowSum);
            windows[start] = windowSum + damage.Potency;
        }

        return new PolicyAttribution(
            [.. actions.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new AttributionSlice(pair.Key, pair.Value))],
            [.. windows.OrderBy(pair => pair.Key)
                .Select(pair => new AttributionSlice(WindowKey(pair.Key, windowMs), pair.Value))],
            total,
            windowMs,
            IsReadable: true);
    }

    /// <summary>
    /// 两侧逐格相减。任一侧整账不可读 → 返回空列表（<c>不可评行不补 0</c>，照
    /// <c>PairedScenarioCommand.Both</c> 的纪律）；单个桶只在某一侧出现时按那一格**真实 0 威力**
    /// 计入（那是「这一格本来没有事件」，不是读数缺失），恒等式才不破。
    /// 可评时每个维度都满足 <c>Σ Δ = 候选 Total − 基线 Total = ΔPotency</c>。
    /// </summary>
    public static IReadOnlyList<AttributionDelta> Compare(
        PolicyAttribution baseline,
        PolicyAttribution candidate)
    {
        if (!baseline.IsReadable || !candidate.IsReadable)
            return [];

        var rows = new List<AttributionDelta>();
        Align(rows, "action", baseline.ByAction, candidate.ByAction);
        Align(rows, "window", baseline.ByWindow, candidate.ByWindow);
        return rows;
    }

    private static void Align(
        List<AttributionDelta> rows,
        string dimension,
        IReadOnlyList<AttributionSlice> baseline,
        IReadOnlyList<AttributionSlice> candidate)
    {
        var left = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var slice in baseline)
            left[slice.Key] = slice.Potency;
        var right = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var slice in candidate)
            right[slice.Key] = slice.Potency;

        // 取两侧键的并集：只在某一侧出现的桶，另一侧按 0 威力对齐，Δ 是那一格真实的全部差。
        var keys = new SortedSet<string>(left.Keys, StringComparer.Ordinal);
        keys.UnionWith(right.Keys);
        foreach (var key in keys)
        {
            var b = left.GetValueOrDefault(key);
            var c = right.GetValueOrDefault(key);
            rows.Add(new AttributionDelta(dimension, key, b, c, c - b));
        }
    }

    // 零填充保证字符串序即时间序，报告里逐窗按先后读；这是客观时间片、不是爆发窗。
    private static string WindowKey(long start, long windowMs) =>
        string.Create(CultureInfo.InvariantCulture, $"[{start:D9},{start + windowMs:D9})");
}
