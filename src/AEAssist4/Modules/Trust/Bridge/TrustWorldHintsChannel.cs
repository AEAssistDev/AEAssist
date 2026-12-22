using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Modules;

namespace AEAssist4.Trust;

/// <summary>
/// 内置 Trust 机制求解器的单线程帧提示发布槽。
/// 求解器在每帧采样后将转换好的 <see cref="WorldHintsFrameOutput"/> 发布到此槽；
/// 当 <see cref="IsTrustSolverActive"/> 为 true 时，<see cref="CompositeWorldHintsProvider"/> 独占写入权并屏蔽 BMR。
/// </summary>
[Service]
public sealed class TrustWorldHintsChannel
{
    private Func<Vector3, bool>? _positionSafeProbe;
    private Func<Vector3, Vector3, bool>? _dashSafeProbe;

    /// <summary>内置 Trust 求解器当前是否处于激活接管状态。</summary>
    public bool IsTrustSolverActive { get; private set; }

    /// <summary>最近一次发布对应的帧单调时间戳（毫秒）。</summary>
    public long LastPublishedAtMs { get; private set; } = long.MinValue;

    /// <summary>最近一次发布的帧提示输出（强制独占语义）。</summary>
    public WorldHintsFrameOutput LatestOutput { get; private set; }

    /// <summary>发布内置求解器的单帧提示输出并激活独占接管。</summary>
    public void Publish(in WorldHintsFrameOutput output, long sampledAtMs)
    {
        IsTrustSolverActive = true;
        LastPublishedAtMs = sampledAtMs;
        LatestOutput = output with { IsExclusive = true };
    }

    /// <summary>直接通过 <see cref="TrustSolverHintsAdapter"/> 转换求解器结果并发布。</summary>
    public WorldHintsFrameOutput PublishFromSolver(in SolverResult result, in TrustSolverHintsContext context)
    {
        var output = TrustSolverHintsAdapter.Convert(in result, in context);
        Publish(in output, context.SampledAtMs);
        return output;
    }

    /// <summary>注册可选的按需几何安全探针（供突进/落点实时校验）。</summary>
    public void SetGeometrySafetyProbes(
        Func<Vector3, bool>? positionSafeProbe,
        Func<Vector3, Vector3, bool>? dashSafeProbe)
    {
        _positionSafeProbe = positionSafeProbe;
        _dashSafeProbe = dashSafeProbe;
    }

    /// <summary>评估指定落点在内置求解器当前危险集下是否安全。</summary>
    public bool IsPositionSafe(in CombatFrame frame, Vector3 destination)
    {
        if (!IsTrustSolverActive || frame.Encounter.IsPvp == true)
            return true;

        if (_positionSafeProbe is { } probe)
            return probe(destination);

        return LatestOutput.WorldHints.IsPositionSafe ?? true;
    }

    /// <summary>评估突进轨迹在内置求解器当前危险集下是否安全。</summary>
    public bool IsDashSafe(in CombatFrame frame, Vector3 from, Vector3 to)
    {
        if (!IsTrustSolverActive || frame.Encounter.IsPvp == true)
            return true;

        if (LatestOutput.WorldHints.ImminentSpecialMode == WorldSpecialMode.NoMovement)
            return false;

        if (_dashSafeProbe is { } probe)
            return probe(from, to);

        return LatestOutput.WorldHints.IsDashSafe ?? true;
    }

    /// <summary>停用内置求解器通道并清空缓存，将提示控制权无缝交回 BossModReborn。</summary>
    public void Deactivate()
    {
        IsTrustSolverActive = false;
        LastPublishedAtMs = long.MinValue;
        LatestOutput = default;
        _positionSafeProbe = null;
        _dashSafeProbe = null;
    }
}
