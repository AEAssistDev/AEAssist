using AEAssist4.BardAI.Trainer.Scenario;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 偏离测量的前缀威力：只转发，不自己求和。取数必须是 <see cref="ScenarioRunner"/> 为 `eval scenario --window`
/// 算出的 <see cref="ScenarioReplicaReading.PolicyWindowPotency"/>；另起一份求和会让两边过滤条件各自演化。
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
        // 请求了窗口却没有前缀读数，说明两侧口径又分叉了：不许静默退回整场。
        if (reading.WindowMs is not null)
        {
            throw new InvalidDataException(
                $"window {reading.WindowMs} was requested for set '{reading.Set}' but no prefix potency was reported; "
                + "the deviation ruler and the eval scenario window would no longer be the same measurement.");
        }

        return reading.PolicyPotency;
    }
}
