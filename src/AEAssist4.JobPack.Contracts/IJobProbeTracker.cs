using System.Collections.Generic;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack;

// 探针跟踪器：职业包把本职业专属的世界读数写成 `WORLD` 行。
//
// 跟踪器实例由宿主每个探针创建一次并长期持有，所以跨帧比较的状态（上一帧的歌、诗心、最近一次提交）
// 放在实例字段里；但**包本身的无状态成员**（`BardJobPack` / `BardJobClient`）不许持有这些状态，
// 否则同一进程里多个探针会互相污染。`Observe` 只在调用期间读 context，不要把 context 存起来。
public interface IJobProbeTracker
{
    /// <summary>观察一次当前帧或一次动作事件；跨帧状态只能保存在本实例上。</summary>
    void Observe(in JobProbeContext context, IJobProbeSink sink);

    /// <summary>
    /// 这个动作是否有充能池（单层池也算）。宿主只在返回 true 的动作上写 `use.chgBefore`。
    /// <para>帧上只认得出上限 ≥2 的多充能动作：单层池与普通动作的 <c>MaximumCharges</c> 都是 1，
    /// 分不出来，所以只能由包按自己的动作表回答。默认 false 是给没有这类动作的包留的，
    /// 不实现不改变行为。</para>
    /// </summary>
    bool HasChargePool(uint actionId) => false;
}

// 探针输出的落点：按 channel 分行追加。`channel` 是行的种类（`gauge`、`link`、`mchAoe` 等），
// 宿主据此保留"这一行属于哪一类"的语义；`line` 已经是完整的 `WORLD <kind> | ...` 文本。
public interface IJobProbeSink
{
    /// <summary>追加一行诊断。</summary>
    void Append(string channel, string line);
}

// 一次探针观察的触发点。帧、提交、被挡、服务器事件四类都走同一个入口，包内按 Trigger 分支。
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

// 一次探针观察的输入：时间、帧、量谱载荷、触发点与本帧的提交/事件上下文。
//
// 这些都是宿主在调用点已经拿到的事实；包不能自己读世界，所以必须整份传进来。只加具名 init 属性，
// 不往主构造器追位置参数——ABI 的既有规矩。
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

    /// <summary>本帧读到的手残/动画锁毫秒（`IMemApiAction.AnimationLock` 的实时值）；读不到为 null。</summary>
    public float? AnimationLockMs { get; init; }
}
