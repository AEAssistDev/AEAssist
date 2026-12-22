using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 全宿主唯一的 Run 级跨阶段共享黑板服务（<see cref="SharedEncounterBlackboard"/> 单例宿主）：
/// 供副本时间轴感知脚本（<see cref="ITimelineEncounterContext"/>）、职业时间轴脚本（<see cref="ITimelineJobContext"/>）与 Trust 共享。
/// 仅在 <see cref="SyncRun"/> 检测到 Run 代次变化时清空，转阶段绝不清空；变更边沿按来源自动写入结构化战斗日志（<c>enc.bb.write</c> / <c>trust.bb.write</c>）。
/// </summary>
[Service]
public sealed class RunBlackboardService
{
    private static volatile IRunBlackboard? _currentBlackboard;

    private readonly SharedEncounterBlackboard _blackboard;
    private long _syncedRunGeneration;

    /// <summary>构造 Run 级共享黑板服务并挂接结构化战斗日志边沿观察器。</summary>
    public RunBlackboardService()
    {
        _blackboard = new SharedEncounterBlackboard(OnBlackboardChanged);
    }

    /// <summary>当前框架帧作用域内的活动宿主黑板（供未显式传参的时间轴宿主零分配读取）。</summary>
    internal static IRunBlackboard? CurrentBlackboard => _currentBlackboard;

    /// <summary>宿主唯一共享黑板的读写面。</summary>
    public IRunBlackboard Blackboard => _blackboard;

    /// <summary>宿主唯一共享黑板的只读视图。</summary>
    public IRunBlackboardRead ReadView => _blackboard;

    /// <summary>当前已同步的 Run 代次编号。</summary>
    public long RunGeneration => _blackboard.RunGeneration;

    /// <summary>在单帧调用作用域内切换当前活动共享黑板并返回前值，确保嵌套/测试严格隔离。</summary>
    internal static IRunBlackboard? SwapCurrent(IRunBlackboard? next) =>
        Interlocked.Exchange(ref _currentBlackboard, next);

    /// <summary>
    /// 与时间轴 <see cref="TimelineInterpreter.RunGeneration"/> 同步：
    /// 仅在 <paramref name="runGeneration"/> 发生变更时清空全部黑板状态，转阶段调用同代次绝不清空。
    /// </summary>
    /// <returns>若本次同步触发了清空则返回 true，否则返回 false。</returns>
    public bool SyncRun(long runGeneration)
    {
        if (_syncedRunGeneration == runGeneration)
            return false;

        _syncedRunGeneration = runGeneration;
        _blackboard.Reset(runGeneration);
        return true;
    }

    /// <summary>显式强制清空并切换到指定 Run 代次。</summary>
    public void ResetRun(long runGeneration)
    {
        _syncedRunGeneration = runGeneration;
        _blackboard.Reset(runGeneration);
    }

    private static void OnBlackboardChanged(RunBlackboardChangeEvent change)
    {
        if (!CombatLog.IsActive)
            return;

        if (change.Kind == RunBlackboardChangeKind.Reset)
        {
            CombatLog.Info(
                CombatLogCategory.Enc,
                "enc.bb.reset",
                nameof(RunBlackboardService),
                null,
                CombatLog.Field("runGen", change.RunGeneration));
            return;
        }

        var kindLabel = FormatKind(change.Kind);
        var keyLabel = !string.IsNullOrEmpty(change.Key)
            ? change.Key
            : change.SequenceLane >= 0
                ? string.Create(CultureInfo.InvariantCulture, $"lane:{change.SequenceLane}")
                : string.Create(CultureInfo.InvariantCulture, $"0x{change.KeyHash:X16}");
        var valSummary = FormatValueSummary(in change);

        if (string.Equals(change.Source, "trust", StringComparison.OrdinalIgnoreCase))
        {
            CombatLog.TrustBlackboardWrite(
                kind: kindLabel,
                key: keyLabel,
                valueSummary: valSummary,
                entityId: change.UInt64Value,
                runGeneration: change.RunGeneration,
                src: nameof(RunBlackboardService));
            return;
        }

        CombatLog.Info(
            CombatLogCategory.Enc,
            "enc.bb.write",
            nameof(RunBlackboardService),
            null,
            CombatLog.Field("kind", kindLabel),
            CombatLog.Field("key", keyLabel),
            valSummary is null ? CombatLog.FieldNull("val") : CombatLog.Field("val", valSummary),
            CombatLog.Field("source", string.IsNullOrEmpty(change.Source) ? "enc" : change.Source),
            CombatLog.Field("entityId", change.UInt64Value),
            CombatLog.Field("runGen", change.RunGeneration));
    }

    private static string FormatKind(RunBlackboardChangeKind kind) => kind switch
    {
        RunBlackboardChangeKind.Variable => "variable",
        RunBlackboardChangeKind.Flag => "flag",
        RunBlackboardChangeKind.Int => "int",
        RunBlackboardChangeKind.Float => "float",
        RunBlackboardChangeKind.Vec2 => "vec2",
        RunBlackboardChangeKind.EntityId => "entityId",
        RunBlackboardChangeKind.Mask => "mask",
        RunBlackboardChangeKind.Spatial => "spatial",
        RunBlackboardChangeKind.Sequence => "sequence",
        _ => "reset",
    };

    private static string? FormatValueSummary(in RunBlackboardChangeEvent change) => change.Kind switch
    {
        RunBlackboardChangeKind.Variable => change.StringValue,
        RunBlackboardChangeKind.Flag => change.BoolValue ? "true" : "false",
        RunBlackboardChangeKind.Int => change.IntValue.ToString(CultureInfo.InvariantCulture),
        RunBlackboardChangeKind.Float => change.FloatValue.ToString("G6", CultureInfo.InvariantCulture),
        RunBlackboardChangeKind.Vec2 => string.Create(CultureInfo.InvariantCulture, $"({change.Vec2Value.X:F2},{change.Vec2Value.Y:F2})"),
        RunBlackboardChangeKind.EntityId => string.Create(CultureInfo.InvariantCulture, $"0x{change.UInt64Value:X}"),
        RunBlackboardChangeKind.Mask => string.Create(CultureInfo.InvariantCulture, $"0x{change.UInt64Value:X2}"),
        RunBlackboardChangeKind.Spatial => change.Removed
            ? "removed"
            : string.Create(CultureInfo.InvariantCulture, $"({change.Vec2Value.X:F2},{change.Vec2Value.Y:F2})@{change.StringValue}"),
        RunBlackboardChangeKind.Sequence => change.Removed
            ? string.Create(CultureInfo.InvariantCulture, $"len={change.IntValue}")
            : string.Create(CultureInfo.InvariantCulture, $"push={change.SequenceByte},len={change.IntValue}"),
        _ => null,
    };
}
