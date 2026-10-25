namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 参考侧的一段半开区间 <c>[StartMs, EndMs)</c>：buff 覆盖、DoT 覆盖、被迫空转都用它表示。
/// **<c>EndMs &gt; StartMs</c> 才有效**——零长度段是"施加与移除同一刻"这类噪声，
/// 让它进集合会让 <see cref="Contains"/> 的边界语义与逐帧读数的连续性同时变坏。
/// </summary>
/// <param name="StartMs">起点（含），相对战斗开始的毫秒。</param>
/// <param name="EndMs">终点（不含），相对战斗开始的毫秒。</param>
internal readonly record struct BardReferenceKpiSpan(long StartMs, long EndMs)
{
    /// <summary>这一段是否有正长度。</summary>
    public bool IsValid => EndMs > StartMs;

    /// <summary>长度（毫秒；无效段为 0）。</summary>
    public long LengthMs => EndMs > StartMs ? EndMs - StartMs : 0L;

    /// <summary>某个时刻是否落在段内（半开区间：起点含、终点不含）。</summary>
    public bool Contains(long atMs) => EndMs > StartMs && atMs >= StartMs && atMs < EndMs;
}
