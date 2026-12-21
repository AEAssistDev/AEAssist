using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 时间轴/宿主命令「背对」租约：在持续时间内每帧把本地玩家转向触发时锁定目标的反方向。
/// 只写朝向、不提交动作；到期、脱战、死亡、停用或停止时自动结束。
/// </summary>
internal sealed class TimelineFaceAwayController(IMemApiCombat? combat)
{
    private bool _manualActive;
    private bool _autoActive;
    private long _deadlineMs;
    private ulong? _targetObjectId;

    /// <summary>当前是否存在有效背对效果（手动租约或自动凝视处理）。</summary>
    public bool IsActive => _manualActive || _autoActive;

    /// <summary>
    /// 开启或延长背对租约并锁定目标。重叠触发只延长、不缩短；<paramref name="durationMs"/> 非正数或无宿主能力时直接停止。
    /// </summary>
    public void Arm(long nowMs, long durationMs, ulong? targetObjectId)
    {
        if (combat is null || durationMs <= 0)
        {
            StopManual();
            return;
        }

        var capped = Math.Min(durationMs, FrameworkHostCommands.FaceAwayMaxDurationMs);
        var deadline = nowMs > long.MaxValue - capped ? long.MaxValue : nowMs + capped;
        if (_manualActive)
        {
            _deadlineMs = Math.Max(_deadlineMs, deadline);
            if (_targetObjectId is null && targetObjectId is > 0)
                _targetObjectId = targetObjectId;
            return;
        }

        _manualActive = true;
        _deadlineMs = deadline;
        if (targetObjectId is > 0)
            _targetObjectId = targetObjectId;
        else if (!_autoActive)
            _targetObjectId = null;
    }

    /// <summary>立即停止背对并清除锁定目标。</summary>
    public void Stop()
    {
        _manualActive = false;
        _autoActive = false;
        _targetObjectId = null;
    }

    /// <summary>仅停止手动租约；自动凝视处理由下一帧的凝视提示重新决定。</summary>
    public void StopManual()
    {
        _manualActive = false;
        if (!_autoActive)
            _targetObjectId = null;
    }

    /// <summary>每帧（调度器提交动作之后）执行朝向覆盖；<paramref name="autoFaceAway"/> 为真时覆盖自动凝视处理。</summary>
    public void Tick(in CombatFrame frame, bool allowed = true, bool autoFaceAway = false)
    {
        if (!allowed
            || combat is null
            || frame.Player.IsDead == true
            || (frame.Encounter.InCombat != true && frame.Encounter.CountdownRemainingMs is null))
        {
            Stop();
            return;
        }

        var nowMs = frame.Header.SampledAtMs;
        if (_manualActive && nowMs >= _deadlineMs)
            _manualActive = false;

        if (!autoFaceAway)
            _autoActive = false;
        else if (!_autoActive)
        {
            _autoActive = true;
            if (!_manualActive)
                _targetObjectId = null;
        }

        if (!_manualActive && !_autoActive)
        {
            _targetObjectId = null;
            return;
        }

        var targetId = _targetObjectId ?? frame.CurrentTarget.ObjectId;
        if (targetId is not > 0)
            return;
        _targetObjectId ??= targetId;
        if (!FrameQuery.TryFindEntity(in frame, targetId.Value, out var target)
            || frame.Player.PositionYalms is not { } playerPosition
            || target.PositionYalms is not { } targetPosition)
        {
            return;
        }

        var dx = playerPosition.X - targetPosition.X;
        var dz = playerPosition.Z - targetPosition.Z;
        if (dx * dx + dz * dz < 0.000001f)
            return;
        combat.SetRotation(MathF.Atan2(dx, dz));
    }
}
