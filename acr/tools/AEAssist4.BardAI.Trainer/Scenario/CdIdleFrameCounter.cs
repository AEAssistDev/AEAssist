using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 独立 CD 技能的逐帧空转计数（与 KPI 的 idle-aligned / idle-free 同口径）：每一步，若某个 CD 技能处于满层
/// （<c>charges == maxCharges</c>），这一步的时长计为空转。只在世界推进的每一步调用 <see cref="Observe"/>。
///
/// <para>
/// 两套读数：<see cref="TotalIdleMs"/> 是"秒 × 技能数"的粗代理（早期训练标签用），
/// <see cref="FreeIdleCasts"/> / <see cref="AlignedIdleCasts"/> 是 KPI 的精确口径 —— 每一步的
/// <c>dt / 世界复唱</c> 累加，单位是"丢掉了几次施放"，自由组与对齐组分开，和门槛文件的
/// <c>idle-free</c> / <c>idle-aligned</c> 逐动作行同源。
/// </para>
/// </summary>
public sealed class CdIdleFrameCounter
{
    private readonly SimulatedCombatWorld _world;
    private readonly uint[] _canonicalIds;

    /// <summary>CD 技能（与 <c>BardKpiIdleCalculator.CdActions</c> 同一份名单）。</summary>
    private static readonly BardAction[] CdActions =
    [
        BardAction.EmpyrealArrow,
        BardAction.Sidewinder,
        BardAction.HeartbreakShot,
        BardAction.RainOfDeath,
        BardAction.RagingStrikes,
        BardAction.BattleVoice,
        BardAction.RadiantFinale,
        BardAction.Barrage,
        BardAction.WanderersMinuet,
        BardAction.MagesBallad,
        BardAction.ArmysPaeon,
    ];

    // 与 BardKpiIdleCalculator.FreeActions / AlignedActions 同一分组。
    private static readonly BardAction[] FreeActions =
    [
        BardAction.EmpyrealArrow,
        BardAction.Sidewinder,
        BardAction.HeartbreakShot,
        BardAction.RainOfDeath,
    ];

    private static readonly BardAction[] AlignedActions =
    [
        BardAction.RagingStrikes,
        BardAction.BattleVoice,
        BardAction.RadiantFinale,
        BardAction.Barrage,
        BardAction.WanderersMinuet,
        BardAction.MagesBallad,
        BardAction.ArmysPaeon,
    ];

    /// <summary>构造计数器。</summary>
    public CdIdleFrameCounter(SimulatedCombatWorld world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _canonicalIds = new uint[CdActions.Length];
        for (var index = 0; index < CdActions.Length; index++)
            _canonicalIds[index] = BardActions.Of(CdActions[index]).CanonicalId;
    }

    /// <summary>累计的空转毫秒（所有 CD 技能之和）。</summary>
    public double TotalIdleMs { get; private set; }

    /// <summary>自由组（九天 / 侧风 / 碎心 / 箭雨）丢掉的施放次数，KPI <c>idle-free</c> 的合计口径。</summary>
    public double FreeIdleCasts { get; private set; }

    /// <summary>对齐组（猛者 / 战斗之声 / 光明神 / 纷乱 / 三首歌）丢掉的施放次数，KPI <c>idle-aligned</c> 的合计口径。</summary>
    public double AlignedIdleCasts { get; private set; }

    /// <summary>推进一步后调用：每个满层的 CD 技能计入一步的空转。</summary>
    public void Observe(long stepMs)
    {
        foreach (var canonicalId in _canonicalIds)
        {
            var max = _world.MaxCharges(canonicalId);
            if (max <= 0)
                continue;
            if (_world.CurrentCharges(canonicalId) >= (uint)max)
            {
                TotalIdleMs += stepMs;
                var recastMs = _world.GetRecastTime(canonicalId).TotalMilliseconds;
                if (recastMs > 0)
                {
                    var lost = stepMs / recastMs;
                    if (IsFree(canonicalId))
                        FreeIdleCasts += lost;
                    else if (IsAligned(canonicalId))
                        AlignedIdleCasts += lost;
                }
            }
        }
    }

    private static bool IsFree(uint canonicalId)
    {
        foreach (var action in FreeActions)
        {
            if (BardActions.Of(action).CanonicalId == canonicalId)
                return true;
        }

        return false;
    }

    private static bool IsAligned(uint canonicalId)
    {
        foreach (var action in AlignedActions)
        {
            if (BardActions.Of(action).CanonicalId == canonicalId)
                return true;
        }

        return false;
    }
}
