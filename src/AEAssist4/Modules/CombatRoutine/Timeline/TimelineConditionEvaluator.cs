using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using Contracts = AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 时间轴条件求值的静态工具：先校验结构（节点数 / 深度上限），再在三值逻辑上求值。
/// 纯函数、无分配、只读传入的 <see cref="CombatFrame"/> 与阶段状态——不实时查询任何其他来源。
/// </summary>
public static class TimelineConditionEvaluator
{
    /// <summary>条件树允许的最大节点数。</summary>
    public const int MaxNodes = 64;
    /// <summary>条件树允许的最大嵌套深度。</summary>
    public const int MaxDepth = 8;

    /// <summary>校验条件树的结构与规模；返回 false 表示整条条件非法。</summary>
    public static bool Validate(TimelineCondition? condition, int maxNodes = MaxNodes, int maxDepth = MaxDepth)
    {
        var nodes = 0;
        return Visit(condition, 1, ref nodes, maxNodes, maxDepth);
    }

    private static bool Visit(TimelineCondition? condition, int depth, ref int nodes, int maxNodes, int maxDepth)
    {
        if (condition is null || depth > maxDepth || ++nodes > maxNodes) return false;
        switch (condition)
        {
            case TimelineConstantCondition value: return Enum.IsDefined(value.Value);
            case TimelineNotCondition value: return Visit(value.Operand, depth + 1, ref nodes, maxNodes, maxDepth);
            case TimelineAllCondition value: return VisitChildren(value.Operands, depth, ref nodes, maxNodes, maxDepth);
            case TimelineAnyCondition value: return VisitChildren(value.Operands, depth, ref nodes, maxNodes, maxDepth);
            case TimelineCompareCondition value: return Enum.IsDefined(value.Fact) && Enum.IsDefined(value.Operator);
            case TimelineEventCondition value: return Enum.IsDefined((CombatEventKind)value.EventKind);
            case TimelineActionCondition value: return !string.IsNullOrWhiteSpace(value.ActionKey.Value) && Enum.IsDefined(value.Fact) && Enum.IsDefined(value.Operator);
            case TimelineJobGaugeCondition value: return !string.IsNullOrWhiteSpace(value.Field) && Enum.IsDefined(value.Operator);
            case TimelineSourceStatusCondition value:
                return value.StatusId != 0
                    && value.MinimumRemainingMs is null or >= 0
                    && Enum.IsDefined(value.TargetScope)
                    && (value.TargetScope != TimelineStatusTargetScope.ExplicitObjectId || value.TargetObjectId != 0 || value.TargetDataId is > 0);
            case TimelineEncounterCondition value: return Enum.IsDefined(value.Fact) && Enum.IsDefined(value.Operator);
            case TimelineTargetCondition value: return Enum.IsDefined(value.Fact) && Enum.IsDefined(value.Operator);
            case TimelineVariableCondition value: return !string.IsNullOrWhiteSpace(value.Name) && Enum.IsDefined(value.Operator) && Enum.IsDefined(value.Value.Kind);
            case TimelineFactCondition value: return !string.IsNullOrWhiteSpace(value.Name) && Enum.IsDefined(value.Operator) && Enum.IsDefined(value.Value.Kind);
            case TimelinePhaseCondition value:
                return Enum.IsDefined(value.Fact)
                    && Enum.IsDefined(value.Operator)
                    && (value.Fact != TimelinePhaseFact.PhaseId
                        || (!string.IsNullOrWhiteSpace(value.PhaseId) && value.Operator is TimelineCompareOperator.Equal or TimelineCompareOperator.NotEqual));
            case TimelineEntityCondition value:
                return Enum.IsDefined(value.Fact)
                    && Enum.IsDefined(value.Operator)
                    && (value.DataId is > 0 || value.BnpcNameId is > 0 || value.BossOnly);
            case TimelineScriptCondition value:
                return !string.IsNullOrWhiteSpace(value.Entry);
            default: return false;
        }
    }

    // 子条件一律用数组下标遍历：IReadOnlyList<T> 的 foreach 会走接口枚举器而装箱，破坏稳态零分配。
    private static bool VisitChildren(TimelineCondition[] children, int depth, ref int nodes, int maxNodes, int maxDepth)
    {
        if (children.Length == 0) return false;
        for (var index = 0; index < children.Length; index++)
            if (!Visit(children[index], depth + 1, ref nodes, maxNodes, maxDepth)) return false;
        return true;
    }

    /// <summary>
    /// 求值一条条件。返回三值真值：缺数据是 <see cref="TimelineTruth.Unknown"/>，不是 False。
    /// <paramref name="variables"/> 是本场 run 的时间轴变量表；传 null 表示这一帧没有变量。
    /// </summary>
    public static TimelineTruth Evaluate(
        TimelineCondition condition,
        in CombatFrame frame,
        IReadOnlyDictionary<string, TimelineValue>? variables = null,
        ITimelineFactSource? facts = null,
        TimelinePhaseState phaseState = default,
        TimelineScriptHost? scriptHost = null)
    {
        switch (condition)
        {
            case TimelineConstantCondition value: return value.Value;
            case TimelineNotCondition value: return Not(Evaluate(value.Operand, in frame, variables, facts, phaseState, scriptHost));
            case TimelineAllCondition value: return All(value.Operands, in frame, variables, facts, phaseState, scriptHost);
            case TimelineAnyCondition value: return Any(value.Operands, in frame, variables, facts, phaseState, scriptHost);
            case TimelineCompareCondition value:
                return ReadFact(value.Fact, in frame) is { } fact ? Compare(fact, value.Operator, value.Value) : TimelineTruth.Unknown;
            case TimelineEventCondition value: return MatchEvent(value, in frame);
            case TimelineActionCondition value: return ActionFact(value, in frame);
            case TimelineJobGaugeCondition value: return JobGaugeFact(value.Field, value.Operator, value.Value, in frame);
            case TimelineSourceStatusCondition value: return StatusFact(value, in frame);
            case TimelineEncounterCondition value: return EncounterFact(value, in frame);
            case TimelineTargetCondition value: return TargetFact(value, in frame);
            case TimelineVariableCondition value: return VariableFact(value, variables);
            case TimelineFactCondition value: return DeclaredFact(value, facts);
            case TimelinePhaseCondition value: return PhaseFact(value, phaseState);
            case TimelineEntityCondition value: return EntityFact(value, in frame);
            case TimelineScriptCondition value: return scriptHost is not null ? scriptHost.EvaluateCondition(value.Entry, in frame) : TimelineTruth.Unknown;
            default: return TimelineTruth.Unknown;
        }
    }

    private static TimelineTruth PhaseFact(TimelinePhaseCondition condition, TimelinePhaseState phaseState)
    {
        if (string.IsNullOrEmpty(phaseState.PhaseId))
            return TimelineTruth.Unknown;

        if (condition.Fact == TimelinePhaseFact.PhaseId)
        {
            if (condition.PhaseId is null)
                return TimelineTruth.Unknown;
            var equals = string.Equals(phaseState.PhaseId, condition.PhaseId, StringComparison.Ordinal);
            return condition.Operator switch
            {
                TimelineCompareOperator.Equal => equals ? TimelineTruth.True : TimelineTruth.False,
                TimelineCompareOperator.NotEqual => !equals ? TimelineTruth.True : TimelineTruth.False,
                _ => TimelineTruth.Unknown,
            };
        }

        if (condition.Fact == TimelinePhaseFact.PhaseElapsedMs)
            return Compare(phaseState.PhaseElapsedMs, condition.Operator, condition.Value);

        return TimelineTruth.Unknown;
    }

    private static TimelineTruth EntityFact(TimelineEntityCondition condition, in CombatFrame frame)
    {
        var entities = frame.Entities.Span;
        if (condition.Fact == TimelineEntityFact.AnyTargetable)
        {
            var matched = false;
            var unknown = false;
            foreach (ref readonly var entity in entities)
            {
                if (!MatchesEntitySelector(in entity, condition))
                    continue;
                matched = true;
                if (entity.IsTargetable == true)
                    return Compare(1, condition.Operator, condition.Value);
                unknown |= entity.IsTargetable is null;
            }
            return matched && !unknown ? Compare(0, condition.Operator, condition.Value) : TimelineTruth.Unknown;
        }
        if (condition.Fact == TimelineEntityFact.Count)
        {
            var count = 0L;
            for (var index = 0; index < entities.Length; index++)
            {
                if (MatchesEntitySelector(in entities[index], condition))
                    count++;
            }
            return Compare(count, condition.Operator, condition.Value);
        }

        if (condition.Fact == TimelineEntityFact.Exists)
        {
            var exists = false;
            for (var index = 0; index < entities.Length; index++)
            {
                if (MatchesEntitySelector(in entities[index], condition))
                {
                    exists = true;
                    break;
                }
            }
            return Compare(exists ? 1L : 0L, condition.Operator, condition.Value);
        }

        for (var index = 0; index < entities.Length; index++)
        {
            ref readonly var entity = ref entities[index];
            if (!MatchesEntitySelector(in entity, condition))
                continue;

            long? value = condition.Fact switch
            {
                TimelineEntityFact.HpPercent => entity.CurrentHp is { } cur && entity.MaxHp is > 0 and { } max
                    ? (long)((cur * 100L) / max)
                    : null,
                TimelineEntityFact.HpPermille => entity.CurrentHp is { } cur && entity.MaxHp is > 0 and { } max
                    ? (long)((cur * 1000L) / max)
                    : null,
                TimelineEntityFact.IsTargetable => entity.IsTargetable is { } targetable ? targetable ? 1L : 0L : null,
                TimelineEntityFact.IsCasting => entity.IsCasting is { } casting ? casting ? 1L : 0L : null,
                TimelineEntityFact.CastActionId => entity.CastActionId is { } castId ? (long)castId : null,
                TimelineEntityFact.CastRemainingMs => entity.CastRemainingMs,
                _ => null,
            };

            return value is { } number ? Compare(number, condition.Operator, condition.Value) : TimelineTruth.Unknown;
        }

        // 未找到匹配实体时，属性读取属于缺失数据，返回 Unknown。
        return TimelineTruth.Unknown;
    }

    private static bool MatchesEntitySelector(in EntitySnapshot entity, TimelineEntityCondition condition)
    {
        if (condition.DataId is { } dataId && entity.DataId != dataId)
            return false;
        if (condition.BnpcNameId is { } bnpcNameId && entity.BattleNpcNameId != bnpcNameId)
            return false;
        if (condition.BossOnly && entity.IsBoss != true)
            return false;
        return true;
    }

    // 变量没声明过（或这一帧没有变量表）是 Unknown，不是 False——"读不到"和"确实是假"必须分得开。
    private static TimelineTruth VariableFact(TimelineVariableCondition condition, IReadOnlyDictionary<string, TimelineValue>? variables)
    {
        if (variables is null || !variables.TryGetValue(condition.Name, out var current))
            return TimelineTruth.Unknown;
        return CompareValues(current, condition.Operator, condition.Value);
    }

    // ACR 事实同理：这一帧没写过就是 Unknown，不能当成假。
    private static TimelineTruth DeclaredFact(TimelineFactCondition condition, ITimelineFactSource? facts)
    {
        if (facts is null || !facts.TryGetFact(condition.Name, out var current))
            return TimelineTruth.Unknown;
        return CompareValues(current, condition.Operator, condition.Value);
    }

    // 两侧种类不同就判 Unknown：拿一个 Bool 去跟 Int64 比没有意义，不该悄悄算出一个真假。
    private static TimelineTruth CompareValues(TimelineValue left, TimelineCompareOperator op, TimelineValue right)
    {
        if (left.TryAsInt64(out var leftInteger) && right.TryAsInt64(out var rightInteger))
            return Compare(leftInteger, op, rightInteger);

        if (left.Kind == TimelineValueKind.FiniteDouble && right.Kind == TimelineValueKind.FiniteDouble)
            return CompareDouble(left.FiniteDouble, op, right.FiniteDouble);

        if (left.Kind == TimelineValueKind.Utf8String && right.Kind == TimelineValueKind.Utf8String)
        {
            var order = string.CompareOrdinal(left.Utf8String, right.Utf8String);
            return Compare(order, op, 0);
        }

        return TimelineTruth.Unknown;
    }

    private static TimelineTruth CompareDouble(double left, TimelineCompareOperator op, double right)
    {
        bool? result = op switch
        {
            TimelineCompareOperator.Equal => left == right,
            TimelineCompareOperator.NotEqual => left != right,
            TimelineCompareOperator.Less => left < right,
            TimelineCompareOperator.LessOrEqual => left <= right,
            TimelineCompareOperator.Greater => left > right,
            TimelineCompareOperator.GreaterOrEqual => left >= right,
            // 枚举里没有的运算符是 Unknown，不是 False：将来加一个成员而忘了补这里时，
            // 条件该变成惰性，而不是悄悄给一个真假。
            _ => null
        };
        if (result is not { } comparison) return TimelineTruth.Unknown;
        return comparison ? TimelineTruth.True : TimelineTruth.False;
    }

    private static TimelineTruth MatchEvent(TimelineEventCondition match, in CombatFrame frame)
    {
        var events = frame.Events.Events.Span;
        for (var index = 0; index < events.Length; index++)
        {
            ref readonly var item = ref events[index];
            // Contracts 事件用 ErrorCode 表达拒绝；无错误码 = 正常效果事件。
            var rejected = item.ErrorCode != ErrorCode.None;
            if ((byte)item.Kind == match.EventKind
                && (match.DataId is null || item.ActionId == match.DataId)
                && (match.ObjectId is null || item.ActorObjectId == match.ObjectId)
                && (match.TargetObjectId is null || item.TargetObjectId == match.TargetObjectId)
                && (match.Rejected is null || rejected == match.Rejected))
            {
                if (match.ActorDataId is { } actorDataId)
                {
                    if (!Contracts.FrameQuery.TryFindEntity(frame, item.ActorObjectId, out var actor)
                        || actor.DataId != actorDataId)
                        continue;
                }

                return TimelineTruth.True;
            }
        }
        // 事件批不完整时"没找到"不等于"没发生"。
        return frame.Events.Loss.Kind == EventLossKind.Complete ? TimelineTruth.False : TimelineTruth.Unknown;
    }

    private static long? ReadFact(TimelineFactKind fact, in CombatFrame frame)
    {
        switch (fact)
        {
            case TimelineFactKind.SampledAtMs: return frame.Header.SampledAtMs;
            case TimelineFactKind.TerritoryId: return frame.Header.TerritoryId;
            case TimelineFactKind.RuntimeSessionId: return (long)frame.Header.RuntimeSessionId;
            case TimelineFactKind.PlayerCurrentHp: return frame.Player.CurrentHp;
            case TimelineFactKind.PlayerMaxHp: return frame.Player.MaxHp;
            default: return null;
        }
    }

    private static TimelineTruth Compare(long left, TimelineCompareOperator op, long right)
    {
        bool? result = op switch
        {
            TimelineCompareOperator.Equal => left == right,
            TimelineCompareOperator.NotEqual => left != right,
            TimelineCompareOperator.Less => left < right,
            TimelineCompareOperator.LessOrEqual => left <= right,
            TimelineCompareOperator.Greater => left > right,
            TimelineCompareOperator.GreaterOrEqual => left >= right,
            // 同上：没有的运算符判 Unknown。
            _ => null
        };
        if (result is not { } comparison) return TimelineTruth.Unknown;
        return comparison ? TimelineTruth.True : TimelineTruth.False;
    }

    private static TimelineTruth ActionFact(TimelineActionCondition condition, in CombatFrame frame)
    {
        // 动作表里根本没这个键 = 确实不可用（False）；有键但字段读不到才是 Unknown。
        if (Contracts.FrameQuery.Action(frame, condition.ActionKey) is not { } state)
            return TimelineTruth.False;
        long? value = condition.Fact switch
        {
            TimelineActionFact.Available => state.Availability == Availability.Available ? 1 : 0,
            TimelineActionFact.Unlocked => state.IsUnlocked is { } unlocked ? unlocked ? 1 : 0 : null,
            TimelineActionFact.Usable => state.IsUsable is { } usable ? usable ? 1 : 0 : null,
            TimelineActionFact.CooldownRemainingMs => state.CooldownRemainingMs,
            TimelineActionFact.Charges => state.CurrentCharges,
            TimelineActionFact.ResolvedId => state.ResolvedId,
            _ => null
        };
        return value is { } number ? Compare(number, condition.Operator, condition.Value) : TimelineTruth.Unknown;
    }

    // 量谱字段的解释权在职业定义：字段名是定义与量谱世界之间的契约，宿主只负责把载荷和字段名递过去。
    // 无定义 / 无字段 / 载荷缺失一律 Unknown——"读不到"与"确实是假"必须分得开。
    private static TimelineTruth JobGaugeFact(string? field, TimelineCompareOperator op, long target, in CombatFrame frame)
    {
        if (string.IsNullOrWhiteSpace(field) || frame.JobGauge is not { } payload)
            return TimelineTruth.Unknown;
        var definition = JobCatalog.ForGauge(payload.Kind);
        if (definition is null || !definition.Client.TryReadTimelineField(payload, field, out var value))
            return TimelineTruth.Unknown;
        return Compare(value, op, target);
    }

    private static TimelineTruth StatusFact(TimelineSourceStatusCondition condition, in CombatFrame frame)
    {
        switch (condition.TargetScope)
        {
            case TimelineStatusTargetScope.Player:
                return HasMatchingStatusOnObject(in frame, frame.Player.ObjectId, condition)
                    ? TimelineTruth.True
                    : TimelineTruth.False;

            case TimelineStatusTargetScope.CurrentTarget:
                if (frame.CurrentTarget.ObjectId is not { } currentTargetId)
                    return TimelineTruth.Unknown;
                return HasMatchingStatusOnObject(in frame, currentTargetId, condition)
                    ? TimelineTruth.True
                    : TimelineTruth.False;

            case TimelineStatusTargetScope.Boss:
            {
                var entities = frame.Entities.Span;
                var foundBoss = false;
                for (var index = 0; index < entities.Length; index++)
                {
                    ref readonly var entity = ref entities[index];
                    if (entity.IsBoss != true)
                        continue;
                    if (condition.TargetDataId is { } bossDataId && entity.DataId != bossDataId)
                        continue;
                    foundBoss = true;
                    if (HasMatchingStatusOnObject(in frame, entity.ObjectId, condition))
                        return TimelineTruth.True;
                }
                return foundBoss ? TimelineTruth.False : TimelineTruth.Unknown;
            }

            case TimelineStatusTargetScope.AnyParty:
            {
                if (HasMatchingStatusOnObject(in frame, frame.Player.ObjectId, condition))
                    return TimelineTruth.True;
                var party = frame.Party.Span;
                for (var index = 0; index < party.Length; index++)
                {
                    if (HasMatchingStatusOnObject(in frame, party[index].ObjectId, condition))
                        return TimelineTruth.True;
                }
                return TimelineTruth.False;
            }

            case TimelineStatusTargetScope.ExplicitObjectId:
            default:
                if (condition.TargetDataId is { } dataId)
                {
                    var entities = frame.Entities.Span;
                    var foundEntity = false;
                    for (var index = 0; index < entities.Length; index++)
                    {
                        ref readonly var entity = ref entities[index];
                        if (entity.DataId != dataId)
                            continue;
                        foundEntity = true;
                        if (HasMatchingStatusOnObject(in frame, entity.ObjectId, condition))
                            return TimelineTruth.True;
                    }
                    return foundEntity ? TimelineTruth.False : TimelineTruth.Unknown;
                }

                return HasMatchingStatusOnObject(in frame, condition.TargetObjectId, condition)
                    ? TimelineTruth.True
                    : TimelineTruth.False;
        }
    }

    private static bool HasMatchingStatusOnObject(
        in CombatFrame frame,
        ulong targetObjectId,
        TimelineSourceStatusCondition condition)
    {
        // 条件可能还带施加者/剩余时长过滤，所以不能只看同键链的首条——同键的每一条都要过一遍。
        var statuses = frame.Statuses.Span;
        var head = frame.StatusIndex.First(statuses, targetObjectId, condition.StatusId);
        if (head < 0)
        {
            // 索引存在但没命中就是这个键确实不在；只有索引为空（手工构造的帧）才退回整表扫描。
            if (!frame.StatusIndex.IsEmpty)
                return false;
            for (var index = 0; index < statuses.Length; index++)
                if (StatusMatches(in statuses[index], targetObjectId, condition))
                    return true;
            return false;
        }
        for (var current = head; current >= 0; current = frame.StatusIndex.Next(current))
        {
            if ((uint)current >= (uint)statuses.Length)
                break;
            if (StatusMatches(in statuses[current], targetObjectId, condition))
                return true;
        }
        return false;
    }

    private static bool StatusMatches(
        in StatusSnapshot status,
        ulong targetObjectId,
        TimelineSourceStatusCondition condition) =>
        status.StatusId == condition.StatusId
        && status.TargetObjectId == targetObjectId
        && (condition.SourceObjectId is null || status.SourceObjectId == condition.SourceObjectId)
        && (condition.MinimumRemainingMs is null || status.RemainingMs >= condition.MinimumRemainingMs);

    private static TimelineTruth EncounterFact(TimelineEncounterCondition condition, in CombatFrame frame)
    {
        var encounter = frame.Encounter;
        long? value = condition.Fact switch
        {
            TimelineEncounterFact.InCombat => encounter.InCombat is { } inCombat ? inCombat ? 1 : 0 : null,
            TimelineEncounterFact.CombatElapsedMs => encounter.CombatElapsedMs,
            TimelineEncounterFact.CountdownRemainingMs => encounter.CountdownRemainingMs,
            TimelineEncounterFact.TerritoryId => encounter.TerritoryId,
            TimelineEncounterFact.ContentId => encounter.ContentId,
            TimelineEncounterFact.IsPvp => encounter.IsPvp is { } pvp ? pvp ? 1 : 0 : null,
            TimelineEncounterFact.IsHighEndDuty => encounter.IsHighEndDuty is { } highEnd ? highEnd ? 1 : 0 : null,
            TimelineEncounterFact.IsLevelSynced => encounter.IsLevelSynced is { } synced ? synced ? 1 : 0 : null,
            _ => null
        };
        return value is { } number ? Compare(number, condition.Operator, condition.Value) : TimelineTruth.Unknown;
    }

    // 已发布帧中集合为空即确实为空（见 CombatFrame）；来源未报告分区时 CombatFramePublisher.TryPublishCore 会整帧跳过，
    // 因此空集合在此按 0 求值，避免"无敌人"等 wait 条件永远卡在 Unknown。
    private static TimelineTruth TargetFact(TimelineTargetCondition condition, in CombatFrame frame)
    {
        long? value = null;
        if (condition.Fact == TimelineTargetFact.CurrentTargetExists)
        {
            value = frame.CurrentTarget.ObjectId is not null ? 1 : 0;
        }
        else if (condition.Fact == TimelineTargetFact.PartyCount)
        {
            value = frame.Party.Length;
        }
        else if (condition.Fact is TimelineTargetFact.EntityExists or TimelineTargetFact.HostileCount)
        {
            var count = 0L;
            var entities = frame.Entities.Span;
            for (var index = 0; index < entities.Length; index++)
            {
                if (condition.Fact == TimelineTargetFact.EntityExists && entities[index].ObjectId == condition.ObjectId)
                {
                    count = 1;
                    break;
                }
                if (condition.Fact == TimelineTargetFact.HostileCount && entities[index].IsHostile == true)
                    count++;
            }
            value = count;
        }
        return value is { } number ? Compare(number, condition.Operator, condition.Value) : TimelineTruth.Unknown;
    }

    private static TimelineTruth Not(TimelineTruth value)
    {
        return value switch
        {
            TimelineTruth.True => TimelineTruth.False,
            TimelineTruth.False => TimelineTruth.True,
            _ => TimelineTruth.Unknown
        };
    }

    // 与 / 或在 Unknown 上不成立但会传染：任一子条件 Unknown 且没有决定性结果时，整体是 Unknown。
    private static TimelineTruth All(
        TimelineCondition[] values,
        in CombatFrame frame,
        IReadOnlyDictionary<string, TimelineValue>? variables,
        ITimelineFactSource? facts,
        TimelinePhaseState phaseState,
        TimelineScriptHost? scriptHost)
    {
        var unknown = false;
        for (var index = 0; index < values.Length; index++)
        {
            var result = Evaluate(values[index], in frame, variables, facts, phaseState, scriptHost);
            if (result == TimelineTruth.False) return result;
            unknown |= result == TimelineTruth.Unknown;
        }
        return unknown ? TimelineTruth.Unknown : TimelineTruth.True;
    }

    private static TimelineTruth Any(
        TimelineCondition[] values,
        in CombatFrame frame,
        IReadOnlyDictionary<string, TimelineValue>? variables,
        ITimelineFactSource? facts,
        TimelinePhaseState phaseState,
        TimelineScriptHost? scriptHost)
    {
        var unknown = false;
        for (var index = 0; index < values.Length; index++)
        {
            var result = Evaluate(values[index], in frame, variables, facts, phaseState, scriptHost);
            if (result == TimelineTruth.True) return result;
            unknown |= result == TimelineTruth.Unknown;
        }
        return unknown ? TimelineTruth.Unknown : TimelineTruth.False;
    }
}
