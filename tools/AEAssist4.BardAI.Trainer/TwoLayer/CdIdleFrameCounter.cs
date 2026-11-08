using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>
/// 独立 CD 技能的逐帧空转计数（与 KPI 的 idle-aligned / idle-free 同口径）：每一步，若某个 CD 技能处于满层
/// （<c>charges == maxCharges</c>），这一步的时长计为空转。只在世界推进的每一步调用 <see cref="Observe"/>。
/// </summary>
public sealed class CdIdleFrameCounter
{
    private readonly SimulatedCombatWorld _world;
    private readonly uint[] _canonicalIds;

    /// <summary>CD 技能（与 <c>BardKpiIdleCalculator.CdSkillActions</c> 同一份名单）。</summary>
    private static readonly BardAction[] CdSkills =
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

    /// <summary>构造计数器。</summary>
    public CdIdleFrameCounter(SimulatedCombatWorld world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _canonicalIds = new uint[CdSkills.Length];
        for (var index = 0; index < CdSkills.Length; index++)
            _canonicalIds[index] = BardActions.Of(CdSkills[index]).CanonicalId;
    }

    /// <summary>累计的空转毫秒（所有 CD 技能之和）。</summary>
    public double TotalIdleMs { get; private set; }

    /// <summary>推进一步后调用：每个满层的 CD 技能计入一步的空转。</summary>
    public void Observe(long stepMs)
    {
        foreach (var canonicalId in _canonicalIds)
        {
            var max = _world.MaxCharges(canonicalId);
            if (max <= 0)
                continue;
            if (_world.CurrentCharges(canonicalId) >= (uint)max)
                TotalIdleMs += stepMs;
        }
    }
}
