using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>三段式合规防卡死自救所处阶段。</summary>
public enum StuckRecoveryStage : byte
{
    /// <summary>移动进展正常。</summary>
    Normal = 0,

    /// <summary>第一段：连续无进展触发微偏方向与可选合法跳跃。</summary>
    MicroDeflect = 1,

    /// <summary>第二段：微偏后仍无进展，触发 Navex 宏观路径重算。</summary>
    NavexReplan = 2,

    /// <summary>第三段：达到超时上限仍卡死，请求优雅退本重排。</summary>
    AbortAndRequeue = 3
}

/// <summary>三段式合规防卡死看门狗配置参数（纯值类型）。</summary>
public readonly struct StuckWatchdogConfig
{
    /// <summary>默认配置（3s 微偏 → 7s 重算 → 180s 优雅退本）。</summary>
    public static StuckWatchdogConfig Default => new()
    {
        MinProgressYalms = 0.45f,
        DeflectAfterSec = 3.0f,
        ReplanAfterSec = 7.0f,
        ReplanCooldownSec = 6.0f,
        AbortAfterSec = 180.0f,
        DeflectAngleRadians = 0.61f,
        AllowJumpOnDeflect = true
    };

    /// <summary>视为产生有效位移的最小水平距离（yalms）。</summary>
    public float MinProgressYalms { get; init; }

    /// <summary>触发第一段微偏方向的连续无进展时长（秒）。</summary>
    public float DeflectAfterSec { get; init; }

    /// <summary>触发第二段 Navex 重算的连续无进展时长（秒）。</summary>
    public float ReplanAfterSec { get; init; }

    /// <summary>第二段重算之间的冷却间隔（秒）。</summary>
    public float ReplanCooldownSec { get; init; }

    /// <summary>触发第三段优雅退本重排的总卡死超时（秒）。</summary>
    public float AbortAfterSec { get; init; }

    /// <summary>第一段微偏偏转角（弧度，默认约 35°）。</summary>
    public float DeflectAngleRadians { get; init; }

    /// <summary>第一段微偏时是否尝试一次合法跳跃。</summary>
    public bool AllowJumpOnDeflect { get; init; }
}

/// <summary>防卡死看门狗单帧评估决策（值类型，零分配）。</summary>
public readonly record struct StuckRecoveryDecision(
    StuckRecoveryStage Stage,
    bool ShouldDeflect,
    Vector2 DeflectDirectionXZ,
    bool ShouldJump,
    bool ShouldReplan,
    bool ShouldAbortDuty,
    float StuckDurationSec);

/// <summary>
/// 三段式合规防卡死看门狗（零瞬移、严禁 <c>SetPos</c>、无裸 <c>Stopwatch</c>）：
/// 1) 连续无进展先输出微偏方向与可选跳跃并向局部缓存上报受阻方向；
/// 2) 继续无进展触发 <see cref="MacroNavexController"/> 路径重算；
/// 3) 超时后上报优雅退本重排信号。
/// </summary>
public sealed class StuckWatchdog
{
    private StuckWatchdogConfig _config;
    private Vector3 _anchorPos;
    private bool _hasAnchor;
    private float _lastProgressSec;
    private float _lastReplanTriggerSec = float.NegativeInfinity;
    private float _lastJumpTriggerSec = float.NegativeInfinity;
    private int _deflectSign = 1;
    private StuckRecoveryStage _stage = StuckRecoveryStage.Normal;

    /// <summary>构造防卡死看门狗。</summary>
    public StuckWatchdog(in StuckWatchdogConfig? config = null)
    {
        _config = NormalizeConfig(config ?? StuckWatchdogConfig.Default);
    }

    /// <summary>当前自救阶段。</summary>
    public StuckRecoveryStage Stage => _stage;

    /// <summary>当前生效配置。</summary>
    public StuckWatchdogConfig Config
    {
        get => _config;
        set => _config = NormalizeConfig(value);
    }

    /// <summary>重置卡死计时器与基准锚点。</summary>
    public void Reset(Vector3 currentPos, float nowSec)
    {
        _anchorPos = currentPos;
        _hasAnchor = true;
        _lastProgressSec = nowSec;
        _lastReplanTriggerSec = float.NegativeInfinity;
        _lastJumpTriggerSec = float.NegativeInfinity;
        _stage = StuckRecoveryStage.Normal;
    }

    /// <summary>
    /// 评估当前帧是否卡死并产出对应阶段的合规自救动作。
    /// 当 <paramref name="isSupposedToMove"/> 为 false（例如过场/读条/用户手动控制/等待队友）时自动清零计时避免误报。
    /// </summary>
    public StuckRecoveryDecision Evaluate(
        Vector3 currentPos,
        Vector3 desiredForwardOrToTarget,
        bool isSupposedToMove,
        float nowSec)
    {
        if (!isSupposedToMove)
        {
            Reset(currentPos, nowSec);
            return new StuckRecoveryDecision(
                StuckRecoveryStage.Normal,
                ShouldDeflect: false,
                DeflectDirectionXZ: Vector2.Zero,
                ShouldJump: false,
                ShouldReplan: false,
                ShouldAbortDuty: false,
                StuckDurationSec: 0f);
        }

        if (!_hasAnchor)
        {
            Reset(currentPos, nowSec);
            return new StuckRecoveryDecision(
                StuckRecoveryStage.Normal,
                ShouldDeflect: false,
                DeflectDirectionXZ: Vector2.Zero,
                ShouldJump: false,
                ShouldReplan: false,
                ShouldAbortDuty: false,
                StuckDurationSec: 0f);
        }

        var movedSq = HorizontalDistanceSquared(_anchorPos, currentPos);
        if (movedSq >= _config.MinProgressYalms * _config.MinProgressYalms)
        {
            Reset(currentPos, nowSec);
            return new StuckRecoveryDecision(
                StuckRecoveryStage.Normal,
                ShouldDeflect: false,
                DeflectDirectionXZ: Vector2.Zero,
                ShouldJump: false,
                ShouldReplan: false,
                ShouldAbortDuty: false,
                StuckDurationSec: 0f);
        }

        var stuckSec = MathF.Max(0f, nowSec - _lastProgressSec);

        // 第三段：达到超时上限 → 请求优雅退本重排。
        if (stuckSec >= _config.AbortAfterSec)
        {
            _stage = StuckRecoveryStage.AbortAndRequeue;
            return new StuckRecoveryDecision(
                StuckRecoveryStage.AbortAndRequeue,
                ShouldDeflect: false,
                DeflectDirectionXZ: Vector2.Zero,
                ShouldJump: false,
                ShouldReplan: false,
                ShouldAbortDuty: true,
                StuckDurationSec: stuckSec);
        }

        // 第二段：微偏无效 → 周期性触发 Navex 宏观路径重算。
        if (stuckSec >= _config.ReplanAfterSec)
        {
            var wasReplan = _stage == StuckRecoveryStage.NavexReplan;
            _stage = StuckRecoveryStage.NavexReplan;

            var shouldReplan = !wasReplan || (nowSec - _lastReplanTriggerSec) >= _config.ReplanCooldownSec;
            if (shouldReplan)
            {
                _lastReplanTriggerSec = nowSec;
                _deflectSign = -_deflectSign;
            }

            return new StuckRecoveryDecision(
                StuckRecoveryStage.NavexReplan,
                ShouldDeflect: false,
                DeflectDirectionXZ: Vector2.Zero,
                ShouldJump: false,
                ShouldReplan: shouldReplan,
                ShouldAbortDuty: false,
                StuckDurationSec: stuckSec);
        }

        // 第一段：初次连续无进展 → 微偏方向 + 可选跳跃。
        if (stuckSec >= _config.DeflectAfterSec)
        {
            if (_stage == StuckRecoveryStage.Normal)
                _deflectSign = -_deflectSign;
            _stage = StuckRecoveryStage.MicroDeflect;

            var deflectDir = ComputeDeflectedDirectionXZ(desiredForwardOrToTarget, _deflectSign * _config.DeflectAngleRadians);
            var shouldJump = _config.AllowJumpOnDeflect && (nowSec - _lastJumpTriggerSec) >= 2.0f;
            if (shouldJump)
                _lastJumpTriggerSec = nowSec;

            return new StuckRecoveryDecision(
                StuckRecoveryStage.MicroDeflect,
                ShouldDeflect: true,
                DeflectDirectionXZ: deflectDir,
                ShouldJump: shouldJump,
                ShouldReplan: false,
                ShouldAbortDuty: false,
                StuckDurationSec: stuckSec);
        }

        _stage = StuckRecoveryStage.Normal;
        return new StuckRecoveryDecision(
            StuckRecoveryStage.Normal,
            ShouldDeflect: false,
            DeflectDirectionXZ: Vector2.Zero,
            ShouldJump: false,
            ShouldReplan: false,
            ShouldAbortDuty: false,
            StuckDurationSec: stuckSec);
    }

    private static Vector2 ComputeDeflectedDirectionXZ(Vector3 baseDir, float angleRad)
    {
        var flat = new Vector2(baseDir.X, baseDir.Z);
        var lenSq = flat.LengthSquared();
        var unit = lenSq > 1e-6f ? flat / MathF.Sqrt(lenSq) : new Vector2(1f, 0f);
        var cos = MathF.Cos(angleRad);
        var sin = MathF.Sin(angleRad);
        return new Vector2((unit.X * cos) - (unit.Y * sin), (unit.X * sin) + (unit.Y * cos));
    }

    private static float HorizontalDistanceSquared(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return (dx * dx) + (dz * dz);
    }

    private static StuckWatchdogConfig NormalizeConfig(in StuckWatchdogConfig cfg)
    {
        var minProg = float.IsFinite(cfg.MinProgressYalms) ? Math.Clamp(cfg.MinProgressYalms, 0.1f, 5f) : 0.45f;
        var deflect = float.IsFinite(cfg.DeflectAfterSec) ? Math.Clamp(cfg.DeflectAfterSec, 0.5f, 30f) : 3.0f;
        var replan = float.IsFinite(cfg.ReplanAfterSec) ? Math.Clamp(cfg.ReplanAfterSec, deflect + 0.5f, 60f) : MathF.Max(deflect + 2f, 7.0f);
        var cooldown = float.IsFinite(cfg.ReplanCooldownSec) ? Math.Clamp(cfg.ReplanCooldownSec, 1f, 60f) : 6.0f;
        var abort = float.IsFinite(cfg.AbortAfterSec) ? Math.Clamp(cfg.AbortAfterSec, replan + 1f, 600f) : 180.0f;
        var angle = float.IsFinite(cfg.DeflectAngleRadians) ? Math.Clamp(cfg.DeflectAngleRadians, 0.15f, 1.4f) : 0.61f;
        return new StuckWatchdogConfig
        {
            MinProgressYalms = minProg,
            DeflectAfterSec = deflect,
            ReplanAfterSec = replan,
            ReplanCooldownSec = cooldown,
            AbortAfterSec = abort,
            DeflectAngleRadians = angle,
            AllowJumpOnDeflect = cfg.AllowJumpOnDeflect
        };
    }
}
