using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 全宿主通用 Run 级跨阶段共享黑板只读视图（供职业时间轴脚本 <see cref="ITimelineJobContext"/> 等消费）。
/// 跨越同一 Pull 的全部转阶段持久保留，仅在 Run 代次变化复位时清空；热路径严格零堆分配。
/// </summary>
public interface IRunBlackboardRead
{
    /// <summary>当前绑定的 Run 代次编号。</summary>
    long RunGeneration { get; }

    /// <summary>尝试按名称读取字符串变量。</summary>
    bool TryGetVariable(string name, out string value);

    /// <summary>按名称读取字符串变量（不存在时返回默认值）。</summary>
    string GetVariable(string name, string defaultValue = "");

    /// <summary>尝试按名称读取布尔标志。</summary>
    bool TryGetFlag(string name, out bool value);

    /// <summary>按名称读取布尔标志（不存在时返回默认值）。</summary>
    bool GetFlag(string name, bool defaultValue = false);

    /// <summary>尝试按哈希键读取 64 位整数。</summary>
    bool TryGetInt(ulong keyHash, out long value);

    /// <summary>尝试按字符串键读取 64 位整数。</summary>
    bool TryGetInt(string key, out long value);

    /// <summary>按哈希键读取 64 位整数（不存在时返回默认值）。</summary>
    long GetInt(ulong keyHash, long defaultValue = 0L);

    /// <summary>按字符串键读取 64 位整数（不存在时返回默认值）。</summary>
    long GetInt(string key, long defaultValue = 0L);

    /// <summary>尝试按哈希键读取单精度浮点数。</summary>
    bool TryGetFloat(ulong keyHash, out float value);

    /// <summary>尝试按字符串键读取单精度浮点数。</summary>
    bool TryGetFloat(string key, out float value);

    /// <summary>按哈希键读取单精度浮点数（不存在时返回默认值）。</summary>
    float GetFloat(ulong keyHash, float defaultValue = 0f);

    /// <summary>按字符串键读取单精度浮点数（不存在时返回默认值）。</summary>
    float GetFloat(string key, float defaultValue = 0f);

    /// <summary>尝试按哈希键读取 XZ 二维坐标。</summary>
    bool TryGetVec2(ulong keyHash, out Vector2 value);

    /// <summary>尝试按字符串键读取 XZ 二维坐标。</summary>
    bool TryGetVec2(string key, out Vector2 value);

    /// <summary>按哈希键读取 XZ 二维坐标（不存在时返回默认值）。</summary>
    Vector2 GetVec2(ulong keyHash, Vector2 defaultValue = default);

    /// <summary>按字符串键读取 XZ 二维坐标（不存在时返回默认值）。</summary>
    Vector2 GetVec2(string key, Vector2 defaultValue = default);

    /// <summary>尝试按哈希键读取实体 ObjectId。</summary>
    bool TryGetEntityId(ulong keyHash, out ulong entityId);

    /// <summary>尝试按字符串键读取实体 ObjectId。</summary>
    bool TryGetEntityId(string key, out ulong entityId);

    /// <summary>按哈希键读取实体 ObjectId（不存在时返回 0）。</summary>
    ulong GetEntityId(ulong keyHash);

    /// <summary>按字符串键读取实体 ObjectId（不存在时返回 0）。</summary>
    ulong GetEntityId(string key);

    /// <summary>尝试按哈希键读取小队位掩码。</summary>
    bool TryGetMask(ulong keyHash, out SharedPartyBitMask mask);

    /// <summary>尝试按字符串键读取小队位掩码。</summary>
    bool TryGetMask(string key, out SharedPartyBitMask mask);

    /// <summary>按哈希键读取小队位掩码（不存在时返回空掩码）。</summary>
    SharedPartyBitMask GetMask(ulong keyHash);

    /// <summary>按字符串键读取小队位掩码（不存在时返回空掩码）。</summary>
    SharedPartyBitMask GetMask(string key);

    /// <summary>获取当前已记录的空间地标总数。</summary>
    int GetSpatialCount();

    /// <summary>按实体 ID 查询空间地标。</summary>
    bool TryGetSpatialByEntity(ulong entityId, out SharedSpatialMarker marker);

    /// <summary>按标签哈希批量读取空间地标写入调用方缓冲，返回写入条数（零堆分配）。</summary>
    int GetSpatialsByTag(ulong tagHash, Span<SharedSpatialMarker> buffer);

    /// <summary>按标签名批量读取空间地标写入调用方缓冲，返回写入条数（零堆分配）。</summary>
    int GetSpatialsByTag(string tag, Span<SharedSpatialMarker> buffer);

    /// <summary>获取当前全部空间地标的只读切片（零堆分配）。</summary>
    ReadOnlySpan<SharedSpatialMarker> GetAllSpatials();

    /// <summary>
    /// 按围绕中心 <paramref name="centerXZ"/> 相对参考北向 <paramref name="refNorthDirXZ"/> 的顺时针角度原地排序空间地标（零堆分配）。
    /// </summary>
    void SortClockwiseAround(Vector2 centerXZ, Vector2 refNorthDirXZ, Span<SharedSpatialMarker> markers);

    /// <summary>将数字通道（0..7）字节序列复制到调用方缓冲，返回写入字节数（零堆分配）。</summary>
    int GetSequence(int lane, Span<byte> buffer);

    /// <summary>获取数字通道（0..7）字节序列当前长度。</summary>
    int GetSequenceLength(int lane);

    /// <summary>获取数字通道（0..7）字节序列的只读切片（零堆分配）。</summary>
    ReadOnlySpan<byte> GetSequenceSpan(int lane);

    /// <summary>查看数字通道（0..7）队首字节。</summary>
    bool TryPeekSequenceByte(int lane, out byte value);

    /// <summary>按命名序列键将字节序列复制到调用方缓冲，返回写入字节数（零堆分配）。</summary>
    int GetSequence(string seqKey, Span<byte> buffer);

    /// <summary>按命名序列键哈希将字节序列复制到调用方缓冲，返回写入字节数（零堆分配）。</summary>
    int GetSequence(ulong seqKeyHash, Span<byte> buffer);

    /// <summary>获取命名序列当前长度。</summary>
    int GetSequenceLength(string seqKey);

    /// <summary>获取命名序列只读切片（零堆分配）。</summary>
    ReadOnlySpan<byte> GetSequenceSpan(string seqKey);

    /// <summary>查看命名序列队首字节。</summary>
    bool TryPeekSequenceByte(string seqKey, out byte value);
}

/// <summary>
/// 全宿主通用 Run 级跨阶段共享黑板读写接口（供副本感知脚本 <see cref="ITimelineEncounterContext"/> 与 Trust 共同读写）。
/// </summary>
public interface IRunBlackboard : IRunBlackboardRead
{
    /// <summary>写入字符串变量。</summary>
    bool SetVariable(string name, string value, string? source = null);

    /// <summary>写入布尔标志。</summary>
    bool SetFlag(string name, bool value, string? source = null);

    /// <summary>按哈希键写入 64 位整数。</summary>
    bool SetInt(ulong keyHash, long value, string? source = null);

    /// <summary>按字符串键写入 64 位整数。</summary>
    bool SetInt(string key, long value, string? source = null);

    /// <summary>按哈希键写入单精度浮点数。</summary>
    bool SetFloat(ulong keyHash, float value, string? source = null);

    /// <summary>按字符串键写入单精度浮点数。</summary>
    bool SetFloat(string key, float value, string? source = null);

    /// <summary>按哈希键写入 XZ 二维坐标。</summary>
    bool SetVec2(ulong keyHash, Vector2 value, string? source = null);

    /// <summary>按字符串键写入 XZ 二维坐标。</summary>
    bool SetVec2(string key, Vector2 value, string? source = null);

    /// <summary>按哈希键写入实体 ObjectId。</summary>
    bool SetEntityId(ulong keyHash, ulong entityId, string? source = null);

    /// <summary>按字符串键写入实体 ObjectId。</summary>
    bool SetEntityId(string key, ulong entityId, string? source = null);

    /// <summary>按哈希键写入小队位掩码。</summary>
    bool SetMask(ulong keyHash, SharedPartyBitMask mask, string? source = null);

    /// <summary>按字符串键写入小队位掩码。</summary>
    bool SetMask(string key, SharedPartyBitMask mask, string? source = null);

    /// <summary>追加一条空间地标记录；槽位满时返回 false。</summary>
    bool RecordSpatial(
        string tag,
        ulong entityId,
        uint dataId,
        Vector2 posXZ,
        float facingRad,
        string phaseId,
        float recordedAtSec,
        uint flags = 0,
        bool exposeToRadar = false,
        string? radarLabel = null,
        string? source = null);

    /// <summary>按实体 ID 更新已有地标或新增地标（保留原始生成序号与首见阶段）。</summary>
    bool UpsertSpatialByEntity(
        string tag,
        ulong entityId,
        uint dataId,
        Vector2 posXZ,
        float facingRad,
        string phaseId,
        float recordedAtSec,
        uint flags = 0,
        bool exposeToRadar = false,
        string? radarLabel = null,
        string? source = null);

    /// <summary>按实体 ID 移除空间地标（保持剩余地标相对顺序）。</summary>
    bool RemoveSpatialByEntity(ulong entityId, string? source = null);

    /// <summary>向数字通道（0..7）尾端压入一个字节。</summary>
    bool PushSequenceByte(int lane, byte value, string? source = null);

    /// <summary>从数字通道（0..7）队首弹出一个字节。</summary>
    bool TryPopSequenceByte(int lane, out byte value, string? source = null);

    /// <summary>清空数字通道（0..7）字节序列。</summary>
    void ClearSequence(int lane, string? source = null);

    /// <summary>向命名序列尾端压入一个字节（例如台词/俯冲/麻将序列）。</summary>
    bool PushSequenceByte(string seqKey, byte value, string? source = null);

    /// <summary>从命名序列队首弹出一个字节。</summary>
    bool TryPopSequenceByte(string seqKey, out byte value, string? source = null);

    /// <summary>清空命名序列。</summary>
    void ClearSequence(string seqKey, string? source = null);

    /// <summary>切换至新 Run 代次并清空全部持久化状态（零堆分配）。</summary>
    void Reset(long runGeneration);
}
