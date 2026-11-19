using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.Simulation;

// 职业量谱模型的注册表：`JobGaugeKind` → 那个职业的模型实例。
//
// 世界按当前载荷的 `Kind` 在这里查模型，不认识任何具体职业。注册表里没有的职业 = 空量谱
// （今天的空槽位行为：效果静默跳过、字段读不到、条件判不满足）。
//
// 加一个新职业要动的就是两处：这里加一行 + 写那个职业的 `JobGaugeModel` 实现。
internal static class SimulatedGaugeRegistry
{
    /// <summary>
    /// 载荷结构版本。它是契约那边定的常量（`src/AEAssist4/Framework/MemApi/JobGaugeMapping.cs:17`
    /// 的 `PayloadSchemaVersion`），这里是它在模拟环境里的同一个值——模拟工程不引用 Core，所以抄一份；
    /// 契约里写着它固定为 1（加职业槽位不改已有槽位的结构语义），改它等于改 ABI。
    /// </summary>
    public const int PayloadSchemaVersion = 1;

    /// <summary>
    /// 造一份归属于调用方的量谱模型。世界在 `SetGauge` 时调它，于是"当前量谱"永远只有一份出处。
    /// 不注册的职业返回 null，由调用方按"空量谱"处理（效果静默跳过、字段读不到、条件判不满足）。
    ///
    /// 不要改回"返回一个共用实例"：`JobGaugeModel` 承载可变状态（`Apply` / `AdvanceTime` 都改它），
    /// 共用一个实例会让并行的两个世界互相改对方的量谱，症状是"单跑绿、全量红"。
    /// </summary>
    public static JobGaugeModel? CreateFor(JobGaugeKind kind) => kind switch
    {
        JobGaugeKind.Bard => BardGaugeModel.CreateDefault(),
        JobGaugeKind.Machinist => new MachinistGaugeModel(),
        // 其余职业：等它的场景来的时候在这里加一行，并写一个 `JobGaugeModel` 实现。
        _ => null
    };

    /// <summary>
    /// 造一份归属于调用方的量谱模型（`Reset` 与字段初始化用它开工）。每次都新建——量谱是可变状态，
    /// 共用一个实例会让两个世界互相改对方的量谱，而那种错看起来像"测试之间串了"。
    /// </summary>
    public static JobGaugeModel CreateDefault() => BardGaugeModel.CreateDefault();

    /// <summary>
    /// 从一份指定的载荷里读一个字段。条件判定用它判"这一发落下之前的世界"。
    ///
    /// 它只读载荷本身、不碰任何模型实例：拿模型当中间站（`SetPayload` → 读）会让并行的两个世界
    /// 互相改对方读到的那份载荷，症状是"单独跑绿、全量跑红"。共用实例那条路已经移除，
    /// 见 `CreateFor` 的注释。
    ///
    /// 读不到（没注册模型、字段不属于那个职业）返回 false，不是返回 0：0 与"读不到"是两件事，
    /// "有歌在唱"与"活动歌恰好是 None"同理。
    /// </summary>
    public static bool TryReadField(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value)
    {
        if (gauge.Kind == JobGaugeKind.Bard)
            return BardGaugeModel.TryReadFieldOf(gauge.Bard, field, out value);
        if (gauge.Kind == JobGaugeKind.Machinist)
            return MachinistGaugeModel.TryReadFieldOf(gauge.Machinist, field, out value);

        value = 0;
        return false;
    }
}
