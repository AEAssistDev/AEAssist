using System.Collections.Generic;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs;

/// <summary>
/// 职业定义探针跟踪器，用于输出本职业专属的 <c>WORLD</c> 诊断行；跨帧状态仅保存在本实例内，不得保留 <see cref="JobProbeContext"/>。
/// </summary>
public interface IJobProbeTracker
{
    /// <summary>观察一次当前帧或一次动作事件；跨帧状态只能保存在本实例上。</summary>
    void Observe(in JobProbeContext context, IJobProbeSink sink);

    /// <summary>判断动作是否拥有充能池（含单层池），决定是否输出 <c>use.chgBefore</c>。</summary>
    bool HasChargePool(uint actionId) => false;
}

/// <summary>探针诊断行输出汇；按通道（<c>gauge</c>、<c>link</c> 等）追加完整 <c>WORLD</c> 行文本。</summary>
public interface IJobProbeSink
{
    /// <summary>追加一行诊断。</summary>
    void Append(string channel, string line);
}

/// <summary>探针观察触发点分类。</summary>
public enum JobProbeTrigger : byte
{
    /// <summary>一帧发布完成（每帧一次，无论有没有量谱）。</summary>
    Frame,
    /// <summary>一次提交成功进入游戏（或至少交给了游戏）。</summary>
    Use,
    /// <summary>一次提交在 `ValidateLive` 被挡下。</summary>
    Blocked,
    /// <summary>一条服务器/战斗日志事件（`RequestAccepted` / `ActionEffect` 等）。</summary>
    Event
}

/// <summary>探针观察输入上下文（新增字段使用具名 <c>init</c> 属性，不修改主构造签名）。</summary>
public readonly struct JobProbeContext
{
    /// <summary>采样时刻（毫秒，单调时钟）。</summary>
    public long NowMs { get; init; }

    /// <summary>本帧量谱载荷；<see cref="HasGauge"/> 为 false 时内容是空载荷。</summary>
    public JobGaugePayload Gauge { get; init; }

    /// <summary>本帧是否真的读到了量谱分区。</summary>
    public bool HasGauge { get; init; }

    /// <summary>本帧的完整事实；包只读，不改。</summary>
    public CombatFrame Frame { get; init; }

    /// <summary>本次观察的触发点。</summary>
    public JobProbeTrigger Trigger { get; init; }

    /// <summary>本帧是否开着 `VerboseLog`（部分诊断行只在详细日志里出现）。</summary>
    public bool Verbose { get; init; }

    /// <summary>本帧的 rotation 设置；没有 plan 或没有设置时为 null。</summary>
    public IReadOnlyDictionary<string, SettingValue>? Settings { get; init; }

    /// <summary>本次提交的意图；<see cref="JobProbeTrigger.Use"/> / <see cref="JobProbeTrigger.Blocked"/> 之外是默认值。</summary>
    public ActionIntent Intent { get; init; }

    /// <summary>本次提交实际解析到的动作 id；非提交触发点为 0。</summary>
    public uint ActualId { get; init; }

    /// <summary>本次提交是否成功；被挡与事件触发点为 false。</summary>
    public bool Success { get; init; }

    /// <summary>本次触发对应的战斗事件；只有 <see cref="JobProbeTrigger.Event"/> 有效。</summary>
    public CombatEvent Event { get; init; }

    /// <summary>本帧读到的动画锁毫秒（<c>IMemApiAction.AnimationLock</c> 实时值）；读不到为 null。</summary>
    public float? AnimationLockMs { get; init; }
}
