using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>同场首领换成小型敌群后，用同一对象的连续掉血辅助判断短命目标。</summary>
internal struct MachinistTargetTrend
{
    private uint _bossHp;
    private ulong _target;
    private uint _maximum;
    private uint _initial;
    private uint _last;
    private long _startMs;
    private long _checkpointMs;
    private uint _checkpointHp;
    private long _lastHitMs;
    private long _previousHitMs;
    private long _sampleMs;
    private bool _pack;

    public void Observe(ICombatFrame frame, in EntitySnapshot target)
    {
        var now = frame.Header.SampledAtMs;
        if (now < _sampleMs)
            this = default;
        if (target.ObjectId == 0 || target.IsDummy == true || target.IsHostile != true
            || target.MaxHp is not > 0 || target.CurrentHp is not > 0 || target.CurrentHp > target.MaxHp)
        {
            _target = 0;
            return;
        }

        var hp = target.CurrentHp.Value;
        var max = target.MaxHp.Value;
        if (_target != target.ObjectId || max != _maximum || hp > _last
            || now - _sampleMs > MachinistJobFacts.BaseGcdMs)
        {
            _target = target.ObjectId;
            _maximum = max;
            _initial = _last = _checkpointHp = hp;
            _startMs = _checkpointMs = _lastHitMs = _previousHitMs = now;
            _pack = false;
        }
        _sampleMs = now;
        if (target.IsBoss == true && now - _startMs >= MachinistJobFacts.BaseGcdMs)
            _bossHp = Math.Max(_bossHp, max);

        // 量级差只用于识别换场候选，不能单独据此扣留爆发。
        if (max > _bossHp / 10)
            return;
        if (!_pack)
        {
            foreach (ref readonly var other in frame.Entities.Span)
            {
                if (other.ObjectId == _target || other.IsHostile != true || other.IsTargetable != true
                    || other.IsDead == true || other.IsDummy == true || other.MaxHp is not > 0
                    || other.MaxHp > _bossHp / 10)
                    continue;
                _pack = true;
                break;
            }
        }
        // 每半个野火窗口换一次基点，保留上一段作对照，不让最初几次掉血影响整个阶段。
        if (now - _checkpointMs >= MachinistJobFacts.WildfireDurationMs / 2)
        {
            _startMs = _checkpointMs;
            _initial = _checkpointHp;
            _checkpointMs = now;
            _checkpointHp = hp;
        }
        if (hp < _last)
        {
            _previousHitMs = _lastHitMs;
            _lastHitMs = now;
            _last = hp;
        }
    }

    // 同对象连续两次掉血后才采用趋势。每次插入复查，超过一拍未掉血就放行。
    public readonly bool MayExpireBefore(ulong objectId, long now, long requiredMs, long extraHp)
    {
        var elapsed = now - _startMs;
        return _pack && _previousHitMs > _startMs && objectId == _target && now == _sampleMs
            && elapsed >= MachinistJobFacts.BaseGcdMs / 2
            && now - _lastHitMs < MachinistJobFacts.BaseGcdMs
            && (_last + extraHp) * elapsed < (_initial - _last) * requiredMs;
    }
}
