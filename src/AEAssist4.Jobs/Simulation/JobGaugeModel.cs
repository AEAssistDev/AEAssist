using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs;

/// <summary>
/// 职业量谱的模拟模型基类，封装槽位读写、效果施加、计时演化与字段读取。
/// 采用引用类型以在注册表与世界实例中长期持有，避免跨边界拷贝或装箱 440 字节的 <see cref="JobGaugePayload"/>；世界侧不依赖具体职业。
/// </summary>
public abstract class JobGaugeModel
{
    /// <summary>这个模型管哪个职业的量谱。</summary>
    public abstract JobGaugeKind Kind { get; }

    /// <summary>量谱随时间演化的范围：<see cref="GaugeTimeScope.Timers"/> 时世界会调用 <see cref="AdvanceTime"/>。</summary>
    public virtual GaugeTimeScope TimeScope => GaugeTimeScope.None;

    /// <summary>仅在角色存活且处于战斗时推进的量谱计时。</summary>
    public virtual bool TimersRequireCombat => false;

    /// <summary>启用量谱计时所需的同步等级。</summary>
    public virtual byte MinimumTimerLevel => 1;

    /// <summary>当前动作速度倍率（GCD 复唱与咏唱时间均乘此值，1 表示无修正）。</summary>
    public virtual float ActionSpeedMultiplier => 1f;

    /// <summary>死亡或复活时将量谱重置为空状态；有初始资源或计时的职业需覆写。</summary>
    public virtual void ResetToEmpty()
    {
    }

    /// <summary>从一份载荷里剥出本职业的槽位。槽位为空 = 这个职业现在没有量谱。</summary>
    public abstract void SetPayload(in JobGaugePayload payload);

    /// <summary>把本职业的量谱包回一份"恰好一个槽位非空"的载荷（契约要求，发布器有断言）。</summary>
    public abstract JobGaugePayload GetPayload();

    /// <summary>照着一条效果改量谱。无槽位时静默跳过——效果是内容，量谱结构不在就没有那一项可改。</summary>
    public abstract void Apply(in SimulatedGaugeEffect effect);

    /// <summary>玩家状态消失时同步受该状态约束的量谱。</summary>
    public virtual void OnPlayerStatusRemoved(uint statusId, byte level) { }

    /// <summary>当前战歌生效以来已判定的「每 3 秒一次」资源机会次数（模拟侧探针量，不进 <see cref="CombatFrame"/>）。</summary>
    public virtual int SongProcCount => 0;

    /// <summary>推进会到期的量谱字段；<see cref="TimeScope"/> 为 <see cref="GaugeTimeScope.None"/> 时不会调用。</summary>
    /// <param name="deltaMs">本次推进毫秒数。</param>
    /// <param name="nowMs">推进后的世界时钟绝对毫秒（用于构成不与同序号冲突的随机判定键）。</param>
    /// <param name="procSeed">世界线随机 seed，由世界持有并传入。</param>
    /// <param name="procScript">当前场次的显式 proc 脚本；null 表示走内置采样。</param>
    public virtual void AdvanceTime(long deltaMs, long nowMs, ulong procSeed, SimulatedProcScript? procScript)
    {
    }

    /// <summary>按当前有效等级推进会到期的量谱字段；默认转发至不带等级的 <see cref="AdvanceTime(long, long, ulong, SimulatedProcScript?)"/>。</summary>
    public virtual void AdvanceTime(long deltaMs, long nowMs, ulong procSeed, SimulatedProcScript? procScript, byte playerLevel) =>
        AdvanceTime(deltaMs, nowMs, procSeed, procScript);

    /// <summary>下一条周期性 proc 判定的绝对时刻（毫秒）；无后续判定时返回 <see cref="long.MaxValue"/>。</summary>
    public virtual long NextProcAtMs(long nowMs) => long.MaxValue;

    /// <summary>量谱自身定时边界的最近绝对时刻（毫秒）；无边界时返回 <see cref="long.MaxValue"/>。</summary>
    public virtual long NextTimerBoundaryAtMs(long nowMs) => long.MaxValue;

    /// <summary>取走一次要推进指定复唱组已过时间的请求；无待处理请求时返回 false。</summary>
    public virtual bool TryTakeRecastAdvance(out ushort recastGroup, out long advanceMs)
    {
        recastGroup = 0;
        advanceMs = 0;
        return false;
    }

    /// <summary>读取指定字段的值；字段不属于本职业或量谱空缺时返回 false（条件判定视为不满足）。</summary>
    public abstract bool TryReadField(SimulatedGaugeFieldId field, out int value);

    /// <summary>本模型自管的自定义量谱字段元数据；默认空表。</summary>
    public virtual IReadOnlyList<CustomGaugeFieldMetadata> CustomGaugeFields => [];

    /// <summary>按槽位读取职业定义自管量谱字段；未声明该槽位时返回 false。</summary>
    public virtual bool TryReadCustomField(byte slot, out int value)
    {
        value = 0;
        return false;
    }

    /// <summary>按槽位写入职业定义自管量谱字段；未声明该槽位或越界时返回 false。</summary>
    public virtual bool TryWriteCustomField(byte slot, int value) => false;

    /// <summary>复制一份模型状态（含私有计时器与节拍计数），供世界分叉（Fork）使用。</summary>
    public abstract JobGaugeModel Clone();
}

/// <summary>一个职业的量谱随时间演化的范围。</summary>
public enum GaugeTimeScope : byte
{
    /// <summary>内容不随时间变（没有会到期的字段）。</summary>
    None,
    /// <summary>有会到期的字段，`AdvanceTime` 会在每次 `Advance` 里被调。</summary>
    Timers
}
