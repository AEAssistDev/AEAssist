using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 帧内 keyed 查询扩展，消除每个 ACR 作者手写的 O(n) 扫描。已发布的帧保证采样连贯，
/// 因此这里只需要处理"集合为空/字段可空/动作条目不可用"三种未知，不需要分区可用性检查。
/// 所有方法只读当前帧，不保留 span/frame 引用。
///
/// 帧参数一律是 <c>in TFrame</c> 泛型（<c>where TFrame : ICombatFrame</c>）而不是直接收
/// <see cref="ICombatFrame"/>：宿主内部手里握着的是具体的 <see cref="CombatFrame"/> 结构体，
/// 直接转接口会按值装箱一整个帧（连同借用集合与快照），而这条路径每帧要问几十次。
/// 泛型走约束调用不装箱，作者侧传接口变量也照常工作，调用点一个字都不用改。
/// </summary>
public static class FrameQuery
{
    /// <summary>玩家当前选中的实体是否已进入战斗；目标缺失或战斗状态未知时返回 false。</summary>
    public static bool IsCurrentTargetInCombat<TFrame>(in TFrame frame) where TFrame : ICombatFrame
        => TryCurrentEntity(frame, out var target) && target.InCombat == true;

    /// <summary>按 catalog key 查找动作状态。未命中返回 null（调用方视为 not-ready）。</summary>
    public static ActionStateSnapshot? Action<TFrame>(in TFrame frame, ActionCatalogKey key) where TFrame : ICombatFrame
    {
        var states = frame.ActionStates.Span;
        var slot = frame.ActionIndex.IndexOf(states, key);
        if (slot >= 0)
            return states[slot];
        // 索引为空（手工构造的帧）才回退线扫；索引存在但没命中，就是真的没有这一条。
        if (!frame.ActionIndex.IsEmpty)
            return null;
        foreach (ref readonly var state in states)
            if (state.ActionKey == key) return state;
        return null;
    }

    /// <summary>按目标 ObjectId + statusId 查找状态快照。未命中返回 null。同键有多条时取槽位最小的那条。</summary>
    public static StatusSnapshot? Status<TFrame>(in TFrame frame, ulong targetObjectId, uint statusId) where TFrame : ICombatFrame
    {
        var statuses = frame.Statuses.Span;
        var slot = frame.StatusIndex.First(statuses, targetObjectId, statusId);
        if (slot >= 0)
            return statuses[slot];
        if (!frame.StatusIndex.IsEmpty)
            return null;
        foreach (ref readonly var status in statuses)
            if (status.TargetObjectId == targetObjectId && status.StatusId == statusId) return status;
        return null;
    }

    /// <summary>动作是否就绪：条目可用 + 解锁 + 可用 + 有 resolved id。</summary>
    public static bool ActionReady<TFrame>(in TFrame frame, ActionCatalogKey key) where TFrame : ICombatFrame
    {
        return Action(frame, key) is { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: not null };
    }

    /// <summary>为显式友方目标检查动作与复唱。动作对该目标的实际可用性由宿主在提交时检查。</summary>
    public static bool ActionReadyForExplicitTarget<TFrame>(in TFrame frame, ActionCatalogKey key) where TFrame : ICombatFrame
        => Action(frame, key) is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: > 0 } action
            && (action.IsUsable == true || action.IsOffCooldown == true && action.IsResourceSufficient != false);

    /// <summary>动作即将就绪：条目可用 + 解锁 + 冷却剩余 ≤ withinMs。</summary>
    public static bool ActionReadySoon<TFrame>(in TFrame frame, ActionCatalogKey key, long withinMs) where TFrame : ICombatFrame
    {
        return Action(frame, key) is { } state
            && state.Availability == Availability.Available
            && state.IsUnlocked == true
            && state.CooldownRemainingMs is { } remaining
            && remaining >= 0
            && remaining <= withinMs;
    }

    /// <summary>玩家自身是否有由自己施加的状态。</summary>
    public static bool HasOwnedStatus<TFrame>(in TFrame frame, uint statusId) where TFrame : ICombatFrame
    {
        return OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) is not null;
    }

    /// <summary>目标身上由玩家施加的状态剩余时间（ms）；未命中返回 null。零分配。</summary>
    public static long? OwnedStatusRemaining<TFrame>(in TFrame frame, ulong targetObjectId, uint statusId) where TFrame : ICombatFrame
        => OwnedStatusRemainingCore(frame, targetObjectId, statusId);

    /// <summary>两个状态 id 的重载（如双 DoT 一族的新旧 id）：按传入顺序取第一个命中的。零分配，热路径用这个。</summary>
    public static long? OwnedStatusRemaining<TFrame>(in TFrame frame, ulong targetObjectId, uint firstStatusId, uint secondStatusId) where TFrame : ICombatFrame
        => OwnedStatusRemainingCore(frame, targetObjectId, firstStatusId)
           ?? OwnedStatusRemainingCore(frame, targetObjectId, secondStatusId);

    /// <summary>任意个状态 id。params 每次调用都要分配一个数组，只在非热路径上用；热路径用上面两个重载。</summary>
    public static long? OwnedStatusRemaining<TFrame>(in TFrame frame, ulong targetObjectId, params uint[] statusIds) where TFrame : ICombatFrame
    {
        ArgumentNullException.ThrowIfNull(statusIds);
        foreach (var id in statusIds)
        {
            if (OwnedStatusRemainingCore(frame, targetObjectId, id) is { } remaining)
                return remaining;
        }
        return null;
    }

    // 单个状态 id 的查询内核。施加者条件放进扫描里——先取首条再判施加者会漏掉玩家自己那条：
    // 同一个 (目标, 状态) 允许有多条（施加者不同），别人施加的那条可能排在前面。
    private static long? OwnedStatusRemainingCore<TFrame>(in TFrame frame, ulong targetObjectId, uint statusId) where TFrame : ICombatFrame
    {
        var player = frame.Player.ObjectId;
        var statuses = frame.Statuses.Span;
        var slot = frame.StatusIndex.First(statuses, targetObjectId, statusId);
        if (slot >= 0)
        {
            // 索引在：沿同键链往下找玩家自己那条。
            for (var current = slot; current >= 0; current = frame.StatusIndex.Next(current))
            {
                if ((uint)current >= (uint)statuses.Length)
                    break;
                ref readonly var candidate = ref statuses[current];
                if (candidate.SourceObjectId == player)
                    return candidate.RemainingMs;
            }
            return null;
        }
        if (!frame.StatusIndex.IsEmpty)
            return null;
        foreach (ref readonly var status in statuses)
        {
            if (status.TargetObjectId == targetObjectId && status.StatusId == statusId && status.SourceObjectId == player)
                return status.RemainingMs;
        }
        return null;
    }

    /// <summary>近期是否有该动作的提交/确认记录（避免短时重复）。Submitted 未确认视为活跃。</summary>
    public static bool RecentlyUsedAction<TFrame>(in TFrame frame, ActionCatalogKey key, long windowMs) where TFrame : ICombatFrame
    {
        var use = RecentActionUse.Find(frame.ExecutionHistory, key, frame.Header.SampledAtMs - windowMs);
        // 两种情况算"用过"：提交了还没被确认覆盖，或窗口内已经有了确认。
        // 括号是写给人看的——&& 本来就比 || 紧，加在这是为了让这个优先级别靠读者心算。
        return (use.Submitted is not null && (use.Confirmed is null || use.Confirmed.Value.Sequence < use.Submitted.Value.Sequence))
            || use.Confirmed is not null;
    }

    /// <summary>按 ObjectId 查找实体快照；有索引时 O(1)，手工帧无索引时回退线扫。</summary>
    public static bool TryFindEntity<TFrame>(in TFrame frame, ulong objectId, out EntitySnapshot entity) where TFrame : ICombatFrame
    {
        if (objectId == 0)
        {
            entity = default;
            return false;
        }

        var entities = frame.Entities.Span;
        var slot = frame.EntityIndex.IndexOf(entities, objectId);
        if (slot >= 0)
        {
            entity = entities[slot];
            return true;
        }
        if (!frame.EntityIndex.IsEmpty)
        {
            entity = default;
            return false;
        }
        foreach (ref readonly var candidate in entities)
        {
            if (candidate.ObjectId == objectId)
            {
                entity = candidate;
                return true;
            }
        }
        entity = default;
        return false;
    }

    /// <summary>当前目标是否存在且可攻击（targetable + hostile + alive）。</summary>
    public static bool HasAttackableTarget<TFrame>(in TFrame frame) where TFrame : ICombatFrame
        => TryCurrentEntity(frame, out var entity)
            && entity.IsTargetable == true && entity.IsHostile == true && entity.IsDead == false;

    /// <summary>按真实形状统计这一发会打到几个敌对实体：可攻击 + 敌对 + 存活，且实体 hitbox 与形状相交即算命中。
    /// 位置或 hitbox 读不到的实体不计入——判不了就不算命中，与帧里其余缺失语义一致。
    /// 形状的半径从形状自身原点算起，不含被判定方以外的 hitbox；作者常见的圆形近似（"目标周围多大范围"）
    /// 会把扇形/线形技能侧后方根本打不到的单位也算进来，判定收益时应当用形状。</summary>
    public static int CountHostileHits<TFrame, TShape>(in TFrame frame, TShape shape)
        where TFrame : ICombatFrame
        where TShape : struct, IAoeShape
    {
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsTargetable != true || entity.IsHostile != true || entity.IsDead != false) continue;
            if (shape.Contains(entity)) count++;
        }
        return count;
    }

    /// <summary>当前目标周围（半径 yalms 内）的敌对实体数量。</summary>
    public static int CountNearTarget<TFrame>(in TFrame frame, float radiusYalms) where TFrame : ICombatFrame
    {
        if (!TryCurrentEntity(frame, out var center)) return 0;
        if (center.PositionYalms is not { } position || center.HitboxRadiusYalms is not { } centerRadius) return 0;
        var count = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsTargetable != true || entity.IsHostile != true || entity.IsDead != false) continue;
            if (entity.PositionYalms is not { } other || entity.HitboxRadiusYalms is not { } radius) continue;
            var dx = position.X - other.X;
            var dz = position.Z - other.Z;
            var reach = radiusYalms + centerRadius + radius;
            if ((dx * dx) + (dz * dz) <= reach * reach) count++;
        }
        return count;
    }

    /// <summary>获取当前目标实体。未命中返回 false。</summary>
    public static bool TryCurrentEntity<TFrame>(in TFrame frame, out EntitySnapshot entity) where TFrame : ICombatFrame
        => TryFindEntity(frame, frame.CurrentTarget.ObjectId ?? 0, out entity);

    /// <summary>玩家当前读条剩余毫秒；没在读条返回 null。
    /// 对敌对目标则读 <see cref="EntitySnapshot.CastRemainingMs"/>——那是打断窗口的依据。</summary>
    public static long? PlayerCastRemainingMs<TFrame>(in TFrame frame) where TFrame : ICombatFrame => frame.Player.CastRemainingMs;

    /// <summary>指定实体当前读条剩余毫秒；没在读条或实体不存在返回 null。</summary>
    public static long? CastRemainingMs<TFrame>(in TFrame frame, ulong objectId) where TFrame : ICombatFrame
        => TryFindEntity(frame, objectId, out var entity) ? entity.CastRemainingMs : null;

    /// <summary>当前目标是不是训练假人。读不到（不是角色/未采样）返回 null。</summary>
    public static bool? CurrentTargetIsDummy<TFrame>(in TFrame frame) where TFrame : ICombatFrame
        => TryCurrentEntity(frame, out var entity) ? entity.IsDummy : null;

    /// <summary>动作冷却是否转好（含滑步窗口）。条目不可用或读不到返回 null。</summary>
    public static bool? ActionOffCooldown<TFrame>(in TFrame frame, ActionCatalogKey key) where TFrame : ICombatFrame
        => Action(frame, key) is { Availability: Availability.Available } state ? state.IsOffCooldown : null;

    /// <summary>动作资源是否够。条目不可用或读不到返回 null。</summary>
    public static bool? ActionResourceSufficient<TFrame>(in TFrame frame, ActionCatalogKey key) where TFrame : ICombatFrame
        => Action(frame, key) is { Availability: Availability.Available } state ? state.IsResourceSufficient : null;

    /// <summary>动作当前为什么不能用：冷却没好、资源不够、没解锁、或就是能用。
    /// 作者据此决定是等一拍还是换动作，而不是只知道"不能用"。</summary>
    public static ActionBlockReason ActionBlockedBy<TFrame>(in TFrame frame, ActionCatalogKey key) where TFrame : ICombatFrame
    {
        if (Action(frame, key) is not { Availability: Availability.Available } state)
            return ActionBlockReason.NotDeclared;
        if (state.IsUnlocked == false) return ActionBlockReason.Locked;
        if (state.IsOffCooldown == false) return ActionBlockReason.OnCooldown;
        if (state.IsResourceSufficient == false) return ActionBlockReason.InsufficientResource;
        return state.IsUsable == false ? ActionBlockReason.Other : ActionBlockReason.None;
    }

    // ───────────── 派生量：从帧里已有的字段算得出来，所以不占 ABI 字段，也不该让每个 ACR 各写一遍 ─────────────
    // 它们都是纯函数、不分配、不保留帧引用。放在契约里的理由是"同一个量不许有两种算法"——
    // 过去 Demo 里两处 HP 百分比一个是 int 截断乘法、一个是 float 除法，就是没有统一来源的后果。

    /// <summary>玩家血量百分比（0-100，向下取整）。最大值缺失或 &lt;= 0 时返回 null——不是 0，0 会被读成"濒死"。</summary>
    public static int? HpPercent(in PlayerSnapshot player) => Percent(player.CurrentHp, player.MaxHp);

    /// <summary>队友血量百分比（0-100，向下取整）。最大值缺失或 &lt;= 0 时返回 null。</summary>
    public static int? HpPercent(in PartyMemberSnapshot member) => Percent(member.CurrentHp, member.MaxHp);

    /// <summary>实体血量百分比（0-100，向下取整）。最大值缺失或 &lt;= 0 时返回 null。</summary>
    public static int? HpPercent(in EntitySnapshot entity) => Percent(entity.CurrentHp, entity.MaxHp);

    /// <summary>玩家魔力百分比（0-100，向下取整）。最大值缺失或 &lt;= 0 时返回 null。</summary>
    public static int? MpPercent(in PlayerSnapshot player) => Percent(player.CurrentMp, player.MaxMp);

    /// <summary>队友魔力百分比（0-100，向下取整）。最大值缺失或 &lt;= 0 时返回 null。</summary>
    public static int? MpPercent(in PartyMemberSnapshot member) => Percent(member.CurrentMp, member.MaxMp);

    /// <summary>实体魔力百分比（0-100，向下取整）。最大值缺失或 &lt;= 0 时返回 null。</summary>
    public static int? MpPercent(in EntitySnapshot entity) => Percent(entity.CurrentMp, entity.MaxMp);

    /// <summary>玩家到队友的 hitbox-aware 距离（雅尔姆，下限 0）；位置或 hitbox 读不到返回 null。</summary>
    public static float? HitboxDistanceYalms(in PlayerSnapshot player, in PartyMemberSnapshot member)
        => HitboxDistance(player.PositionYalms, player.HitboxRadiusYalms, member.PositionYalms, member.HitboxRadiusYalms);

    /// <summary>玩家到实体的 hitbox-aware 距离（雅尔姆，下限 0）；位置或 hitbox 读不到返回 null。</summary>
    public static float? HitboxDistanceYalms(in PlayerSnapshot player, in EntitySnapshot entity)
        => HitboxDistance(player.PositionYalms, player.HitboxRadiusYalms, entity.PositionYalms, entity.HitboxRadiusYalms);

    /// <summary>两个实体之间的 hitbox-aware 距离（雅尔姆，下限 0）；位置或 hitbox 读不到返回 null。</summary>
    public static float? HitboxDistanceYalms(in EntitySnapshot first, in EntitySnapshot second)
        => HitboxDistance(first.PositionYalms, first.HitboxRadiusYalms, second.PositionYalms, second.HitboxRadiusYalms);

    /// <summary>
    /// 该对象身上有没有"可被驱散"的减益（游戏 Status 表的 CanDispel）。
    /// 这是护送/驱散类判定的内容无关写法：不需要作者维护一张"每个副本要挡哪些状态 id"的表，
    /// 也不需要在可驱散标记读不到时猜——那种条目按"不知道"跳过，不会造成误判。
    /// </summary>
    public static bool HasDispellableDebuff<TFrame>(in TFrame frame, ulong targetObjectId) where TFrame : ICombatFrame
    {
        if (targetObjectId == 0) return false;
        foreach (ref readonly var status in frame.Statuses.Span)
            if (status.TargetObjectId == targetObjectId && status.CanDispel == true) return true;
        return false;
    }

    /// <summary>把队友快照反查到实体快照（队友自己那份只有本人视角的字段，表里那份有位置/hitbox 之外的完整事实）。
    /// 未命中返回 false。参数用 <c>in</c> 传，避免按值拷一份队友快照。</summary>
    public static bool TryPartyEntity<TFrame>(in TFrame frame, in PartyMemberSnapshot member, out EntitySnapshot entity)
        where TFrame : ICombatFrame
        => TryFindEntity(frame, member.ObjectId, out entity);

    // 水平距离（X/Z），与 Geometry/ 的形状判定口径一致；中心距减去双方 hitbox 半径，下限 0。
    private static float? HitboxDistance(Vector3? firstPosition, float? firstRadius, Vector3? secondPosition, float? secondRadius)
    {
        if (firstPosition is not { } a || secondPosition is not { } b) return null;
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        var centerDistance = MathF.Sqrt((dx * dx) + (dz * dz));
        return MathF.Max(0f, centerDistance - ((firstRadius ?? 0f) + (secondRadius ?? 0f)));
    }

    private static int? Percent(uint? value, uint? maximum)
        => value is not { } current || maximum is not > 0 ? null : (int)Math.Min(100u, current * 100u / maximum.Value);
}

/// <summary>动作当前不能用时的首要原因。</summary>
public enum ActionBlockReason : byte
{
    /// <summary>能用。</summary>
    None,
    /// <summary>这个动作没在 catalog 里声明，或条目整体不可用。</summary>
    NotDeclared,
    /// <summary>还没解锁。</summary>
    Locked,
    /// <summary>冷却没好（含滑步窗口）。</summary>
    OnCooldown,
    /// <summary>资源不够。</summary>
    InsufficientResource,
    /// <summary>以上都不是，但游戏仍然判定不可用（如目标条件不满足）。</summary>
    Other
}
