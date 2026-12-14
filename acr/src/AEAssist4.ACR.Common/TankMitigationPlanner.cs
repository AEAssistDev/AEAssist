using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>描述单个坦克职业用于自动化减伤编排的技能与状态映射（栈上零分配只读结构）。</summary>
public readonly ref struct TankSelfMitigationSet
{
    /// <summary>短冷却主动减伤/护盾技能（如原初的血气、圣盾阵、至黑之夜、刚玉之心）。</summary>
    public ActionCatalogEntry ShortAction { get; init; }

    /// <summary>短冷却技能对应的自身覆盖状态 ID 列表。</summary>
    public ReadOnlySpan<uint> ShortStatuses { get; init; }

    /// <summary>共通长减伤技能（铁壁）。</summary>
    public ActionCatalogEntry RampartAction { get; init; }

    /// <summary>铁壁状态 ID。</summary>
    public uint RampartStatus { get; init; }

    /// <summary>120 秒职业大减技能（如复仇/戮罪、预警/极致防御、暗影墙/暗影卫、星云/大星云）。</summary>
    public ActionCatalogEntry MajorAction { get; init; }

    /// <summary>120 秒大减对应的自身状态 ID 列表。</summary>
    public ReadOnlySpan<uint> MajorStatuses { get; init; }

    /// <summary>可选次级长减伤或强化生存技能（如战栗、壁垒、弃明投暗、伪装）。</summary>
    public ActionCatalogEntry? SecondaryAction { get; init; }

    /// <summary>次级技能对应的状态 ID。</summary>
    public uint SecondaryStatus { get; init; }

    /// <summary>次级技能是否偏重魔法减伤（如暗黑骑士弃明投暗，纯物理死刑时不作长减覆盖）。</summary>
    public bool SecondaryPrefersMagic { get; init; }

    /// <summary>可选第三顺位长减伤技能（如暗黑骑士献奉）。</summary>
    public ActionCatalogEntry? TertiaryAction { get; init; }

    /// <summary>第三顺位技能对应的状态 ID。</summary>
    public uint TertiaryStatus { get; init; }

    /// <summary>无敌保命技能（死斗、神圣领域、行尸走肉、超火流星）。</summary>
    public ActionCatalogEntry InvulnAction { get; init; }

    /// <summary>无敌技能对应的状态 ID 列表。</summary>
    public ReadOnlySpan<uint> InvulnStatuses { get; init; }
}

/// <summary>四名坦克共用的死刑、团伤与小怪群减伤规划器（零堆分配）。</summary>
public static class TankMitigationPlanner
{
    private const int TrashCountThreshold = 4;
    private const int TrashMinHpPercent = 40;
    private const long TrashStatusDelayMs = 1_500;

    private enum TrashMitigationState { NotApplicable, Hold, Ready }
    private const long PreparationMarginMs = 1_400;
    private const int EmergencyInvulnHpPercent = 55;

    /// <summary>小怪群优先铁壁，铁壁不可用时接雪仇。两者的持续时间不重叠。</summary>
    public static ResolverResult? TrashMitigation(
        ICombatFrame frame, in ActionCatalogEntry rampart, uint rampartStatus,
        in ActionCatalogEntry reprisal, uint reprisalStatus)
    {
        if (!frame.AutoMitigationEnabled || frame.Encounter.InCombat != true || frame.Encounter.InBossBattle == true)
            return null;

        var rampartReady = FrameQuery.ActionReady(frame, rampart.Key);
        if ((!rampartReady && !FrameQuery.ActionReady(frame, reprisal.Key))
            || TankMitigationQuery.HasStatusCoveringImpact(frame, frame.Player.ObjectId, rampartStatus, 0)
            || FrameQuery.RecentlyUsedAction(frame, rampart.Key, TrashStatusDelayMs)
            || EvaluateTrash(frame, reprisal.Key, reprisalStatus) != TrashMitigationState.Ready)
            return null;

        return IntentBuild.Ogcd(rampartReady ? rampart.Key : reprisal.Key, target: ActionTarget.Self);
    }

    /// <summary>自身半血时也遵守小怪数量和雪仇覆盖限制，Boss 战仍按原有血量兜底。</summary>
    public static bool HoldFallbackRampart(ICombatFrame frame, in ActionCatalogEntry reprisal, uint reprisalStatus) =>
        EvaluateTrash(frame, reprisal.Key, reprisalStatus) == TrashMitigationState.Hold;

    private static TrashMitigationState EvaluateTrash(ICombatFrame frame, ActionCatalogKey reprisal, uint reprisalStatus)
    {
        if (frame.Encounter.InBossBattle == true || frame.Player.PositionYalms is not { } position)
            return TrashMitigationState.NotApplicable;

        var circle = new AoeCircle(position, TankMitigationQuery.ReprisalRadiusYalms);
        var hasTrash = false;
        var covered = false;
        var healthy = 0;
        foreach (ref readonly var enemy in frame.Entities.Span)
        {
            // 不能在数够四只时提前返回，远处或暂不可选的 Boss 也可能已进战。
            if (enemy is { IsBoss: true, InCombat: true, IsDead: not true, IsHostile: true })
                return TrashMitigationState.NotApplicable;

            if (enemy.IsDead != false || enemy.IsTargetable != true
                || !TargetSelection.IsDungeonTrash(enemy) || !circle.Contains(enemy))
                continue;

            hasTrash = true;
            covered |= TankMitigationQuery.HasStatusCoveringImpact(frame, enemy.ObjectId, reprisalStatus, 0);
            if (FrameQuery.HpPercent(enemy) is >= TrashMinHpPercent)
                healthy++;
        }

        if (!hasTrash)
            return TrashMitigationState.NotApplicable;
        if (healthy < TrashCountThreshold || covered || FrameQuery.RecentlyUsedAction(frame, reprisal, TrashStatusDelayMs))
            return TrashMitigationState.Hold;
        return TrashMitigationState.Ready;
    }

    /// <summary>
    /// 为自身死刑选择减伤：在重死刑或 Boss 读条时支持先开长减（设 <c>IsPreparation</c>），
    /// 临近命中再补短减；若已临近命中且尚无覆盖，先开短减并允许后续补长减；常规基准单发仍尊重已有覆盖。
    /// </summary>
    public static MitigationAction? SelectSelfTankBuster(
        ICombatFrame frame,
        in MitigationRequest request,
        in TankSelfMitigationSet set)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= 0)
            return null;

        var player = frame.Player.ObjectId;
        if (TankMitigationQuery.HasAnyStatusCoveringImpact(frame, player, set.InvulnStatuses, remaining))
            return null;

        var hasShort = TankMitigationQuery.HasAnyStatusCoveringImpact(frame, player, set.ShortStatuses, remaining);
        var hasLong = HasLongCoverage(frame, player, request.DamageType, in set, remaining);
        var stack = TankMitigationQuery.ShouldStackTankBuster(frame, request);
        var shortReady = FrameQuery.ActionReady(frame, set.ShortAction.Key);

        if (remaining > TankMitigationQuery.ShortMitigationWindowMs)
        {
            if (!hasLong && PickLongCooldown(frame, player, request.DamageType, in set, remaining) is { } earlyLong)
            {
                var prepareShortFollowUp = stack && remaining >= PreparationMarginMs;
                return new(earlyLong.Key, ActionTarget.Self) { IsPreparation = prepareShortFollowUp };
            }

            return null;
        }

        if (!hasShort && !hasLong)
        {
            if (shortReady)
            {
                var prepareLongFollowUp = stack
                    && remaining >= PreparationMarginMs
                    && PickLongCooldown(frame, player, request.DamageType, in set, remaining) is not null;
                return new(set.ShortAction.Key, ActionTarget.Self) { IsPreparation = prepareLongFollowUp };
            }

            if (PickLongCooldown(frame, player, request.DamageType, in set, remaining) is { } fallbackLong)
                return new(fallbackLong.Key, ActionTarget.Self);

            if (FrameQuery.HpPercent(frame.Player) is <= EmergencyInvulnHpPercent
                && FrameQuery.ActionReady(frame, set.InvulnAction.Key))
                return new(set.InvulnAction.Key, ActionTarget.Self);

            return null;
        }

        if (hasLong && !hasShort)
            return stack && shortReady ? new(set.ShortAction.Key, ActionTarget.Self) : null;

        if (hasShort && !hasLong && stack && PickLongCooldown(frame, player, request.DamageType, in set, remaining) is { } stackLong)
            return new(stackLong.Key, ActionTarget.Self);

        return null;
    }

    /// <summary>
    /// 为团队伤害选择减伤：近身优先雪仇，远距或雪仇冷却时开团盾；高威胁或多段分摊允许先后叠加雪仇与团盾。
    /// </summary>
    public static MitigationAction? SelectPartyMitigation(
        ICombatFrame frame,
        in MitigationRequest request,
        in ActionCatalogEntry reprisalAction,
        uint reprisalStatus,
        in ActionCatalogEntry partyShieldAction,
        ReadOnlySpan<uint> partyShieldStatuses,
        bool allowPartyShield = true,
        float reprisalRadiusYalms = TankMitigationQuery.ReprisalRadiusYalms)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= 0)
            return null;

        var player = frame.Player.ObjectId;
        var hasReprisal = request.CasterObjectId != 0
            ? TankMitigationQuery.HasStatusCoveringImpact(frame, request.CasterObjectId, reprisalStatus, remaining)
            : TankMitigationQuery.HasNearbyReprisalCoveringImpact(frame, reprisalStatus, remaining, reprisalRadiusYalms);
        var hasPartyShield = TankMitigationQuery.HasAnyStatusCoveringImpact(frame, player, partyShieldStatuses, remaining);
        var reprisalReady = FrameQuery.ActionReady(frame, reprisalAction.Key)
            && TankMitigationQuery.CanReprisalHit(frame, request.CasterObjectId, reprisalRadiusYalms);
        var shieldReady = allowPartyShield && FrameQuery.ActionReady(frame, partyShieldAction.Key);
        var stack = TankMitigationQuery.ShouldStackPartyMitigation(request);

        if (!hasReprisal && !hasPartyShield)
        {
            if (reprisalReady)
            {
                var prepareShield = stack && shieldReady && remaining >= PreparationMarginMs;
                return new(reprisalAction.Key, ActionTarget.Self) { IsPreparation = prepareShield };
            }

            return shieldReady ? new(partyShieldAction.Key, ActionTarget.Self) : null;
        }

        if (hasReprisal && !hasPartyShield)
            return stack && shieldReady ? new(partyShieldAction.Key, ActionTarget.Self) : null;

        if (hasPartyShield && !hasReprisal)
            return stack && reprisalReady ? new(reprisalAction.Key, ActionTarget.Self) : null;

        return null;
    }

    private static bool HasLongCoverage(
        ICombatFrame frame,
        ulong player,
        TimelineDamageType damageType,
        in TankSelfMitigationSet set,
        long remaining)
    {
        if (TankMitigationQuery.HasStatusCoveringImpact(frame, player, set.RampartStatus, remaining)
            || TankMitigationQuery.HasAnyStatusCoveringImpact(frame, player, set.MajorStatuses, remaining))
        {
            return true;
        }

        if (set.SecondaryStatus != 0
            && (!set.SecondaryPrefersMagic || damageType != TimelineDamageType.Physical)
            && TankMitigationQuery.HasStatusCoveringImpact(frame, player, set.SecondaryStatus, remaining))
        {
            return true;
        }

        return set.TertiaryStatus != 0
            && TankMitigationQuery.HasStatusCoveringImpact(frame, player, set.TertiaryStatus, remaining);
    }

    private static ActionCatalogEntry? PickLongCooldown(
        ICombatFrame frame,
        ulong player,
        TimelineDamageType damageType,
        in TankSelfMitigationSet set,
        long remaining)
    {
        if (set.SecondaryPrefersMagic
            && damageType is TimelineDamageType.Magical or TimelineDamageType.Darkness
            && IsLongCandidateReady(frame, player, set.SecondaryAction, set.SecondaryStatus, remaining))
        {
            return set.SecondaryAction;
        }

        if (IsLongCandidateReady(frame, player, set.RampartAction, set.RampartStatus, remaining))
            return set.RampartAction;

        if (FrameQuery.ActionReady(frame, set.MajorAction.Key)
            && !TankMitigationQuery.HasAnyStatusCoveringImpact(frame, player, set.MajorStatuses, remaining))
        {
            return set.MajorAction;
        }

        if ((!set.SecondaryPrefersMagic || damageType != TimelineDamageType.Physical)
            && IsLongCandidateReady(frame, player, set.SecondaryAction, set.SecondaryStatus, remaining))
        {
            return set.SecondaryAction;
        }

        if (IsLongCandidateReady(frame, player, set.TertiaryAction, set.TertiaryStatus, remaining))
            return set.TertiaryAction;

        return null;
    }

    private static bool IsLongCandidateReady(
        ICombatFrame frame,
        ulong player,
        ActionCatalogEntry? action,
        uint statusId,
        long remaining) =>
        action is { } candidate
        && FrameQuery.ActionReady(frame, candidate.Key)
        && (statusId == 0 || !TankMitigationQuery.HasStatusCoveringImpact(frame, player, statusId, remaining));
}
