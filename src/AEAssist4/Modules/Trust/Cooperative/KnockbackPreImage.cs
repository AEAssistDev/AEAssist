using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// 击退来源运动学模式。
/// </summary>
public enum KnockbackKind : byte
{
    /// <summary>沿固定方向向量平移击退（例如场地边缘推风/直线冲锋）。</summary>
    Directional = 0,

    /// <summary>自击退源点沿径向向外推开（例如场地中心/光球放射击退）。</summary>
    RadialFromOrigin = 1
}

/// <summary>
/// 击退解析逆像安全域计算器（Analytic Pre-Image）。
/// 将安全场地与危险区沿击退映射闭式逆向平移/径向缩扩，消除纯栅格阶跃 SDF 的 1y 模糊容错；
/// 并严格落实 #11 免疫门控：<b>仅当观测到防击退免疫 Buff 真实上身且覆盖结算时刻才豁免位移</b>。
/// </summary>
public readonly struct KnockbackPreImage
{
    /// <summary>亲疏自行（物理防击退免疫）StatusId。</summary>
    public const uint ArmsLengthStatusId = 1209;

    /// <summary>沉稳咏唱（法系/治疗防击退免疫）StatusId。</summary>
    public const uint SurecastStatusId = 160;

    /// <summary>原初的解放 / 战士内置防击退免疫 StatusId。</summary>
    public const uint InnerStrengthStatusId = 2663;

    /// <summary>青魔超硬化防击退免疫 StatusId。</summary>
    public const uint DiamondbackStatusId = 1722;

    /// <summary>失传坚壁防击退免疫 StatusId。</summary>
    public const uint LostManawallStatusId = 2345;

    /// <summary>击退类型（定向 / 径向）。</summary>
    public KnockbackKind Kind { get; init; }

    /// <summary>径向击退源点（RadialFromOrigin）或单位推力方向（Directional）。</summary>
    public Vector2 OriginOrPushDirection { get; init; }

    /// <summary>击退位移距离（yalms）。</summary>
    public float DistanceYalms { get; init; }

    /// <summary>击退生效时刻（秒）。</summary>
    public float ImpactSec { get; init; }

    /// <summary>击退持续时间窗口结束时刻（秒）。</summary>
    public float EndSec { get; init; }

    /// <summary>是否允许被防击退技能免疫（部分高难强制击退不可免疫）。</summary>
    public bool CanBePreventedByAntiKnockback { get; init; }

    /// <summary>创建定向击退解析逆像描述。</summary>
    public static KnockbackPreImage CreateDirectional(
        Vector2 pushDirection,
        float distanceYalms,
        float impactSec,
        float durationSec = 0.5f,
        bool canBePreventedByAntiKnockback = true)
    {
        var len = pushDirection.Length();
        var unit = len > 1e-6f ? pushDirection / len : new Vector2(0f, 1f);
        return new KnockbackPreImage
        {
            Kind = KnockbackKind.Directional,
            OriginOrPushDirection = unit,
            DistanceYalms = MathF.Max(0f, distanceYalms),
            ImpactSec = impactSec,
            EndSec = impactSec + MathF.Max(0.1f, durationSec),
            CanBePreventedByAntiKnockback = canBePreventedByAntiKnockback
        };
    }

    /// <summary>创建径向击退解析逆像描述。</summary>
    public static KnockbackPreImage CreateRadial(
        Vector2 sourceOrigin,
        float distanceYalms,
        float impactSec,
        float durationSec = 0.5f,
        bool canBePreventedByAntiKnockback = true) =>
        new()
        {
            Kind = KnockbackKind.RadialFromOrigin,
            OriginOrPushDirection = sourceOrigin,
            DistanceYalms = MathF.Max(0f, distanceYalms),
            ImpactSec = impactSec,
            EndSec = impactSec + MathF.Max(0.1f, durationSec),
            CanBePreventedByAntiKnockback = canBePreventedByAntiKnockback
        };

    /// <summary>判断给定 StatusId 是否属于 FFXIV 5 个防击退免疫状态之一。</summary>
    public static bool IsAntiKnockbackImmunityStatus(uint statusId) =>
        statusId is ArmsLengthStatusId or SurecastStatusId or InnerStrengthStatusId
            or DiamondbackStatusId or LostManawallStatusId;

    /// <summary>
    /// 严格免疫门控判定：仅当该击退可防且<b>真实观测到免疫 Buff 上身</b>并覆盖结算时刻时才豁免位移；
    /// ACR 仅声明“计划开启”但 Buff 尚未上身时一律返回 false（仅可软预备，防止卡窗口漏开掉崖）。
    /// </summary>
    public bool IsExemptByImmunity(
        bool hasObservedImmunityBuff,
        float observedImmunityRemainingSec,
        float nowSec,
        bool acrCommittedNotYetApplied = false)
    {
        _ = acrCommittedNotYetApplied;
        if (!CanBePreventedByAntiKnockback || !hasObservedImmunityBuff)
            return false;

        var timeUntilImpact = MathF.Max(0f, ImpactSec - nowSec);
        return observedImmunityRemainingSec >= timeUntilImpact;
    }

    /// <summary>从玩家当前状态 ID 与剩余时长切片中检查是否已真实获得覆盖本次击退的防击退免疫 Buff（零分配）。</summary>
    public bool IsExemptByObservedStatuses(
        ReadOnlySpan<uint> activeStatusIds,
        ReadOnlySpan<float> remainingSecs,
        float nowSec)
    {
        if (!CanBePreventedByAntiKnockback)
            return false;

        var len = Math.Min(activeStatusIds.Length, remainingSecs.Length);
        var timeUntilImpact = MathF.Max(0f, ImpactSec - nowSec);
        for (var i = 0; i < len; i++)
        {
            if (IsAntiKnockbackImmunityStatus(activeStatusIds[i]) && remainingSecs[i] >= timeUntilImpact)
                return true;
        }

        return false;
    }

    /// <summary>计算从起跳点 <paramref name="launchPoint"/> 承受击退后的精确落点。</summary>
    public Vector2 ComputeLandingPoint(Vector2 launchPoint)
    {
        if (Kind == KnockbackKind.Directional)
            return launchPoint + (OriginOrPushDirection * DistanceYalms);

        var delta = launchPoint - OriginOrPushDirection;
        var len = delta.Length();
        var dir = len > 1e-6f ? delta / len : new Vector2(0f, 1f);
        return launchPoint + (dir * DistanceYalms);
    }

    /// <summary>
    /// 计算起跳点 <paramref name="launchPoint"/> 相对击退逆像安全域的解析有符号距离（正值 = 落点留在合法场地内，负值 = 掉出场外）。
    /// 自动遵守 FFXIV 场地边缘 0.5y 玩家碰撞内缩。
    /// </summary>
    public float SignedDistanceToSafePreImage(Vector2 launchPoint, in ArenaBounds arena, float extraMargin = 0f)
    {
        if (arena.IsUnbounded)
            return float.PositiveInfinity;

        if (Kind == KnockbackKind.Directional)
        {
            var landing = ComputeLandingPoint(launchPoint);
            return arena.SignedDistanceInside(landing, applyPlayerInset: true, extraMargin: extraMargin);
        }

        var effArena = arena.WithInset(arena.PlayerEdgeInsetYalms + extraMargin).WithPlayerEdgeInset(0f);
        return HazardPrimitive.EvaluateRadialKnockbackPreImageSdf(launchPoint, OriginOrPushDirection, DistanceYalms, in effArena);
    }

    /// <summary>校验从 <paramref name="launchPoint"/> 起跳后是否同时落于合法场地内且避开落点时刻的所有地面危险原语。</summary>
    public bool IsSafeLaunchPoint(
        Vector2 launchPoint,
        in ArenaBounds arena,
        ReadOnlySpan<HazardPrimitive> landingHazards,
        float safetyMarginYalms = 0.25f)
    {
        if (!arena.ContainsPlayer(launchPoint))
            return false;

        var landing = ComputeLandingPoint(launchPoint);
        if (!arena.ContainsPlayer(landing, extraMargin: safetyMarginYalms))
            return false;

        for (var i = 0; i < landingHazards.Length; i++)
        {
            ref readonly var h = ref landingHazards[i];
            if (h.Kind == HazardKind.KnockbackPreImage || h.EndSec < ImpactSec || h.StartSec > EndSec)
                continue;
            if (h.SignedDistanceAt(landing, ImpactSec) < safetyMarginYalms)
                return false;
        }

        return true;
    }

    /// <summary>将任意起跳点闭式解析投影至合法起跳逆像安全域内。</summary>
    public Vector2 ProjectToSafeLaunchPoint(Vector2 launchPoint, in ArenaBounds arena, float safetyMarginYalms = 0.25f)
    {
        if (arena.IsUnbounded)
            return launchPoint;

        if (Kind == KnockbackKind.Directional)
        {
            // 定向逆像：将落点钳位进安全场地后再沿击退向量精确逆平移 -V！
            var pushVec = OriginOrPushDirection * DistanceYalms;
            var landing = launchPoint + pushVec;
            var safeLanding = arena.ClampInside(landing, applyPlayerInset: true, extraMargin: safetyMarginYalms);
            return arena.ClampInside(safeLanding - pushVec, applyPlayerInset: true, extraMargin: 0f);
        }

        // 径向逆像：沿源点射线求场地出口距离 r_exit，钳位起跳半径 <= r_exit - D。
        var delta = launchPoint - OriginOrPushDirection;
        var len = delta.Length();
        var dir = len > 1e-5f ? delta / len : new Vector2(0f, 1f);
        if (!arena.TryRaycastExit(OriginOrPushDirection, dir, 200f, out var exitDist, out _, applyPlayerInset: true, extraMargin: safetyMarginYalms))
            return arena.ClampInside(OriginOrPushDirection, applyPlayerInset: true, extraMargin: safetyMarginYalms);

        var maxLaunchDist = MathF.Max(0f, exitDist - DistanceYalms);
        var projected = len <= maxLaunchDist ? launchPoint : OriginOrPushDirection + (dir * maxLaunchDist);
        return arena.ClampInside(projected, applyPlayerInset: true, extraMargin: 0f);
    }

    /// <summary>将击退解析逆像封装为 <see cref="HazardPrimitive"/>，直接接入混合几何求解器与其他 AOE 联立求解。</summary>
    public HazardPrimitive ToHazardPrimitive(in ArenaBounds arena, uint id = 0, float dangerWeight = 2.0f)
    {
        var effP1 = MathF.Max(0f, arena.Param1 - arena.PlayerEdgeInsetYalms);
        var effP2 = MathF.Max(0f, arena.Param2 - arena.PlayerEdgeInsetYalms);

        var mode = (Kind, arena.Kind) switch
        {
            (KnockbackKind.Directional, ArenaBoundsKind.Rect) => KnockbackPreImageMode.DirectionalInRect,
            (KnockbackKind.Directional, _) => KnockbackPreImageMode.DirectionalInCircle,
            (KnockbackKind.RadialFromOrigin, ArenaBoundsKind.Rect) => KnockbackPreImageMode.RadialInRect,
            _ => KnockbackPreImageMode.RadialInCircle
        };

        return HazardPrimitive.CreateKnockbackPreImage(
            mode,
            OriginOrPushDirection,
            arena.Center,
            DistanceYalms,
            effP1,
            effP2,
            arena.RotationRadians,
            ImpactSec,
            EndSec,
            id,
            dangerWeight);
    }
}
