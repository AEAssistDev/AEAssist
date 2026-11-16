using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;

namespace AEAssist4.TargetSelector;

// 在已有帧快照上做线性匹配和选优，工作表复用且只在框架线程使用。
internal sealed class EnemyTargetRanker(IEnumerable<IDutyTargetRule> dutyRules)
{
    private readonly Dictionary<uint, IDutyTargetRule[]> _dutyRules = dutyRules
        .GroupBy(rule => rule.TerritoryId)
        .ToDictionary(group => group.Key, group => group.ToArray());

    // 与生产帧分区容量一致：不会为了给敌人补齐血量而逐个线扫实体快照。
    private readonly HashSet<ulong> _listed = new(64);
    private readonly HashSet<ulong> _blocked = new(16);

    public EntitySnapshot? Pick(in CombatFrame frame, TargetSelectorSettings settings, bool preserveCurrent)
    {
        var inCombat = (frame.Encounter.InCombat ?? frame.Player.InCombat) == true;
        var enemyList = frame.EnemyList;
        var restrictToList = enemyList.IsAvailable && (inCombat || !enemyList.Entries.IsEmpty);
        if (restrictToList && enemyList.Entries.IsEmpty)
            return null;

        _listed.Clear();
        if (restrictToList)
            foreach (ref readonly var entry in enemyList.Entries.Span)
                _listed.Add(entry.ObjectId);

        _blocked.Clear();
        foreach (ref readonly var entry in frame.BlockedTargets.Span)
            if (entry.ExpiresAtMs > frame.Header.SampledAtMs)
                _blocked.Add(entry.ObjectId);

        _dutyRules.TryGetValue(frame.Header.TerritoryId, out var rules);
        var entities = frame.Entities.Span;
        var current = frame.CurrentTarget.ObjectId ?? 0;
        var bestIndex = -1;
        long bestDutyPriority = 0;
        double bestScore = 0;
        var priority = settings.Priority;
        var range = settings.RangeYalms;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            var id = entity.ObjectId;
            if (id == 0)
                continue;

            var hostile = entity.Category == CombatEntityCategory.Hostile && entity.IsHostile == true && id != frame.Player.ObjectId;
            var alive = entity.IsDead == false && entity.CurrentHp != 0 && entity.IsTargetable == true;
            // 保留玩家选中的队友、友方或交互物；手动切换宽限期内也保留有效敌对目标。
            if (id == current && (!hostile || (preserveCurrent && alive)))
                return null;

            if (!hostile || !alive || _blocked.Contains(id))
                continue;
            if (settings.ExcludeTrainingDummies && entity.IsDummy == true)
                continue;
            if (restrictToList ? !_listed.Contains(id) : inCombat && entity.InCombat != true)
                continue;
            if (FrameQuery.HitboxDistanceYalms(frame.Player, entity) is not { } distance
                || !float.IsFinite(distance) || distance > range)
                continue;

            if (!TryGetDutyPriority(rules, frame, entity, out var dutyPriority))
                continue;

            var score = Score(priority, entity, distance);
            if (bestIndex >= 0 && !Beats(id, dutyPriority, score, entities[bestIndex].ObjectId, bestDutyPriority, bestScore, current))
                continue;
            bestIndex = i;
            bestDutyPriority = dutyPriority;
            bestScore = score;
        }

        return bestIndex >= 0 && entities[bestIndex].ObjectId != current ? entities[bestIndex] : null;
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
