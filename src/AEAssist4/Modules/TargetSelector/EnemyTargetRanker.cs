using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Modules;

namespace AEAssist4.TargetSelector;

// 在已有帧快照上做线性匹配和选优，工作表复用且只在框架线程使用。
internal sealed class EnemyTargetRanker(IEnumerable<IDutyTargetRule> dutyRules)
{
    private readonly Dictionary<uint, IDutyTargetRule[]> _dutyRules = dutyRules
        .SelectMany(rule => rule.TerritoryIds.Select(territoryId => (territoryId, rule)))
        .GroupBy(entry => entry.territoryId, entry => entry.rule)
        .ToDictionary(group => group.Key, group => group.ToArray());

    // 与生产帧分区容量一致：不会为了给敌人补齐血量而逐个线扫实体快照。
    private readonly HashSet<ulong> _listed = new(64);
    private readonly HashSet<ulong> _blocked = new(16);
    private readonly EntitySnapshot[] _enemies = new EntitySnapshot[256];
    private readonly EntitySnapshot[] _excluded = new EntitySnapshot[256];
    private readonly AoeTargetCandidate[] _candidates = new AoeTargetCandidate[256];

    public EntitySnapshot? Pick(in CombatFrame frame, TargetSelectorSettings settings, bool preserveCurrent) =>
        Pick(frame, settings, preserveCurrent, out _);

    public EntitySnapshot? Pick(in CombatFrame frame, TargetSelectorSettings settings, bool preserveCurrent,
        out AoeTargetingDecision aoeDecision, IAoeTargetingProvider? aoe = null, long epoch = 0,
        IReadOnlySet<ulong>? invincibleTargets = null)
    {
        aoeDecision = default;
        var inCombat = (frame.Encounter.InCombat ?? frame.Player.InCombat) == true;
        var enemyList = frame.EnemyList;
        var restrictToList = enemyList.IsAvailable && (inCombat || !enemyList.Entries.IsEmpty);
        _dutyRules.TryGetValue(frame.Header.TerritoryId, out var rules);
        if (rules is null && restrictToList && enemyList.Entries.IsEmpty)
            return null;

        _listed.Clear();
        if (restrictToList)
            foreach (ref readonly var entry in enemyList.Entries.Span)
                _listed.Add(entry.ObjectId);

        _blocked.Clear();
        foreach (ref readonly var entry in frame.BlockedTargets.Span)
            if (entry.ExpiresAtMs > frame.Header.SampledAtMs)
                _blocked.Add(entry.ObjectId);

        var entities = frame.Entities.Span;
        var current = frame.CurrentTarget.ObjectId ?? 0;
        var keepCurrent = settings.KeepCurrentTarget && current != 0;
        var bestIndex = -1;
        long bestDutyPriority = 0;
        double bestScore = 0;
        var priority = settings.Priority;
        var range = settings.RangeYalms;
        var enemyCount = 0;
        var excludedCount = 0;
        var candidateCount = 0;
        var canUseAoe = aoe is not null && CanScoreAoe(frame);
        long candidateDutyPriority = long.MinValue;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            var id = entity.ObjectId;
            if (id == 0)
                continue;

            var hostile = entity.Category == CombatEntityCategory.Hostile && entity.IsHostile == true && id != frame.Player.ObjectId;
            var mechanicTarget = id != frame.Player.ObjectId
                && entity.Category is CombatEntityCategory.Friendly or CombatEntityCategory.Hostile
                && IsMechanicTarget(rules, frame, entity);
            var alive = entity.IsDead == false && entity.CurrentHp != 0 && entity.IsTargetable == true;
            if (id == current)
            {
                // 保留玩家选中的队友、友方或交互物，也不为它们推送AoE建议。
                if (!hostile && !mechanicTarget)
                    return null;
                keepCurrent |= preserveCurrent && alive;
            }

            if ((!hostile && !mechanicTarget) || !alive)
                continue;
            if (_blocked.Contains(id)
                || invincibleTargets?.Contains(id) == true
                || settings.ExcludeTrainingDummies && entity.IsDummy == true
                || !mechanicTarget && (restrictToList ? !_listed.Contains(id) : inCombat && entity.InCombat != true)
                || !TryGetDutyPriority(rules, frame, entity, out var dutyPriority))
            {
                if (canUseAoe && excludedCount < _excluded.Length)
                    _excluded[excludedCount++] = entity;
                else
                    canUseAoe = false;
                continue;
            }
            if (canUseAoe && enemyCount < _enemies.Length)
                _enemies[enemyCount++] = entity;
            else
                canUseAoe = false;
            if (FrameQuery.HitboxDistanceYalms(frame.Player, entity) is not { } distance
                || !float.IsFinite(distance) || distance > range)
                continue;

            var score = Score(priority, entity, distance);
            if (canUseAoe && dutyPriority > candidateDutyPriority)
            {
                candidateDutyPriority = dutyPriority;
                candidateCount = 0;
            }
            if (canUseAoe && dutyPriority == candidateDutyPriority)
            {
                if (candidateCount < _candidates.Length)
                    _candidates[candidateCount++] = new(entity, score);
                else
                    canUseAoe = false;
            }
            if (bestIndex >= 0 && !Beats(id, dutyPriority, score, entities[bestIndex].ObjectId, bestDutyPriority, bestScore, current))
                continue;
            bestIndex = i;
            bestDutyPriority = dutyPriority;
            bestScore = score;
        }

        if (canUseAoe && candidateCount > 1 && enemyCount > 1)
        {
            var context = new AoeTargetingContext(_candidates.AsMemory(0, candidateCount), _enemies.AsMemory(0, enemyCount),
                _excluded.AsMemory(0, excludedCount), frame.CurrentTarget.ObjectId);
            var decision = aoe!.SelectAoeTarget(frame, context, epoch);
            if (decision.IsValid)
                for (var i = 0; i < candidateCount; i++)
                    if (_candidates[i].Entity.ObjectId == decision.ObjectId)
                    {
                        aoeDecision = decision;
                        break;
                    }
        }
        // 硬目标继续按用户和副本的优先级排序；AoE建议只供对应技能指定目标。
        return !keepCurrent && bestIndex >= 0 && entities[bestIndex].ObjectId != current ? entities[bestIndex] : null;
    }

    public static bool CanScoreAoe(in CombatFrame frame) =>
        frame.Encounter is { InCombat: true, DutyState: DutyState.InProgress } && frame.Player.IsCasting != true;

    public bool IsAllowedByDuty(in CombatFrame frame, ulong objectId) =>
        !_dutyRules.TryGetValue(frame.Header.TerritoryId, out var rules)
        || (TargetSelection.TryFindEntity(frame, objectId, out var entity)
            && TryGetDutyPriority(rules, frame, entity, out _));

    private static bool IsMechanicTarget(IDutyTargetRule[]? rules, in CombatFrame frame, in EntitySnapshot entity)
    {
        if (rules is not null)
            foreach (var rule in rules)
                if (rule.IsMechanicTarget(frame, entity))
                    return true;
        return false;
    }

    private static bool TryGetDutyPriority(IDutyTargetRule[]? rules, in CombatFrame frame, in EntitySnapshot entity, out long priority)
    {
        priority = 0;
        if (rules is not null)
            foreach (var rule in rules)
            {
                if (rule.GetPriority(frame, entity) is not { } value)
                    return false;
                priority += value;
            }
        return true;
    }

    private static double Score(TargetSelectorPriority priority, in EntitySnapshot entity, float distance) => priority switch
    {
        TargetSelectorPriority.HighestMaxHp => entity.MaxHp is > 0 and { } maximum ? maximum : double.NegativeInfinity,
        TargetSelectorPriority.LowestMaxHp => entity.MaxHp is > 0 and { } maximum ? -(double)maximum : double.NegativeInfinity,
        TargetSelectorPriority.HighestCurrentHp => entity.CurrentHp is { } current ? current : double.NegativeInfinity,
        TargetSelectorPriority.LowestCurrentHp => entity.CurrentHp is { } current ? -(double)current : double.NegativeInfinity,
        _ => -distance
    };

    private static bool Beats(ulong id, long dutyPriority, double score, ulong bestId, long bestDutyPriority, double bestScore, ulong current)
    {
        if (dutyPriority != bestDutyPriority)
            return dutyPriority > bestDutyPriority;
        if (score != bestScore)
            return score > bestScore;
        if (id == current || bestId == current)
            return id == current;
        return id < bestId;
    }
}
