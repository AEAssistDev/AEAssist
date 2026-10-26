namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从门槛文件（<see cref="BardThresholds"/>）里取 A7 门要判的行：**唯一身份是
/// <c>fights[].fight</c> 与 scenario 同名**。门槛文件里有几份副本就能判几场
/// （`config/thresholds-7.5.json` 是 `lindwurm` / `m1s` / `m2s`，由 `--suite=reference` 铺成场景）；
/// 找不到 = 合成场景，不判。
/// </summary>
internal static class BardKpiGateThresholds
{
    /// <summary>按 scenario 名找副本门槛；没有同名副本返回 null（synthetic / no-reference）。</summary>
    public static BardThresholdsFight? FindFight(BardThresholds thresholds, string scenario)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        for (var index = 0; index < thresholds.Fights.Count; index++)
        {
            if (string.Equals(thresholds.Fights[index].Fight, scenario, StringComparison.Ordinal))
                return thresholds.Fights[index];
        }

        return null;
    }
}
