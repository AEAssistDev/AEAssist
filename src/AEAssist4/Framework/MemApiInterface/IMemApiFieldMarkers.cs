namespace AEAssist4.Framework.MemApi;

/// <summary>
/// 场地标点（A–D、1–4）读写 MemApi 接口。
/// 脱离游戏进程或未就绪时所有读取/写入均返回 <see langword="false"/>。
/// </summary>
public interface IMemApiFieldMarkers
{
    /// <summary>游戏原生场地标点槽位总数（A、B、C、D、1、2、3、4）。</summary>
    public const int SlotCount = 8;

    /// <summary>读取当前 8 个场地标点的完整状态。</summary>
    bool TryReadAll(Span<FieldMarkerState> destination);

    /// <summary>放置指定槽位的公开场地标点（毫米整数坐标）。</summary>
    bool Place(int slotIndex, int xMm, int yMm, int zMm);

    /// <summary>清除指定槽位的公开场地标点。</summary>
    bool Clear(int slotIndex);

    /// <summary>一次性批量放置 8 个场地标点预设（含未激活槽位的清除）。</summary>
    bool PlacePreset(ReadOnlySpan<FieldMarkerState> markers);
}
