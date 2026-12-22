using System.Numerics;
using AEAssist4.Trust;

namespace AEAssist4.TrustReplay;

/// <summary>客户端位置上报包的触发原因分类。</summary>
public enum ReplayPositionFlushReason : byte
{
    /// <summary>首帧初始坐标上报。</summary>
    Initial = 0,

    /// <summary>移动中按 10Hz（100ms）节拍触发的常规周期上报。</summary>
    Periodic10Hz = 1,

    /// <summary>移动急停触发的即时位置冲刷。</summary>
    StopFlush = 2,

    /// <summary>大角度转向触发的即时位置冲刷。</summary>
    SharpTurnFlush = 3,

    /// <summary>原地转向触发的朝向更新上报。</summary>
    FacingUpdate = 4,

    /// <summary>强制位移触发的显式同步上报。</summary>
    ExplicitTeleport = 5,
}

/// <summary>双向网络延迟、10Hz 位置包量化与服务端 tick 抖动仿真配置。</summary>
public readonly struct ReplayNetworkProfile
{
    /// <summary>标准 150ms 双向网络仿真配置：100ms 10Hz + 75ms Uplink + 75ms Downlink + 0..80ms 抖动。</summary>
    public static ReplayNetworkProfile Standard150Ms => new()
    {
        PositionReportIntervalMs = 100L,
        UplinkLatencyMs = 75L,
        DownlinkLatencyMs = 75L,
        ServerTickJitterMaxMs = 80L,
        SharpTurnFlushThresholdRad = MathF.PI / 4f,
        FacingChangeFlushThresholdRad = 0.08f,
    };

    /// <summary>零延迟理想配置。</summary>
    public static ReplayNetworkProfile ZeroLatency => new()
    {
        PositionReportIntervalMs = 1L,
        UplinkLatencyMs = 0L,
        DownlinkLatencyMs = 0L,
        ServerTickJitterMaxMs = 0L,
        SharpTurnFlushThresholdRad = 0.01f,
        FacingChangeFlushThresholdRad = 0.01f,
    };

    /// <summary>客户端位置上报周期（毫秒，标准 100ms = 10Hz）。</summary>
    public long PositionReportIntervalMs { get; init; }

    /// <summary>客户端到服务端的上行单程延迟（毫秒，标准 75ms）。</summary>
    public long UplinkLatencyMs { get; init; }

    /// <summary>服务端到客户端的下行单程延迟（毫秒，标准 75ms）。</summary>
    public long DownlinkLatencyMs { get; init; }

    /// <summary>服务端 tick 抖动上界（毫秒，标准 80ms）。</summary>
    public long ServerTickJitterMaxMs { get; init; }

    /// <summary>触发即时 flush 的最小大转向角（弧度，默认 45°）。</summary>
    public float SharpTurnFlushThresholdRad { get; init; }

    /// <summary>原地转向同步阈值（弧度）。</summary>
    public float FacingChangeFlushThresholdRad { get; init; }

    /// <summary>双向往返总延迟 RTT（毫秒）。</summary>
    public long TotalRttMs => Math.Max(0L, UplinkLatencyMs) + Math.Max(0L, DownlinkLatencyMs);
}

/// <summary>单条客户端发往服务端的位置数据包记录。</summary>
public readonly record struct ReplayQuantizedPacket(
    long ClientSentAtMs,
    long ServerArrivedAtMs,
    Vector2 PositionXZ,
    float FacingRad,
    bool IsMoving,
    ReplayPositionFlushReason Reason);

/// <summary>服务端在某一真值时刻观测到的滞后玩家状态快照。</summary>
public readonly record struct ReplayServerPlayerState(
    Vector2 PositionXZ,
    float FacingRad,
    bool IsMoving,
    long PacketClientSentAtMs,
    long PacketServerArrivedAtMs,
    ReplayPositionFlushReason PacketReason);

/// <summary>
/// 离线回放专用 10Hz 客户端位置包量化器与双向 150ms 延迟真值模型：
/// 还原移动 10Hz 上报、急停即时 flush、大转向 flush 与 75ms Uplink + 75ms Downlink 滞后坐标判定。
/// </summary>
public sealed class ReplayPacketQuantizer
{
    private readonly List<ReplayQuantizedPacket> _packets = new(512);

    private bool _hasSample;
    private long _lastFlushedClientMs;
    private Vector2 _lastFlushedPosXZ;
    private Vector2 _lastFlushedMoveDir;
    private bool _hasFlushedMoveDir;
    private float _lastFlushedFacingRad;
    private bool _lastSampleMoving;
    private Vector2 _lastSamplePosXZ;

    /// <summary>构造 10Hz 位置包量化器（默认采用标准 150ms 双向网络配置）。</summary>
    public ReplayPacketQuantizer(ReplayNetworkProfile? profile = null)
    {
        Profile = profile ?? ReplayNetworkProfile.Standard150Ms;
    }

    /// <summary>当前生效的网络与量化配置。</summary>
    public ReplayNetworkProfile Profile { get; }

    /// <summary>累计发往服务端的位置数据包总数。</summary>
    public int TotalPacketsSent => _packets.Count;

    /// <summary>由 10Hz 常规移动周期触发的数据包数。</summary>
    public int Periodic10HzPacketCount { get; private set; }

    /// <summary>由急停触发的数据包数。</summary>
    public int StopFlushPacketCount { get; private set; }

    /// <summary>由大角度转向触发的数据包数。</summary>
    public int SharpTurnFlushPacketCount { get; private set; }

    /// <summary>全程观测到的最大客户端与服务端坐标滞后距离（yalms）。</summary>
    public float MaxObservedPositionLagYalms { get; private set; }

    /// <summary>历史已发数据包只读列表。</summary>
    public IReadOnlyList<ReplayQuantizedPacket> Packets => _packets;

    /// <summary>清空全部历史包与采样状态。</summary>
    public void Reset()
    {
        _packets.Clear();
        _hasSample = false;
        _lastFlushedClientMs = 0L;
        _lastFlushedPosXZ = Vector2.Zero;
        _lastFlushedMoveDir = Vector2.Zero;
        _hasFlushedMoveDir = false;
        _lastFlushedFacingRad = 0f;
        _lastSampleMoving = false;
        _lastSamplePosXZ = Vector2.Zero;
        Periodic10HzPacketCount = 0;
        StopFlushPacketCount = 0;
        SharpTurnFlushPacketCount = 0;
        MaxObservedPositionLagYalms = 0f;
    }

    /// <summary>采样单帧客户端位置与朝向并按 10Hz/急停/大转向规则决定是否发包。</summary>
    public bool RecordClientSample(
        long clientNowMs,
        Vector2 clientPosXZ,
        float clientFacingRad,
        bool isMoving,
        bool forceExplicitTeleport = false)
    {
        var normFacing = SyncRealtimeGuard.WrapAngleRad(clientFacingRad);

        if (!_hasSample)
        {
            _hasSample = true;
            _lastSampleMoving = isMoving;
            _lastSamplePosXZ = clientPosXZ;
            FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving, ReplayPositionFlushReason.Initial, Vector2.Zero, hasMoveDir: false);
            return true;
        }

        var stepDelta = clientPosXZ - _lastSamplePosXZ;
        var stepDist = stepDelta.Length();
        var hasStepDir = stepDist > 1e-3f;
        var stepDir = hasStepDir ? stepDelta / stepDist : Vector2.Zero;

        var flushed = false;
        var elapsedSinceFlush = clientNowMs - _lastFlushedClientMs;
        var reportInterval = Math.Max(1L, Profile.PositionReportIntervalMs);

        if (forceExplicitTeleport || (!isMoving && !_lastSampleMoving && Vector2.Distance(clientPosXZ, _lastFlushedPosXZ) > 0.20f))
        {
            FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving, ReplayPositionFlushReason.ExplicitTeleport, stepDir, hasStepDir);
            flushed = true;
        }
        else if (_lastSampleMoving && !isMoving)
        {
            FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving: false, ReplayPositionFlushReason.StopFlush, Vector2.Zero, hasMoveDir: false);
            StopFlushPacketCount++;
            flushed = true;
        }
        else if (isMoving)
        {
            var sharpTurn = false;
            if (hasStepDir && _hasFlushedMoveDir)
            {
                var dot = Math.Clamp(Vector2.Dot(stepDir, _lastFlushedMoveDir), -1f, 1f);
                if (MathF.Acos(dot) >= Profile.SharpTurnFlushThresholdRad)
                    sharpTurn = true;
            }

            if (sharpTurn)
            {
                FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving: true, ReplayPositionFlushReason.SharpTurnFlush, stepDir, hasMoveDir: true);
                SharpTurnFlushPacketCount++;
                flushed = true;
            }
            else if (elapsedSinceFlush >= reportInterval)
            {
                FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving: true, ReplayPositionFlushReason.Periodic10Hz, stepDir, hasStepDir);
                Periodic10HzPacketCount++;
                flushed = true;
            }
        }
        else
        {
            var facingDelta = MathF.Abs(SyncRealtimeGuard.WrapAngleRad(normFacing - _lastFlushedFacingRad));
            if (facingDelta >= Profile.SharpTurnFlushThresholdRad
                || (facingDelta >= Profile.FacingChangeFlushThresholdRad && elapsedSinceFlush >= reportInterval))
            {
                FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving: false, ReplayPositionFlushReason.FacingUpdate, Vector2.Zero, hasMoveDir: false);
                flushed = true;
            }
        }

        _lastSampleMoving = isMoving;
        _lastSamplePosXZ = clientPosXZ;

        var serverNow = GetServerStateAt(clientNowMs);
        var lagDist = Vector2.Distance(clientPosXZ, serverNow.PositionXZ);
        if (lagDist > MaxObservedPositionLagYalms)
            MaxObservedPositionLagYalms = lagDist;

        return flushed;
    }

    /// <summary>查询服务端在真值时刻 <paramref name="serverNowMs"/> 持有的滞后玩家坐标。</summary>
    public Vector2 GetServerPositionAt(long serverNowMs) => GetServerStateAt(serverNowMs).PositionXZ;

    /// <summary>查询服务端在真值时刻 <paramref name="serverNowMs"/> 持有的完整滞后状态快照。</summary>
    public ReplayServerPlayerState GetServerStateAt(long serverNowMs)
    {
        if (_packets.Count == 0)
            return new ReplayServerPlayerState(Vector2.Zero, 0f, false, 0L, 0L, ReplayPositionFlushReason.Initial);

        var idx = FindLatestArrivedIndex(serverNowMs);
        var pkt = _packets[idx];
        return new ReplayServerPlayerState(
            pkt.PositionXZ,
            pkt.FacingRad,
            pkt.IsMoving,
            pkt.ClientSentAtMs,
            pkt.ServerArrivedAtMs,
            pkt.Reason);
    }

    /// <summary>计算自 <paramref name="evalAtMs"/> 向前连续保持满足安全条件的时间余量（毫秒）。</summary>
    public double ComputeSafetyLeadTimeMs(long evalAtMs, long searchStartMs, Func<Vector2, bool> isSafePredicate)
    {
        if (_packets.Count == 0)
            return 0.0;

        var evalPos = GetServerPositionAt(evalAtMs);
        if (!isSafePredicate(evalPos))
            return 0.0;

        var latestIdx = FindLatestArrivedIndex(evalAtMs);
        var safeSinceMs = Math.Max(searchStartMs, _packets[latestIdx].ServerArrivedAtMs);

        for (var i = latestIdx - 1; i >= 0; i--)
        {
            var pkt = _packets[i];
            if (!isSafePredicate(pkt.PositionXZ))
                break;

            safeSinceMs = Math.Max(searchStartMs, pkt.ServerArrivedAtMs);
            if (pkt.ServerArrivedAtMs <= searchStartMs)
                break;
        }

        return Math.Max(0.0, evalAtMs - safeSinceMs);
    }

    private int FindLatestArrivedIndex(long serverNowMs)
    {
        var lo = 0;
        var hi = _packets.Count - 1;
        var best = 0;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (_packets[mid].ServerArrivedAtMs <= serverNowMs)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return best;
    }

    private void FlushPacket(
        long clientNowMs,
        Vector2 posXZ,
        float facingRad,
        bool isMoving,
        ReplayPositionFlushReason reason,
        Vector2 moveDir,
        bool hasMoveDir)
    {
        var arrivedAt = clientNowMs + Math.Max(0L, Profile.UplinkLatencyMs);
        _packets.Add(new ReplayQuantizedPacket(clientNowMs, arrivedAt, posXZ, facingRad, isMoving, reason));
        _lastFlushedClientMs = clientNowMs;
        _lastFlushedPosXZ = posXZ;
        _lastFlushedFacingRad = facingRad;
        if (hasMoveDir)
        {
            _lastFlushedMoveDir = moveDir;
            _hasFlushedMoveDir = true;
        }
        else if (!isMoving)
        {
            _hasFlushedMoveDir = false;
            _lastFlushedMoveDir = Vector2.Zero;
        }
    }
}
