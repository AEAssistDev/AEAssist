using System.Numerics;
using AEAssist4.Trust;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 客户端位置上报包的触发原因分类。
/// </summary>
public enum PositionPacketFlushReason : byte
{
    /// <summary>首帧初始坐标上报。</summary>
    Initial = 0,

    /// <summary>移动中按 10Hz（100ms）节拍触发的常规周期上报。</summary>
    Periodic10Hz = 1,

    /// <summary>移动急停触发的即时位置冲刷（stop-flush）。</summary>
    StopFlush = 2,

    /// <summary>大角度转向触发的即时位置冲刷。</summary>
    SharpTurnFlush = 3,

    /// <summary>原地转向/锁向触发的朝向更新上报。</summary>
    FacingUpdate = 4,

    /// <summary>强制传送/回返/击退位移触发的显式同步上报。</summary>
    ExplicitTeleport = 5
}

/// <summary>
/// 双向网络延迟、10Hz 位置包量化与服务端 tick 抖动仿真配置（纯值类型）。
/// </summary>
public readonly struct NetworkSimulationProfile
{
    /// <summary>标准 150ms 双向网络仿真配置：100ms 10Hz 位置包 + 75ms Uplink + 75ms Downlink + 0~80ms 服务端 tick 抖动。</summary>
    public static NetworkSimulationProfile Standard150Ms => new()
    {
        PositionReportIntervalMs = 100L,
        UplinkLatencyMs = 75L,
        DownlinkLatencyMs = 75L,
        ServerTickJitterMaxMs = 80L,
        SharpTurnFlushThresholdRad = MathF.PI / 4f,
        FacingChangeFlushThresholdRad = 0.08f
    };

    /// <summary>零延迟理想配置（仅用于对比基线测试）。</summary>
    public static NetworkSimulationProfile ZeroLatency => new()
    {
        PositionReportIntervalMs = 1L,
        UplinkLatencyMs = 0L,
        DownlinkLatencyMs = 0L,
        ServerTickJitterMaxMs = 0L,
        SharpTurnFlushThresholdRad = 0.01f,
        FacingChangeFlushThresholdRad = 0.01f
    };

    /// <summary>移动中客户端向服务端上报坐标的周期（毫秒，标准 100ms = 10Hz）。</summary>
    public long PositionReportIntervalMs { get; init; }

    /// <summary>客户端到服务端的上行单程延迟（毫秒，标准 75ms）。</summary>
    public long UplinkLatencyMs { get; init; }

    /// <summary>服务端到客户端的下行单程延迟（毫秒，标准 75ms）。</summary>
    public long DownlinkLatencyMs { get; init; }

    /// <summary>无实测 ActionEffect 时的服务端 tick 抖动上界（毫秒，标准 80ms，范围 0..80ms）。</summary>
    public long ServerTickJitterMaxMs { get; init; }

    /// <summary>移动方向变化触发即时 flush 的最小大转向角阈值（弧度，默认 45°）。</summary>
    public float SharpTurnFlushThresholdRad { get; init; }

    /// <summary>原地锁向变化触发朝向同步的最小角差阈值（弧度）。</summary>
    public float FacingChangeFlushThresholdRad { get; init; }

    /// <summary>双向往返总延迟 RTT（毫秒）。</summary>
    public long TotalRttMs => Math.Max(0L, UplinkLatencyMs) + Math.Max(0L, DownlinkLatencyMs);
}

/// <summary>
/// 单条客户端上报并抵达服务端的位置/朝向数据包记录（纯值类型）。
/// </summary>
public readonly record struct QuantizedPositionPacket(
    long ClientSentAtMs,
    long ServerArrivedAtMs,
    Vector2 PositionXZ,
    float FacingRad,
    bool IsMoving,
    PositionPacketFlushReason Reason);

/// <summary>
/// 服务端在某一真值时刻观测到的玩家滞后状态快照（纯值类型）。
/// </summary>
public readonly record struct ServerObservedPlayerState(
    Vector2 PositionXZ,
    float FacingRad,
    bool IsMoving,
    long PacketClientSentAtMs,
    long PacketServerArrivedAtMs,
    PositionPacketFlushReason PacketReason);

/// <summary>
/// FFXIV 物理位置上报协议 10Hz 量化器与双向 150ms 延迟真值模型（严格落实 #51 裁决 5）：
/// <list type="bullet">
/// <item>移动中客户端每 <c>100ms</c>（10Hz）向服务端上报坐标；</item>
/// <item>急停（Moving → Stopped）或大角度转向触发即时 flush；</item>
/// <item>上行位置包叠加 <c>75ms</c> Uplink 延迟，服务端事件叠加 <c>75ms</c> Downlink 延迟（双向共 <c>150ms</c>），
/// 并为未实测确认的脉冲波叠加确定性 <c>0~80ms</c> 服务端 tick 抖动；</item>
/// <item>为 <c>EvaluateScheduledHazardHits</c>、静止校验与朝向校验提供严格滞后的服务端真值坐标与朝向。</item>
/// </list>
/// </summary>
public sealed class ClientPositionPacketQuantizer
{
    private readonly List<QuantizedPositionPacket> _packets = new(256);

    private bool _hasSample;
    private long _lastFlushedClientMs;
    private Vector2 _lastFlushedPosXZ;
    private Vector2 _lastFlushedMoveDir;
    private bool _hasFlushedMoveDir;
    private float _lastFlushedFacingRad;
    private bool _lastSampleMoving;
    private Vector2 _lastSamplePosXZ;

    /// <summary>构造 10Hz 位置包量化器（默认采用标准 150ms 双向网络配置）。</summary>
    public ClientPositionPacketQuantizer(NetworkSimulationProfile? profile = null)
    {
        Profile = profile ?? NetworkSimulationProfile.Standard150Ms;
    }

    /// <summary>当前生效的双向网络与量化配置。</summary>
    public NetworkSimulationProfile Profile { get; }

    /// <summary>累计发往服务端的位置数据包总数。</summary>
    public int TotalPacketsSent => _packets.Count;

    /// <summary>其中由 10Hz 常规移动周期触发的数据包数。</summary>
    public int Periodic10HzPacketCount { get; private set; }

    /// <summary>其中由急停（stop-flush）触发的数据包数。</summary>
    public int StopFlushPacketCount { get; private set; }

    /// <summary>其中由大角度转向触发的数据包数。</summary>
    public int SharpTurnFlushPacketCount { get; private set; }

    /// <summary>仿真全程观测到的最大客户端与服务端坐标滞后距离（yalms）。</summary>
    public float MaxObservedPositionLagYalms { get; private set; }

    /// <summary>只读访问全部历史已发位置数据包。</summary>
    public IReadOnlyList<QuantizedPositionPacket> Packets => _packets;

    /// <summary>清空历史包记录与内部采样状态。</summary>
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

    /// <summary>
    /// 采样单帧客户端物理位置与朝向，按 10Hz 节拍 / 急停 flush / 大转向 flush 规则决定是否向服务端发包。
    /// 返回本次采样是否实际发送了位置包。
    /// </summary>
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
            FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving, PositionPacketFlushReason.Initial, Vector2.Zero, hasMoveDir: false);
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
            FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving, PositionPacketFlushReason.ExplicitTeleport, stepDir, hasStepDir);
            flushed = true;
        }
        else if (_lastSampleMoving && !isMoving)
        {
            // 急停触发即时 stop-flush（消除剩余 10Hz 周期滞后，仅受 75ms Uplink 约束）。
            FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving: false, PositionPacketFlushReason.StopFlush, Vector2.Zero, hasMoveDir: false);
            StopFlushPacketCount++;
            flushed = true;
        }
        else if (isMoving)
        {
            // 检测大角度转向（>= SharpTurnFlushThresholdRad）：即时 flush。
            var sharpTurn = false;
            if (hasStepDir && _hasFlushedMoveDir)
            {
                var dot = Math.Clamp(Vector2.Dot(stepDir, _lastFlushedMoveDir), -1f, 1f);
                var turnAngle = MathF.Acos(dot);
                if (turnAngle >= Profile.SharpTurnFlushThresholdRad)
                    sharpTurn = true;
            }
            else if (!_lastSampleMoving && hasStepDir)
            {
                // 从静止刚起跑的首帧：若已满足周期或位移显著则遵循 10Hz 起跑节拍；
                // 为真实还原连续跑动 10Hz 节拍，起跑后按 100ms 周期上报，避免每帧白嫖 flush。
                sharpTurn = false;
            }

            if (sharpTurn)
            {
                FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving: true, PositionPacketFlushReason.SharpTurnFlush, stepDir, hasMoveDir: true);
                SharpTurnFlushPacketCount++;
                flushed = true;
            }
            else if (elapsedSinceFlush >= reportInterval)
            {
                FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving: true, PositionPacketFlushReason.Periodic10Hz, stepDir, hasStepDir);
                Periodic10HzPacketCount++;
                flushed = true;
            }
        }
        else
        {
            // 原地静止时发生显式朝向调整（如 Return 定身前转背或凝视背对）：大转向即时 flush，小转向按 10Hz 上报。
            var facingDelta = MathF.Abs(SyncRealtimeGuard.WrapAngleRad(normFacing - _lastFlushedFacingRad));
            if (facingDelta >= Profile.SharpTurnFlushThresholdRad
                || (facingDelta >= Profile.FacingChangeFlushThresholdRad && elapsedSinceFlush >= reportInterval))
            {
                FlushPacket(clientNowMs, clientPosXZ, normFacing, isMoving: false, PositionPacketFlushReason.FacingUpdate, Vector2.Zero, hasMoveDir: false);
                flushed = true;
            }
        }

        _lastSampleMoving = isMoving;
        _lastSamplePosXZ = clientPosXZ;

        // 统计客户端当前位置与服务端当前可见位置之间的真实空间滞后。
        var serverNow = GetServerStateAt(clientNowMs);
        var lagDist = Vector2.Distance(clientPosXZ, serverNow.PositionXZ);
        if (lagDist > MaxObservedPositionLagYalms)
            MaxObservedPositionLagYalms = lagDist;

        return flushed;
    }

    /// <summary>查询服务端在真值时刻 <paramref name="serverNowMs"/> 实际持有的滞后玩家坐标（X, Z）。</summary>
    public Vector2 GetServerPositionAt(long serverNowMs) => GetServerStateAt(serverNowMs).PositionXZ;

    /// <summary>查询服务端在真值时刻 <paramref name="serverNowMs"/> 实际持有的滞后玩家朝向（弧度）。</summary>
    public float GetServerFacingAt(long serverNowMs) => GetServerStateAt(serverNowMs).FacingRad;

    /// <summary>查询服务端在真值时刻 <paramref name="serverNowMs"/> 实际持有的完整滞后状态快照。</summary>
    public ServerObservedPlayerState GetServerStateAt(long serverNowMs)
    {
        if (_packets.Count == 0)
            return new ServerObservedPlayerState(Vector2.Zero, 0f, false, 0L, 0L, PositionPacketFlushReason.Initial);

        // 二分检索最后一个满足 ServerArrivedAtMs <= serverNowMs 的数据包。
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

        var pkt = _packets[best];
        return new ServerObservedPlayerState(
            pkt.PositionXZ,
            pkt.FacingRad,
            pkt.IsMoving,
            pkt.ClientSentAtMs,
            pkt.ServerArrivedAtMs,
            pkt.Reason);
    }

    /// <summary>
    /// 按 FFXIV 服务端双拍速度差模型校验玩家在静止/热病快照时刻 <paramref name="serverSnapMs"/> 是否满足绝对静止：
    /// 要求当前最新包为非移动态，且此前 <paramref name="stationarityWindowMs"/> 内抵达服务端的全部位置包坐标差 ≤ 0.02y。
    /// </summary>
    public bool WasServerStationaryAt(long serverSnapMs, long stationarityWindowMs = 100L)
    {
        if (_packets.Count == 0)
            return true;

        var latestIdx = FindLatestArrivedIndex(serverSnapMs);
        var latest = _packets[latestIdx];
        if (latest.IsMoving)
            return false;

        var windowStart = serverSnapMs - Math.Max(0L, stationarityWindowMs);
        for (var i = latestIdx - 1; i >= 0; i--)
        {
            var prev = _packets[i];
            if (Vector2.Distance(prev.PositionXZ, latest.PositionXZ) > 0.02f)
            {
                // 若最近一次坐标变化发生在静止判定窗口之内（即快照前不到一个 10Hz 节拍才刚停步），判为静止违例！
                if (latest.ServerArrivedAtMs > windowStart)
                    return false;
                break;
            }

            if (prev.ServerArrivedAtMs <= windowStart)
                break;
        }

        return true;
    }

    /// <summary>计算服务端真值事件经过 Downlink 延迟后在客户端可见的时刻（毫秒）。</summary>
    public long ComputeClientVisibleAtMs(long serverEventAtMs) =>
        serverEventAtMs + Math.Max(0L, Profile.DownlinkLatencyMs);

    /// <summary>
    /// 为未收到实测 <c>ActionEffect</c> 的预测脉冲波计算确定性 <c>0~80ms</c> 服务端 tick 抖动后的实际快照时刻（毫秒）。
    /// </summary>
    public long ComputeJitteredServerSnapMs(long nominalServerSnapMs, uint eventId, int seed)
    {
        var maxJitter = Math.Max(0L, Profile.ServerTickJitterMaxMs);
        if (maxJitter == 0L)
            return nominalServerSnapMs;

        var jitter = ComputeDeterministicJitterMs(eventId, seed, maxJitter);
        return nominalServerSnapMs + jitter;
    }

    /// <summary>确定性哈希生成 <c>[0, maxJitterMs]</c> 范围内的服务端 tick 抖动（零随机源、100% 可复现）。</summary>
    public static long ComputeDeterministicJitterMs(uint eventId, int seed, long maxJitterMs)
    {
        if (maxJitterMs <= 0L)
            return 0L;

        unchecked
        {
            var h = 2166136261u;
            h = (h ^ eventId) * 16777619u;
            h = (h ^ (uint)seed) * 16777619u;
            h ^= h >> 13;
            h *= 0x5bd1e995u;
            h ^= h >> 15;
            return (long)(h % (ulong)(maxJitterMs + 1L));
        }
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
        PositionPacketFlushReason reason,
        Vector2 moveDir,
        bool hasMoveDir)
    {
        var arrivedAt = clientNowMs + Math.Max(0L, Profile.UplinkLatencyMs);
        _packets.Add(new QuantizedPositionPacket(clientNowMs, arrivedAt, posXZ, facingRad, isMoving, reason));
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
