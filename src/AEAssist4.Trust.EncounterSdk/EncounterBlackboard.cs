using System.Numerics;
using System.Runtime.CompilerServices;

namespace AEAssist4.Trust.EncounterSdk;

/// <summary>定长 8 槽空间地标内联栈缓冲（支持含字符串字段的托管值类型，零堆分配）。</summary>
[InlineArray(8)]
public struct SpatialMarkerBuffer8
{
    private PersistedSpatialMarker _element0;
}

/// <summary>定长 32 槽空间地标内联栈缓冲（匹配 <see cref="EncounterBlackboard.MaxSpatialMarkers"/>，零堆分配）。</summary>
[InlineArray(EncounterBlackboard.MaxSpatialMarkers)]
public struct SpatialMarkerBuffer32
{
    private PersistedSpatialMarker _element0;
}

/// <summary>
/// 跨阶段持久化的空间地标记录（例如绝巴哈 P1 拘束器坐标在 P3/P4/P5 持续读取）。
/// </summary>
public readonly struct PersistedSpatialMarker
{
    /// <summary>标签的确定性 64 位 FNV-1a 哈希。</summary>
    public ulong TagHash { get; init; }

    /// <summary>标签名（ASCII 标识，如 "neurolink"）。</summary>
    public string Tag { get; init; }

    /// <summary>关联实体 ObjectId（静态坐标点可为 0）。</summary>
    public ulong EntityId { get; init; }

    /// <summary>实体 DataId。</summary>
    public uint DataId { get; init; }

    /// <summary>世界 XZ 坐标。</summary>
    public Vector2 PosXZ { get; init; }

    /// <summary>记录时的朝向弧度。</summary>
    public float FacingRad { get; init; }

    /// <summary>全局递增生成序号（用于同方位排序稳定性）。</summary>
    public int SpawnOrder { get; init; }

    /// <summary>首次记录时所属阶段 ID。</summary>
    public string PhaseId { get; init; }

    /// <summary>记录时刻（秒）。</summary>
    public float RecordedAtSec { get; init; }

    /// <summary>自定义位标志。</summary>
    public uint Flags { get; init; }

    /// <summary>是否自动暴露给 2D 战术雷达渲染。</summary>
    public bool ExposeToRadar { get; init; }

    /// <summary>2D 雷达显示短标签（如 "NL-1"）。</summary>
    public string RadarLabel { get; init; }
}

/// <summary>
/// Pull 级跨阶段持久黑板：跨越同一把战斗的全部转阶段永久保留，仅在 <see cref="ResetRun"/> 时清空。
/// 所有读写与排序操作均使用预分配定长槽位，稳态热路径 0 B 堆分配。
/// </summary>
public sealed class EncounterBlackboard
{
    /// <summary>空间地标注册表定长容量。</summary>
    public const int MaxSpatialMarkers = 32;

    /// <summary>字节序列注册表通道数。</summary>
    public const int MaxSequenceLanes = 8;

    /// <summary>每条字节序列最大长度。</summary>
    public const int MaxSequenceLength = 16;

    /// <summary>每类标量/向量键值槽位定长容量。</summary>
    public const int MaxKeySlots = 64;

    private readonly PersistedSpatialMarker[] _spatials = new PersistedSpatialMarker[MaxSpatialMarkers];
    private int _spatialCount;
    private int _nextSpawnOrder;

    private readonly byte[] _sequenceBuffer = new byte[MaxSequenceLanes * MaxSequenceLength];
    private readonly int[] _sequenceLengths = new int[MaxSequenceLanes];

    private readonly ulong[] _maskKeys = new ulong[MaxKeySlots];
    private readonly PartyBitMask[] _maskValues = new PartyBitMask[MaxKeySlots];
    private int _maskCount;

    private readonly ulong[] _intKeys = new ulong[MaxKeySlots];
    private readonly long[] _intValues = new long[MaxKeySlots];
    private int _intCount;

    private readonly ulong[] _floatKeys = new ulong[MaxKeySlots];
    private readonly float[] _floatValues = new float[MaxKeySlots];
    private int _floatCount;

    private readonly ulong[] _vecKeys = new ulong[MaxKeySlots];
    private readonly Vector2[] _vecValues = new Vector2[MaxKeySlots];
    private int _vecCount;

    private readonly ulong[] _entityKeys = new ulong[MaxKeySlots];
    private readonly ulong[] _entityValues = new ulong[MaxKeySlots];
    private int _entityCount;

    /// <summary>当前已记录的空间地标数量。</summary>
    public int SpatialCount => _spatialCount;

    /// <summary>整把战斗重置时清空所有跨阶段持久化状态（零堆分配）。</summary>
    public void ResetRun()
    {
        Array.Clear(_spatials, 0, _spatialCount);
        _spatialCount = 0;
        _nextSpawnOrder = 0;

        Array.Clear(_sequenceBuffer, 0, _sequenceBuffer.Length);
        Array.Clear(_sequenceLengths, 0, _sequenceLengths.Length);

        Array.Clear(_maskKeys, 0, _maskCount);
        Array.Clear(_maskValues, 0, _maskCount);
        _maskCount = 0;

        Array.Clear(_intKeys, 0, _intCount);
        Array.Clear(_intValues, 0, _intCount);
        _intCount = 0;

        Array.Clear(_floatKeys, 0, _floatCount);
        Array.Clear(_floatValues, 0, _floatCount);
        _floatCount = 0;

        Array.Clear(_vecKeys, 0, _vecCount);
        Array.Clear(_vecValues, 0, _vecCount);
        _vecCount = 0;

        Array.Clear(_entityKeys, 0, _entityCount);
        Array.Clear(_entityValues, 0, _entityCount);
        _entityCount = 0;
    }

    // ─────────────────────────── SpatialRegistry（32 槽） ───────────────────────────

    /// <summary>追加一条空间地标记录；槽位满时返回 false。</summary>
    public bool RecordSpatial(
        string tag,
        ulong entityId,
        uint dataId,
        Vector2 posXZ,
        float facingRad,
        string phaseId,
        float recordedAtSec,
        uint flags = 0,
        bool exposeToRadar = false,
        string? radarLabel = null)
    {
        if (_spatialCount >= MaxSpatialMarkers)
            return false;

        var tagSafe = tag ?? string.Empty;
        var marker = new PersistedSpatialMarker
        {
            TagHash = SdkMath.Fnv1a64(tagSafe),
            Tag = tagSafe,
            EntityId = entityId,
            DataId = dataId,
            PosXZ = posXZ,
            FacingRad = facingRad,
            SpawnOrder = ++_nextSpawnOrder,
            PhaseId = phaseId ?? string.Empty,
            RecordedAtSec = recordedAtSec,
            Flags = flags,
            ExposeToRadar = exposeToRadar,
            RadarLabel = radarLabel ?? string.Empty
        };
        _spatials[_spatialCount++] = marker;
        return true;
    }

    /// <summary>按 <paramref name="entityId"/> 更新已有地标或新增地标（保留原始 <see cref="PersistedSpatialMarker.SpawnOrder"/> 与阶段）。</summary>
    public bool UpsertSpatialByEntity(
        string tag,
        ulong entityId,
        uint dataId,
        Vector2 posXZ,
        float facingRad,
        string phaseId,
        float recordedAtSec,
        uint flags = 0,
        bool exposeToRadar = false,
        string? radarLabel = null)
    {
        var tagSafe = tag ?? string.Empty;
        var tagHash = SdkMath.Fnv1a64(tagSafe);

        if (entityId != 0UL)
        {
            for (var i = 0; i < _spatialCount; i++)
            {
                if (_spatials[i].EntityId == entityId)
                {
                    var existing = _spatials[i];
                    _spatials[i] = new PersistedSpatialMarker
                    {
                        TagHash = tagHash,
                        Tag = tagSafe,
                        EntityId = entityId,
                        DataId = dataId,
                        PosXZ = posXZ,
                        FacingRad = facingRad,
                        SpawnOrder = existing.SpawnOrder,
                        PhaseId = string.IsNullOrEmpty(existing.PhaseId) ? (phaseId ?? string.Empty) : existing.PhaseId,
                        RecordedAtSec = recordedAtSec,
                        Flags = flags,
                        ExposeToRadar = exposeToRadar,
                        RadarLabel = string.IsNullOrEmpty(radarLabel) ? existing.RadarLabel : radarLabel
                    };
                    return true;
                }
            }
        }

        return RecordSpatial(tagSafe, entityId, dataId, posXZ, facingRad, phaseId, recordedAtSec, flags, exposeToRadar, radarLabel);
    }

    /// <summary>按实体 ID 查询空间地标。</summary>
    public bool TryGetSpatialByEntity(ulong entityId, out PersistedSpatialMarker marker)
    {
        if (entityId != 0UL)
        {
            for (var i = 0; i < _spatialCount; i++)
            {
                if (_spatials[i].EntityId == entityId)
                {
                    marker = _spatials[i];
                    return true;
                }
            }
        }
        marker = default;
        return false;
    }

    /// <summary>按实体 ID 移除空间地标（保持剩余地标相对顺序）。</summary>
    public bool RemoveSpatialByEntity(ulong entityId)
    {
        if (entityId == 0UL)
            return false;

        for (var i = 0; i < _spatialCount; i++)
        {
            if (_spatials[i].EntityId != entityId)
                continue;

            var remaining = _spatialCount - i - 1;
            if (remaining > 0)
                Array.Copy(_spatials, i + 1, _spatials, i, remaining);
            _spatials[--_spatialCount] = default;
            return true;
        }
        return false;
    }

    /// <summary>按标签哈希批量读取空间地标写入调用方 <paramref name="buffer"/>，返回写入条数（零堆分配）。</summary>
    public int GetSpatialsByTag(ulong tagHash, Span<PersistedSpatialMarker> buffer)
    {
        var written = 0;
        for (var i = 0; i < _spatialCount && written < buffer.Length; i++)
        {
            if (_spatials[i].TagHash == tagHash)
                buffer[written++] = _spatials[i];
        }
        return written;
    }

    /// <summary>按标签名批量读取空间地标写入调用方 <paramref name="buffer"/>，返回写入条数（零堆分配）。</summary>
    public int GetSpatialsByTag(string tag, Span<PersistedSpatialMarker> buffer) =>
        GetSpatialsByTag(SdkMath.Fnv1a64(tag), buffer);

    /// <summary>获取全部空间地标的只读切片（零堆分配）。</summary>
    public ReadOnlySpan<PersistedSpatialMarker> AllSpatials => _spatials.AsSpan(0, _spatialCount);

    /// <summary>
    /// 按围绕中心 <paramref name="centerXZ"/> 相对参考北向 <paramref name="refNorthDirXZ"/> 的顺时针角度原地排序地标（零堆分配）。
    /// 同角度按 <see cref="PersistedSpatialMarker.SpawnOrder"/> 稳定升序打破平手。
    /// </summary>
    public static void SortClockwiseAround(
        Vector2 centerXZ,
        Vector2 refNorthDirXZ,
        Span<PersistedSpatialMarker> markers)
    {
        if (markers.Length <= 1)
            return;

        // 插入排序：最大仅 32 槽，栈上零分配且保证严格稳定性。
        Span<float> angles = stackalloc float[markers.Length];
        for (var i = 0; i < markers.Length; i++)
            angles[i] = SdkMath.ClockwiseAngleAround(centerXZ, refNorthDirXZ, markers[i].PosXZ);

        for (var i = 1; i < markers.Length; i++)
        {
            var keyMarker = markers[i];
            var keyAngle = angles[i];
            var j = i - 1;
            while (j >= 0 && (angles[j] > keyAngle + 1e-5f ||
                              (MathF.Abs(angles[j] - keyAngle) <= 1e-5f && markers[j].SpawnOrder > keyMarker.SpawnOrder)))
            {
                markers[j + 1] = markers[j];
                angles[j + 1] = angles[j];
                j--;
            }
            markers[j + 1] = keyMarker;
            angles[j + 1] = keyAngle;
        }
    }

    // ─────────────────────────── SequenceRegistry（8 × 16 B） ───────────────────────────

    /// <summary>向指定序列通道（0..7）尾端压入一个字节（例如台词/俯冲/麻将序列）。</summary>
    public bool PushSequenceByte(int lane, byte value)
    {
        if ((uint)lane >= MaxSequenceLanes)
            return false;

        var len = _sequenceLengths[lane];
        if (len >= MaxSequenceLength)
            return false;

        _sequenceBuffer[(lane * MaxSequenceLength) + len] = value;
        _sequenceLengths[lane] = len + 1;
        return true;
    }

    /// <summary>查看指定序列通道队首字节。</summary>
    public bool TryPeekSequenceByte(int lane, out byte value)
    {
        if ((uint)lane < MaxSequenceLanes && _sequenceLengths[lane] > 0)
        {
            value = _sequenceBuffer[lane * MaxSequenceLength];
            return true;
        }
        value = 0;
        return false;
    }

    /// <summary>从指定序列通道队首弹出一个字节。</summary>
    public bool TryPopSequenceByte(int lane, out byte value)
    {
        if ((uint)lane >= MaxSequenceLanes || _sequenceLengths[lane] <= 0)
        {
            value = 0;
            return false;
        }

        var baseOffset = lane * MaxSequenceLength;
        value = _sequenceBuffer[baseOffset];
        var len = _sequenceLengths[lane] - 1;
        for (var i = 0; i < len; i++)
            _sequenceBuffer[baseOffset + i] = _sequenceBuffer[baseOffset + i + 1];
        _sequenceBuffer[baseOffset + len] = 0;
        _sequenceLengths[lane] = len;
        return true;
    }

    /// <summary>获取指定序列通道当前长度。</summary>
    public int GetSequenceLength(int lane) =>
        (uint)lane < MaxSequenceLanes ? _sequenceLengths[lane] : 0;

    /// <summary>获取指定序列通道内容的只读切片。</summary>
    public ReadOnlySpan<byte> GetSequenceSpan(int lane)
    {
        if ((uint)lane >= MaxSequenceLanes)
            return ReadOnlySpan<byte>.Empty;
        return _sequenceBuffer.AsSpan(lane * MaxSequenceLength, _sequenceLengths[lane]);
    }

    /// <summary>清空指定序列通道。</summary>
    public void ClearSequence(int lane)
    {
        if ((uint)lane >= MaxSequenceLanes)
            return;
        Array.Clear(_sequenceBuffer, lane * MaxSequenceLength, _sequenceLengths[lane]);
        _sequenceLengths[lane] = 0;
    }

    // ─────────────────────────── 定长标量/位掩码/向量/实体键值槽 ───────────────────────────

    /// <summary>写入小队位掩码（按哈希键）。</summary>
    public bool SetBitMask(ulong keyHash, PartyBitMask value) =>
        UpsertSlot(_maskKeys, _maskValues, ref _maskCount, keyHash, value);

    /// <summary>写入小队位掩码（按字符串键）。</summary>
    public bool SetBitMask(string key, PartyBitMask value) =>
        SetBitMask(SdkMath.Fnv1a64(key), value);

    /// <summary>读取小队位掩码（不存在返回空掩码）。</summary>
    public PartyBitMask GetBitMask(ulong keyHash) =>
        TryGetSlot(_maskKeys, _maskValues, _maskCount, keyHash, out var value) ? value : PartyBitMask.Empty;

    /// <summary>读取小队位掩码（按字符串键）。</summary>
    public PartyBitMask GetBitMask(string key) => GetBitMask(SdkMath.Fnv1a64(key));

    /// <summary>写入 64 位整数。</summary>
    public bool SetInt64(ulong keyHash, long value) =>
        UpsertSlot(_intKeys, _intValues, ref _intCount, keyHash, value);

    /// <summary>写入 64 位整数（按字符串键）。</summary>
    public bool SetInt64(string key, long value) => SetInt64(SdkMath.Fnv1a64(key), value);

    /// <summary>尝试读取 64 位整数。</summary>
    public bool TryGetInt64(ulong keyHash, out long value) =>
        TryGetSlot(_intKeys, _intValues, _intCount, keyHash, out value);

    /// <summary>读取 64 位整数（不存在返回默认值）。</summary>
    public long GetInt64(ulong keyHash, long defaultValue = 0L) =>
        TryGetSlot(_intKeys, _intValues, _intCount, keyHash, out var value) ? value : defaultValue;

    /// <summary>读取 64 位整数（按字符串键）。</summary>
    public long GetInt64(string key, long defaultValue = 0L) => GetInt64(SdkMath.Fnv1a64(key), defaultValue);

    /// <summary>写入单精度浮点数。</summary>
    public bool SetFloat(ulong keyHash, float value) =>
        UpsertSlot(_floatKeys, _floatValues, ref _floatCount, keyHash, value);

    /// <summary>写入单精度浮点数（按字符串键）。</summary>
    public bool SetFloat(string key, float value) => SetFloat(SdkMath.Fnv1a64(key), value);

    /// <summary>尝试读取单精度浮点数。</summary>
    public bool TryGetFloat(ulong keyHash, out float value) =>
        TryGetSlot(_floatKeys, _floatValues, _floatCount, keyHash, out value);

    /// <summary>读取单精度浮点数（不存在返回默认值）。</summary>
    public float GetFloat(ulong keyHash, float defaultValue = 0f) =>
        TryGetSlot(_floatKeys, _floatValues, _floatCount, keyHash, out var value) ? value : defaultValue;

    /// <summary>读取单精度浮点数（按字符串键）。</summary>
    public float GetFloat(string key, float defaultValue = 0f) => GetFloat(SdkMath.Fnv1a64(key), defaultValue);

    /// <summary>写入二维坐标。</summary>
    public bool SetVector2(ulong keyHash, Vector2 value) =>
        UpsertSlot(_vecKeys, _vecValues, ref _vecCount, keyHash, value);

    /// <summary>写入二维坐标（按字符串键）。</summary>
    public bool SetVector2(string key, Vector2 value) => SetVector2(SdkMath.Fnv1a64(key), value);

    /// <summary>尝试读取二维坐标。</summary>
    public bool TryGetVector2(ulong keyHash, out Vector2 value) =>
        TryGetSlot(_vecKeys, _vecValues, _vecCount, keyHash, out value);

    /// <summary>读取二维坐标（不存在返回默认值）。</summary>
    public Vector2 GetVector2(ulong keyHash, Vector2 defaultValue = default) =>
        TryGetSlot(_vecKeys, _vecValues, _vecCount, keyHash, out var value) ? value : defaultValue;

    /// <summary>读取二维坐标（按字符串键）。</summary>
    public Vector2 GetVector2(string key, Vector2 defaultValue = default) => GetVector2(SdkMath.Fnv1a64(key), defaultValue);

    /// <summary>写入实体 ObjectId。</summary>
    public bool SetEntityId(ulong keyHash, ulong entityId) =>
        UpsertSlot(_entityKeys, _entityValues, ref _entityCount, keyHash, entityId);

    /// <summary>写入实体 ObjectId（按字符串键）。</summary>
    public bool SetEntityId(string key, ulong entityId) => SetEntityId(SdkMath.Fnv1a64(key), entityId);

    /// <summary>尝试读取实体 ObjectId。</summary>
    public bool TryGetEntityId(ulong keyHash, out ulong entityId) =>
        TryGetSlot(_entityKeys, _entityValues, _entityCount, keyHash, out entityId);

    /// <summary>读取实体 ObjectId（不存在返回 0）。</summary>
    public ulong GetEntityId(ulong keyHash) =>
        TryGetSlot(_entityKeys, _entityValues, _entityCount, keyHash, out var value) ? value : 0UL;

    /// <summary>读取实体 ObjectId（按字符串键）。</summary>
    public ulong GetEntityId(string key) => GetEntityId(SdkMath.Fnv1a64(key));

    private static bool UpsertSlot<T>(ulong[] keys, T[] values, ref int count, ulong keyHash, T value)
    {
        if (keyHash == 0UL)
            return false;

        for (var i = 0; i < count; i++)
        {
            if (keys[i] == keyHash)
            {
                values[i] = value;
                return true;
            }
        }

        if (count >= keys.Length)
            return false;

        keys[count] = keyHash;
        values[count] = value;
        count++;
        return true;
    }

    private static bool TryGetSlot<T>(ulong[] keys, T[] values, int count, ulong keyHash, out T value)
    {
        if (keyHash != 0UL)
        {
            for (var i = 0; i < count; i++)
            {
                if (keys[i] == keyHash)
                {
                    value = values[i];
                    return true;
                }
            }
        }
        value = default!;
        return false;
    }
}
