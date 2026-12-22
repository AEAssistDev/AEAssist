using System.Numerics;
using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;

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

    /// <summary>转换为契约层共享空间地标值类型。</summary>
    public SharedSpatialMarker ToShared() => new()
    {
        TagHash = TagHash,
        Tag = Tag,
        EntityId = EntityId,
        DataId = DataId,
        PosXZ = PosXZ,
        FacingRad = FacingRad,
        SpawnOrder = SpawnOrder,
        PhaseId = PhaseId,
        RecordedAtSec = RecordedAtSec,
        Flags = Flags,
        ExposeToRadar = ExposeToRadar,
        RadarLabel = RadarLabel,
    };

    /// <summary>从契约层共享空间地标构造。</summary>
    public static PersistedSpatialMarker FromShared(in SharedSpatialMarker shared) => new()
    {
        TagHash = shared.TagHash,
        Tag = shared.Tag,
        EntityId = shared.EntityId,
        DataId = shared.DataId,
        PosXZ = shared.PosXZ,
        FacingRad = shared.FacingRad,
        SpawnOrder = shared.SpawnOrder,
        PhaseId = shared.PhaseId,
        RecordedAtSec = shared.RecordedAtSec,
        Flags = shared.Flags,
        ExposeToRadar = shared.ExposeToRadar,
        RadarLabel = shared.RadarLabel,
    };
}

/// <summary>
/// Pull 级跨阶段持久黑板：跨越同一把战斗的全部转阶段永久保留，仅在 <see cref="ResetRun"/> 时清空。
/// 所有读写与排序操作均使用预分配定长槽位，稳态热路径 0 B 堆分配。
/// 经 <see cref="AttachSharedBlackboard"/> 绑定宿主 <see cref="IRunBlackboard"/> 后，所有读写自动直通共享黑板，与时间轴脚本实时互通。
/// </summary>
public sealed class EncounterBlackboard
{
    /// <summary>空间地标注册表定长容量。</summary>
    public const int MaxSpatialMarkers = 32;

    /// <summary>字节序列注册表通道数。</summary>
    public const int MaxSequenceLanes = 8;

    /// <summary>命名字节序列注册表槽位数。</summary>
    public const int MaxNamedSequences = 8;

    /// <summary>每条字节序列最大长度。</summary>
    public const int MaxSequenceLength = 16;

    /// <summary>每类标量/向量键值槽位定长容量。</summary>
    public const int MaxKeySlots = 64;

    private const string TrustSource = "trust";

    private IRunBlackboard? _shared;
    private bool _ownsSharedLifecycle;

    private readonly PersistedSpatialMarker[] _spatials = new PersistedSpatialMarker[MaxSpatialMarkers];
    private int _spatialCount;
    private int _nextSpawnOrder;

    private readonly byte[] _sequenceBuffer = new byte[MaxSequenceLanes * MaxSequenceLength];
    private readonly int[] _sequenceLengths = new int[MaxSequenceLanes];

    private readonly ulong[] _namedSeqKeys = new ulong[MaxNamedSequences];
    private readonly byte[] _namedSeqBuffer = new byte[MaxNamedSequences * MaxSequenceLength];
    private readonly int[] _namedSeqLengths = new int[MaxNamedSequences];
    private int _namedSeqCount;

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

    /// <summary>当前绑定的全宿主共享黑板（未绑定时为 null，退回本地独立缓冲）。</summary>
    public IRunBlackboard? SharedBlackboard => _shared;

    /// <summary>
    /// 绑定或解绑全宿主共享 Run 级黑板。
    /// 绑定后全部空间地标/序列/掩码/标量/向量/实体 ID 读写自动直通 <paramref name="shared"/>；
    /// 传 null 退回本地独立定长缓冲（100% 兼容离线单测与既有剧本包）。
    /// </summary>
    /// <param name="shared">宿主共享黑板实例，或 null 解除绑定。</param>
    /// <param name="ownsLifecycle">是否在调用 <see cref="ResetRun"/> 时连带复位 <paramref name="shared"/>；宿主托管周期时应保持 false。</param>
    public void AttachSharedBlackboard(IRunBlackboard? shared, bool ownsLifecycle = false)
    {
        _shared = shared;
        _ownsSharedLifecycle = shared is not null && ownsLifecycle;
    }

    /// <summary>当前已记录的空间地标数量。</summary>
    public int SpatialCount => _shared is not null ? _shared.GetSpatialCount() : _spatialCount;

    /// <summary>整把战斗重置时清空所有跨阶段持久化状态（零堆分配）。</summary>
    public void ResetRun()
    {
        Array.Clear(_spatials, 0, _spatials.Length);
        _spatialCount = 0;
        _nextSpawnOrder = 0;

        Array.Clear(_sequenceBuffer, 0, _sequenceBuffer.Length);
        Array.Clear(_sequenceLengths, 0, _sequenceLengths.Length);

        Array.Clear(_namedSeqKeys, 0, _namedSeqCount);
        Array.Clear(_namedSeqBuffer, 0, _namedSeqCount * MaxSequenceLength);
        Array.Clear(_namedSeqLengths, 0, _namedSeqCount);
        _namedSeqCount = 0;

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

        if (_shared is not null && _ownsSharedLifecycle)
            _shared.Reset(_shared.RunGeneration);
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
        if (_shared is not null)
        {
            return _shared.RecordSpatial(
                tag, entityId, dataId, posXZ, facingRad, phaseId, recordedAtSec,
                flags, exposeToRadar, radarLabel, TrustSource);
        }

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
        if (_shared is not null)
        {
            return _shared.UpsertSpatialByEntity(
                tag, entityId, dataId, posXZ, facingRad, phaseId, recordedAtSec,
                flags, exposeToRadar, radarLabel, TrustSource);
        }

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
        if (_shared is not null)
        {
            if (_shared.TryGetSpatialByEntity(entityId, out var sharedMarker))
            {
                marker = PersistedSpatialMarker.FromShared(in sharedMarker);
                return true;
            }
            marker = default;
            return false;
        }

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
        if (_shared is not null)
            return _shared.RemoveSpatialByEntity(entityId, TrustSource);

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
        if (_shared is not null)
        {
            SharedSpatialMarkerBuffer32 scratch = default;
            var limit = Math.Min(buffer.Length, MaxSpatialMarkers);
            var count = _shared.GetSpatialsByTag(tagHash, ((Span<SharedSpatialMarker>)scratch)[..limit]);
            for (var i = 0; i < count; i++)
                buffer[i] = PersistedSpatialMarker.FromShared(in scratch[i]);
            return count;
        }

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
    public ReadOnlySpan<PersistedSpatialMarker> AllSpatials
    {
        get
        {
            if (_shared is null)
                return _spatials.AsSpan(0, _spatialCount);

            var sharedSpan = _shared.GetAllSpatials();
            var count = Math.Min(sharedSpan.Length, _spatials.Length);
            for (var i = 0; i < count; i++)
                _spatials[i] = PersistedSpatialMarker.FromShared(in sharedSpan[i]);
            return _spatials.AsSpan(0, count);
        }
    }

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

    // ─────────────────────────── SequenceRegistry（8 × 16 B 数字通道 + 命名序列） ───────────────────────────

    /// <summary>向指定序列通道（0..7）尾端压入一个字节（例如台词/俯冲/麻将序列）。</summary>
    public bool PushSequenceByte(int lane, byte value)
    {
        if (_shared is not null)
            return _shared.PushSequenceByte(lane, value, TrustSource);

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
        if (_shared is not null)
            return _shared.TryPeekSequenceByte(lane, out value);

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
        if (_shared is not null)
            return _shared.TryPopSequenceByte(lane, out value, TrustSource);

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
        _shared is not null
            ? _shared.GetSequenceLength(lane)
            : ((uint)lane < MaxSequenceLanes ? _sequenceLengths[lane] : 0);

    /// <summary>获取指定序列通道内容的只读切片。</summary>
    public ReadOnlySpan<byte> GetSequenceSpan(int lane)
    {
        if (_shared is not null)
            return _shared.GetSequenceSpan(lane);
        if ((uint)lane >= MaxSequenceLanes)
            return ReadOnlySpan<byte>.Empty;
        return _sequenceBuffer.AsSpan(lane * MaxSequenceLength, _sequenceLengths[lane]);
    }

    /// <summary>清空指定序列通道。</summary>
    public void ClearSequence(int lane)
    {
        if (_shared is not null)
        {
            _shared.ClearSequence(lane, TrustSource);
            return;
        }
        if ((uint)lane >= MaxSequenceLanes)
            return;
        Array.Clear(_sequenceBuffer, lane * MaxSequenceLength, _sequenceLengths[lane]);
        _sequenceLengths[lane] = 0;
    }

    /// <summary>向指定命名序列尾端压入一个字节（例如 "ucob_quote"）。</summary>
    public bool PushSequenceByte(string seqKey, byte value)
    {
        if (_shared is not null)
            return _shared.PushSequenceByte(seqKey, value, TrustSource);

        var keyHash = SdkMath.Fnv1a64(seqKey);
        if (keyHash == 0UL)
            return false;
        var slot = FindOrAllocateNamedSeqSlot(keyHash);
        if (slot < 0)
            return false;
        var len = _namedSeqLengths[slot];
        if (len >= MaxSequenceLength)
            return false;
        _namedSeqBuffer[(slot * MaxSequenceLength) + len] = value;
        _namedSeqLengths[slot] = len + 1;
        return true;
    }

    /// <summary>查看指定命名序列队首字节。</summary>
    public bool TryPeekSequenceByte(string seqKey, out byte value)
    {
        if (_shared is not null)
            return _shared.TryPeekSequenceByte(seqKey, out value);

        var slot = FindNamedSeqSlot(SdkMath.Fnv1a64(seqKey));
        if (slot >= 0 && _namedSeqLengths[slot] > 0)
        {
            value = _namedSeqBuffer[slot * MaxSequenceLength];
            return true;
        }
        value = 0;
        return false;
    }

    /// <summary>从指定命名序列队首弹出一个字节。</summary>
    public bool TryPopSequenceByte(string seqKey, out byte value)
    {
        if (_shared is not null)
            return _shared.TryPopSequenceByte(seqKey, out value, TrustSource);

        var slot = FindNamedSeqSlot(SdkMath.Fnv1a64(seqKey));
        if (slot < 0 || _namedSeqLengths[slot] <= 0)
        {
            value = 0;
            return false;
        }
        var baseOffset = slot * MaxSequenceLength;
        value = _namedSeqBuffer[baseOffset];
        var len = _namedSeqLengths[slot] - 1;
        for (var i = 0; i < len; i++)
            _namedSeqBuffer[baseOffset + i] = _namedSeqBuffer[baseOffset + i + 1];
        _namedSeqBuffer[baseOffset + len] = 0;
        _namedSeqLengths[slot] = len;
        return true;
    }

    /// <summary>获取指定命名序列当前长度。</summary>
    public int GetSequenceLength(string seqKey)
    {
        if (_shared is not null)
            return _shared.GetSequenceLength(seqKey);
        var slot = FindNamedSeqSlot(SdkMath.Fnv1a64(seqKey));
        return slot >= 0 ? _namedSeqLengths[slot] : 0;
    }

    /// <summary>将指定命名序列复制到调用方缓冲，返回写入字节数（零堆分配）。</summary>
    public int GetSequence(string seqKey, Span<byte> buffer)
    {
        if (_shared is not null)
            return _shared.GetSequence(seqKey, buffer);
        var slot = FindNamedSeqSlot(SdkMath.Fnv1a64(seqKey));
        if (slot < 0)
            return 0;
        var span = _namedSeqBuffer.AsSpan(slot * MaxSequenceLength, _namedSeqLengths[slot]);
        var count = Math.Min(span.Length, buffer.Length);
        if (count > 0)
            span[..count].CopyTo(buffer);
        return count;
    }

    /// <summary>获取指定命名序列内容的只读切片。</summary>
    public ReadOnlySpan<byte> GetSequenceSpan(string seqKey)
    {
        if (_shared is not null)
            return _shared.GetSequenceSpan(seqKey);
        var slot = FindNamedSeqSlot(SdkMath.Fnv1a64(seqKey));
        return slot >= 0
            ? _namedSeqBuffer.AsSpan(slot * MaxSequenceLength, _namedSeqLengths[slot])
            : ReadOnlySpan<byte>.Empty;
    }

    /// <summary>清空指定命名序列。</summary>
    public void ClearSequence(string seqKey)
    {
        if (_shared is not null)
        {
            _shared.ClearSequence(seqKey, TrustSource);
            return;
        }
        var slot = FindNamedSeqSlot(SdkMath.Fnv1a64(seqKey));
        if (slot < 0)
            return;
        Array.Clear(_namedSeqBuffer, slot * MaxSequenceLength, _namedSeqLengths[slot]);
        _namedSeqLengths[slot] = 0;
    }

    // ─────────────────────────── 定长标量/位掩码/向量/实体键值槽 ───────────────────────────

    /// <summary>写入小队位掩码（按哈希键）。</summary>
    public bool SetBitMask(ulong keyHash, PartyBitMask value) =>
        _shared is not null
            ? _shared.SetMask(keyHash, value.ToShared(), TrustSource)
            : UpsertSlot(_maskKeys, _maskValues, ref _maskCount, keyHash, value);

    /// <summary>写入小队位掩码（按字符串键）。</summary>
    public bool SetBitMask(string key, PartyBitMask value) =>
        _shared is not null
            ? _shared.SetMask(key, value.ToShared(), TrustSource)
            : SetBitMask(SdkMath.Fnv1a64(key), value);

    /// <summary>读取小队位掩码（不存在返回空掩码）。</summary>
    public PartyBitMask GetBitMask(ulong keyHash) =>
        _shared is not null
            ? PartyBitMask.FromShared(_shared.GetMask(keyHash))
            : (TryGetSlot(_maskKeys, _maskValues, _maskCount, keyHash, out var value) ? value : PartyBitMask.Empty);

    /// <summary>读取小队位掩码（按字符串键）。</summary>
    public PartyBitMask GetBitMask(string key) => GetBitMask(SdkMath.Fnv1a64(key));

    /// <summary>写入 64 位整数。</summary>
    public bool SetInt64(ulong keyHash, long value) =>
        _shared is not null
            ? _shared.SetInt(keyHash, value, TrustSource)
            : UpsertSlot(_intKeys, _intValues, ref _intCount, keyHash, value);

    /// <summary>写入 64 位整数（按字符串键）。</summary>
    public bool SetInt64(string key, long value) =>
        _shared is not null
            ? _shared.SetInt(key, value, TrustSource)
            : SetInt64(SdkMath.Fnv1a64(key), value);

    /// <summary>尝试读取 64 位整数。</summary>
    public bool TryGetInt64(ulong keyHash, out long value) =>
        _shared is not null
            ? _shared.TryGetInt(keyHash, out value)
            : TryGetSlot(_intKeys, _intValues, _intCount, keyHash, out value);

    /// <summary>读取 64 位整数（不存在返回默认值）。</summary>
    public long GetInt64(ulong keyHash, long defaultValue = 0L) =>
        _shared is not null
            ? _shared.GetInt(keyHash, defaultValue)
            : (TryGetSlot(_intKeys, _intValues, _intCount, keyHash, out var value) ? value : defaultValue);

    /// <summary>读取 64 位整数（按字符串键）。</summary>
    public long GetInt64(string key, long defaultValue = 0L) => GetInt64(SdkMath.Fnv1a64(key), defaultValue);

    /// <summary>写入单精度浮点数。</summary>
    public bool SetFloat(ulong keyHash, float value) =>
        _shared is not null
            ? _shared.SetFloat(keyHash, value, TrustSource)
            : UpsertSlot(_floatKeys, _floatValues, ref _floatCount, keyHash, value);

    /// <summary>写入单精度浮点数（按字符串键）。</summary>
    public bool SetFloat(string key, float value) =>
        _shared is not null
            ? _shared.SetFloat(key, value, TrustSource)
            : SetFloat(SdkMath.Fnv1a64(key), value);

    /// <summary>尝试读取单精度浮点数。</summary>
    public bool TryGetFloat(ulong keyHash, out float value) =>
        _shared is not null
            ? _shared.TryGetFloat(keyHash, out value)
            : TryGetSlot(_floatKeys, _floatValues, _floatCount, keyHash, out value);

    /// <summary>读取单精度浮点数（不存在返回默认值）。</summary>
    public float GetFloat(ulong keyHash, float defaultValue = 0f) =>
        _shared is not null
            ? _shared.GetFloat(keyHash, defaultValue)
            : (TryGetSlot(_floatKeys, _floatValues, _floatCount, keyHash, out var value) ? value : defaultValue);

    /// <summary>读取单精度浮点数（按字符串键）。</summary>
    public float GetFloat(string key, float defaultValue = 0f) => GetFloat(SdkMath.Fnv1a64(key), defaultValue);

    /// <summary>写入二维坐标。</summary>
    public bool SetVector2(ulong keyHash, Vector2 value) =>
        _shared is not null
            ? _shared.SetVec2(keyHash, value, TrustSource)
            : UpsertSlot(_vecKeys, _vecValues, ref _vecCount, keyHash, value);

    /// <summary>写入二维坐标（按字符串键）。</summary>
    public bool SetVector2(string key, Vector2 value) =>
        _shared is not null
            ? _shared.SetVec2(key, value, TrustSource)
            : SetVector2(SdkMath.Fnv1a64(key), value);

    /// <summary>尝试读取二维坐标。</summary>
    public bool TryGetVector2(ulong keyHash, out Vector2 value) =>
        _shared is not null
            ? _shared.TryGetVec2(keyHash, out value)
            : TryGetSlot(_vecKeys, _vecValues, _vecCount, keyHash, out value);

    /// <summary>读取二维坐标（不存在返回默认值）。</summary>
    public Vector2 GetVector2(ulong keyHash, Vector2 defaultValue = default) =>
        _shared is not null
            ? _shared.GetVec2(keyHash, defaultValue)
            : (TryGetSlot(_vecKeys, _vecValues, _vecCount, keyHash, out var value) ? value : defaultValue);

    /// <summary>读取二维坐标（按字符串键）。</summary>
    public Vector2 GetVector2(string key, Vector2 defaultValue = default) => GetVector2(SdkMath.Fnv1a64(key), defaultValue);

    /// <summary>写入实体 ObjectId。</summary>
    public bool SetEntityId(ulong keyHash, ulong entityId) =>
        _shared is not null
            ? _shared.SetEntityId(keyHash, entityId, TrustSource)
            : UpsertSlot(_entityKeys, _entityValues, ref _entityCount, keyHash, entityId);

    /// <summary>写入实体 ObjectId（按字符串键）。</summary>
    public bool SetEntityId(string key, ulong entityId) =>
        _shared is not null
            ? _shared.SetEntityId(key, entityId, TrustSource)
            : SetEntityId(SdkMath.Fnv1a64(key), entityId);

    /// <summary>尝试读取实体 ObjectId。</summary>
    public bool TryGetEntityId(ulong keyHash, out ulong entityId) =>
        _shared is not null
            ? _shared.TryGetEntityId(keyHash, out entityId)
            : TryGetSlot(_entityKeys, _entityValues, _entityCount, keyHash, out entityId);

    /// <summary>读取实体 ObjectId（不存在返回 0）。</summary>
    public ulong GetEntityId(ulong keyHash) =>
        _shared is not null
            ? _shared.GetEntityId(keyHash)
            : (TryGetSlot(_entityKeys, _entityValues, _entityCount, keyHash, out var value) ? value : 0UL);

    /// <summary>读取实体 ObjectId（按字符串键）。</summary>
    public ulong GetEntityId(string key) => GetEntityId(SdkMath.Fnv1a64(key));

    private int FindNamedSeqSlot(ulong keyHash)
    {
        if (keyHash == 0UL)
            return -1;
        for (var i = 0; i < _namedSeqCount; i++)
        {
            if (_namedSeqKeys[i] == keyHash)
                return i;
        }
        return -1;
    }

    private int FindOrAllocateNamedSeqSlot(ulong keyHash)
    {
        var existing = FindNamedSeqSlot(keyHash);
        if (existing >= 0)
            return existing;
        if (_namedSeqCount >= MaxNamedSequences)
            return -1;
        var slot = _namedSeqCount++;
        _namedSeqKeys[slot] = keyHash;
        _namedSeqLengths[slot] = 0;
        return slot;
    }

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
