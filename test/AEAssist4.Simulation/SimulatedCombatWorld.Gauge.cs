using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;

namespace AEAssist4.Simulation;

// 量谱：`SimulatedCombatWorld` 的职业无关转发层，将载荷、效果与计时转发给当前职业定义的 `JobGaugeModel`。
public sealed partial class SimulatedCombatWorld
{
    // 模型属于当前世界。没有对应模型时只保留显式传入的载荷。
    private JobGaugeModel? _gaugeModel;

    private JobGaugePayload _unmanagedGauge;

    public SimulatedCombatWorld() : this(null) { }

    /// <summary>仅在本实例覆盖指定职业的模拟数据与钩子。</summary>
    public SimulatedCombatWorld(JobId job, IJobWorld world) : this((job, world)) { }

    private SimulatedCombatWorld((JobId Job, IJobWorld World)? local)
    {
        _override = local;
        ResolveJobTiming();
        ResetGaugeModel();
    }

    private IJobWorld? WorldForGauge(JobGaugeKind kind)
    {
        var definition = JobCatalog.ForGauge(kind);
        return _override is { } local && local.Job == definition?.Job ? local.World : definition?.World;
    }

    /// <summary>
    /// setup：装一份量谱。载荷的 <see cref="JobGaugeKind"/> 决定它归哪个职业的模型管；
    /// 未知量谱原样保留。
    /// </summary>
    public void SetGauge(JobGaugePayload gauge)
    {
        _gaugeModel = WorldForGauge(gauge.Kind)?.CreateGaugeModel();
        if (_gaugeModel is null)
        {
            _unmanagedGauge = gauge;
            RefreshGaugeEvents();
            return;
        }

        _gaugeModel.SetPayload(gauge);
        RefreshGaugeEvents();
    }

    private JobGaugePayload CurrentGauge => _gaugeModel?.GetPayload() ?? _unmanagedGauge;

    private void ResetGaugeModel()
    {
        _gaugeModel = _jobWorld?.CreateGaugeModel();
        _unmanagedGauge = default;
    }

    // 死亡把量谱打回空：模型自己定义的资源全部归零。不是换成 `CreateDefault()`——
    // 训练初始资源不一定为零。
    private void ResetGaugeToStart()
    {
        _gaugeModel?.ResetToEmpty();
    }

    /// <summary>
    /// 读一个量谱字段；读不到（没模型、字段不属于这个职业）返回 false，由条件判定判"不满足"。
    /// 中立的读口：世界只回答"这个字段是多少"，字段名与取值域的解释归调用侧（例如 ACR 侧把
    /// `ActiveSong` 的数值当 `BardSong` 用）。
    /// </summary>
    public bool TryReadGaugeField(SimulatedGaugeFieldId field, out int value)
    {
        if (_gaugeModel is null)
        {
            value = 0;
            return false;
        }

        return _gaugeModel.TryReadField(field, out value);
    }

    // 用载荷所属职业的读法处理施放快照，不读取当前模型的可变状态。
    private bool TryReadGaugeFieldOf(in JobGaugePayload gauge, SimulatedGaugeFieldId field, out int value)
    {
        if (WorldForGauge(gauge.Kind) is not { } world)
        {
            value = 0;
            return false;
        }

        return world.TryReadGaugeField(gauge, field, out value);
    }

    /// <summary>照着一条效果改量谱。没有模型时静默跳过（效果是内容，量谱结构不在）。</summary>
    private void ApplyGaugeEffect(in SimulatedGaugeEffect effect)
    {
        if (_gaugeModel is not { } model)
            return;
        model.Apply(effect);
        // 动作触发的即时复唱效果不能滞留到下一次 Advance（例如九天连箭的贤者诗心）。
        while (model.TryTakeRecastAdvance(out var recastGroup, out var advanceMs))
            AdvanceRecastGroup(recastGroup, advanceMs);
        // 换歌/打药可能改掉下一跳诗心判定与歌结束的时刻：重排量谱边界。
        RefreshGaugeEvents();
    }

    /// <summary>让会到期的量谱字段递减。模型说它的量谱不随时间变时不做任何事。</summary>
    /// <param name="deltaMs">这一段推进的毫秒数。</param>
    /// <param name="nowMs">推进之后的世界时钟读数：随机判定的语义键要落在绝对时刻上。</param>
    private void AdvanceGauge(long deltaMs, long nowMs)
    {
        if (_gaugeModel is not { TimeScope: GaugeTimeScope.Timers } model || !CanAdvanceGauge(model))
            return;

        model.AdvanceTime(deltaMs, nowMs, ProcSeed, _procScript, EffectivePlayerLevel);
        // 量谱模型只说"该把某个复唱组往前推多少"，复唱表在世界手里——这里取走并施加。
        while (model.TryTakeRecastAdvance(out var recastGroup, out var advanceMs))
            AdvanceRecastGroup(recastGroup, advanceMs);
        RefreshGaugeEvents();
    }

    private bool CanAdvanceGauge(JobGaugeModel model) =>
        EffectivePlayerLevel >= model.MinimumTimerLevel && (!model.TimersRequireCombat || (IsInCombat && !IsPlayerDead));
}
