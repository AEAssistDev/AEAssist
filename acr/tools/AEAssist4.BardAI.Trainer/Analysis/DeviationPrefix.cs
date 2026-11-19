using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 偏离测量的前缀威力：**只转发，不自己求和**。
///
/// <para>
/// 取数必须是 <see cref="ScenarioRunner"/> 为 `eval scenario --window` 算出来的那一个字段
/// （<see cref="ScenarioReplicaReading.PolicyWindowPotency"/>）。这里曾经另有一份 `DamageLog` 求和
/// （旧 `DeviationPotency.Prefix`）：两边的过滤条件与取数当时恰好相同、读数也相同，但两份实现各自
/// 演化以后，「A 手比 B 手多 +305 威力」就会在两个工具里变成两句话。现在只有一条路径。
/// </para>
/// </summary>
internal static class DeviationPrefix
{
    /// <summary>`--prefix-ms` 转 <see cref="ScenarioRunner"/> 的窗口：≤ 0 表示整场（不传窗口，读整场威力）。</summary>
    public static long? Window(long prefixMs) => prefixMs > 0 ? prefixMs : null;

    /// <summary>读一次重放的前缀威力；与 `eval scenario` 的 `WindowRatio` 同源（同一个字段）。</summary>
    public static double Of(ScenarioReplicaReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (reading.PolicyWindowPotency is { } windowed)
            return windowed;
        // 请求了窗口却没有前缀读数，说明两侧口径又分叉了：不许静默退回整场（那会让读数看着完全正常）。
        if (reading.WindowMs is not null)
        {
            throw new InvalidDataException(
                $"window {reading.WindowMs} was requested for set '{reading.Set}' but no prefix potency was reported; "
                + "the deviation ruler and the eval scenario window would no longer be the same measurement.");
        }

        return reading.PolicyPotency;
    }
}
