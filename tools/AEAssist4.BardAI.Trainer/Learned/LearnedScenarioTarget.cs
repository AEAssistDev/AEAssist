using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>学习场景里的一个目标（纯值）：出现/消失时刻与可选中区段；Targetable 为空 = 整个存活期可选中，DespawnMs 为 null = 打到战斗结束。</summary>
public sealed record LearnedScenarioTarget(
    string Id,
    uint DataId,
    long SpawnMs,
    long? DespawnMs,
    IReadOnlyList<TimelineInterval> Targetable);
