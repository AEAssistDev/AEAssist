using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Bard;

/// <summary>诗人量谱辅助扩展方法。</summary>
public static class BardGaugeExtensions
{
    /// <summary>诗人已持有的尾声数（0-3）。定长槽里数非 None 的个数。</summary>
    public static int CodaCount(this in BardGauge gauge)
        => (gauge.Coda1 != BardCoda.None ? 1 : 0)
         + (gauge.Coda2 != BardCoda.None ? 1 : 0)
         + (gauge.Coda3 != BardCoda.None ? 1 : 0);
}
