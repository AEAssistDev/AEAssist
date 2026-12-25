using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// ACR 与职业时间轴之间的零分配位移租约仲裁叶节点通道（单线程、无构造依赖，避免宿主 DI 循环依赖）。
/// </summary>
[Service(typeof(IMobilityLeaseChannel))]
public sealed class MobilityLeaseChannel : IMobilityLeaseChannel, IMobilityLeaseSink
{
    private MobilityLease _acrLease;
    private bool _hasAcrLease;
    private MobilityLease _timelineLease;
    private bool _hasTimelineLease;
    private bool _timelinePhaseBound;

    /// <inheritdoc />
    void IMobilityLeaseSink.PublishMobilityLease(in MobilityLease lease) =>
        PublishAcrLease(in lease, lease.IssuedAtMs);

    /// <inheritdoc />
    void IMobilityLeaseSink.ClearMobilityLease() => ClearAcrLease();

    /// <inheritdoc />
    public void PublishAcrLease(in MobilityLease lease, long nowMs)
    {
        if (lease.Flags == MobilityLeaseFlags.None)
        {
            ClearAcrLease();
            return;
        }

        _acrLease = lease.IssuedAtMs > 0 || nowMs <= 0
            ? lease
            : lease with { IssuedAtMs = nowMs };
        _hasAcrLease = true;
    }

    /// <inheritdoc />
    public void ClearAcrLease()
    {
        _acrLease = default;
        _hasAcrLease = false;
    }

    /// <inheritdoc />
    public void PublishTimelineLease(in MobilityLease lease, long nowMs, bool phaseBound)
    {
        if (lease.Flags == MobilityLeaseFlags.None)
        {
            ClearTimelineAll();
            return;
        }

        _timelineLease = lease.IssuedAtMs > 0 || nowMs <= 0
            ? lease
            : lease with { IssuedAtMs = nowMs };
        _hasTimelineLease = true;
        _timelinePhaseBound = phaseBound;
    }

    /// <inheritdoc />
    public void ClearTimelinePhaseBound()
    {
        if (_timelinePhaseBound)
            ClearTimelineAll();
    }

    /// <inheritdoc />
    public void ClearTimelineAll()
    {
        _timelineLease = default;
        _hasTimelineLease = false;
        _timelinePhaseBound = false;
    }

    /// <inheritdoc />
    public void ClearAll()
    {
        ClearAcrLease();
        ClearTimelineAll();
    }

    /// <inheritdoc />
    public MobilityLease ResolveEffectiveLease(long nowMs)
    {
        if (_hasAcrLease && (_acrLease.IsExpiredAt(nowMs) || (!_acrLease.IsActive && !_acrLease.IsRevoked)))
            ClearAcrLease();

        if (_hasTimelineLease && (_timelineLease.IsExpiredAt(nowMs) || (!_timelineLease.IsActive && !_timelineLease.IsRevoked)))
            ClearTimelineAll();

        if (!_hasAcrLease)
            return _hasTimelineLease ? _timelineLease : default;

        if (!_hasTimelineLease)
            return _acrLease;

        // 双方均有效且未过期：显式撤销始终优先于授权，防止任一方误放行。
        if (_timelineLease.IsRevoked != _acrLease.IsRevoked)
            return _timelineLease.IsRevoked ? _timelineLease : _acrLease;

        // 同类（均为授权或均为撤销）按 Priority 仲裁；同优先级时显式时间轴脚本优先。
        if (_acrLease.Priority > _timelineLease.Priority)
            return _acrLease;

        return _timelineLease;
    }
}
