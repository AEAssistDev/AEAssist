using System.Numerics;

namespace AEAssist4.Trust;

/// <summary>
/// 分摊锚点评估输出（纯值类型）。
/// </summary>
public readonly struct StackAnchorDecision
{
    /// <summary>计算出的稳定集合锚点（优先副本约定集合点，否则分摊组质心）。</summary>
    public Vector2 AnchorPosition { get; init; }

    /// <summary>应用 0.8y 内缩死区后的有效驻留半径。</summary>
    public float EffectiveDeadbandRadiusYalms { get; init; }

    /// <summary>玩家当前是否已在死区内无需移动（消除追着移动队友跑导致的读条打断死循环）。</summary>
    public bool IsInsideDeadband { get; init; }

    /// <summary>可直接传入 <see cref="HybridAvoidanceSolver"/> 的目标规约。</summary>
    public GoalSpec Goal { get; init; }
}

/// <summary>
/// 稳定分摊锚点与 0.8y 内缩死区建模（替代 BMR 追着移动队友脚底跑 + CastSettleHold 补丁）。
/// 优先对齐副本约定集合点；若无固定集合点则取分摊组加权质心，并在有效分摊半径内扣除 0.8y 形成稳定死区。
/// </summary>
public static class StackAnchorGoal
{
    /// <summary>默认分摊内缩死区裕度（0.8y）。</summary>
    public const float DefaultDeadbandInsetYalms = 0.8f;

    /// <summary>
    /// 评估当前帧分摊目标决策（零堆分配）。
    /// </summary>
    /// <param name="selfPos">玩家当前位置。</param>
    /// <param name="stackRadiusYalms">技能实际分摊生效半径（如 5y 或 6y）。</param>
    /// <param name="groupMemberPositions">分摊组成员位置（不含阵亡者）。</param>
    /// <param name="designatedAnchor">可选副本约定集合锚点（存在时优先对齐该点而非追逐移动目标）。</param>
    /// <param name="markerCarrierPosition">可选点名携带者当前位置（用于校验固定锚点是否仍在合理可达范围内）。</param>
    /// <param name="deadbandInsetYalms">死区内缩量（默认 0.8y）。</param>
    public static StackAnchorDecision Evaluate(
        Vector2 selfPos,
        float stackRadiusYalms,
        ReadOnlySpan<Vector2> groupMemberPositions,
        Vector2? designatedAnchor = null,
        Vector2? markerCarrierPosition = null,
        float deadbandInsetYalms = DefaultDeadbandInsetYalms)
    {
        var effectiveRadius = MathF.Max(0.25f, stackRadiusYalms - MathF.Max(0f, deadbandInsetYalms));
        Vector2 anchor;

        if (designatedAnchor is { } fixedAnchor)
        {
            // 若携带者严重偏离约定点（超过 1.5 倍分摊半径），回退到组质心/携带者以防漏分摊。
            if (markerCarrierPosition is { } carrier
                && Vector2.Distance(carrier, fixedAnchor) > stackRadiusYalms * 1.5f)
            {
                anchor = ComputeWeightedCentroid(groupMemberPositions, carrier);
            }
            else
            {
                anchor = fixedAnchor;
            }
        }
        else
        {
            anchor = ComputeWeightedCentroid(groupMemberPositions, markerCarrierPosition);
        }

        var distToAnchor = Vector2.Distance(selfPos, anchor);
        var insideDeadband = distToAnchor <= effectiveRadius;

        // 已处于死区内时返回带 Deadband 的 GoalSpec（IsSatisfiedAt == true -> 求解器保持原地不动零打断！）。
        var goal = GoalSpec.CreateSoakDisk(anchor, effectiveRadius);
        return new StackAnchorDecision
        {
            AnchorPosition = anchor,
            EffectiveDeadbandRadiusYalms = effectiveRadius,
            IsInsideDeadband = insideDeadband,
            Goal = goal
        };
    }

    private static Vector2 ComputeWeightedCentroid(ReadOnlySpan<Vector2> positions, Vector2? carrier)
    {
        if (positions.Length == 0)
            return carrier ?? Vector2.Zero;

        var sum = Vector2.Zero;
        var weightSum = 0f;
        for (var i = 0; i < positions.Length; i++)
        {
            sum += positions[i];
            weightSum += 1f;
        }

        // 若有明确点名携带者，给予温和加权（1.5x）使质心平滑向携带者靠拢但不受其瞬时抖动支配。
        if (carrier is { } c)
        {
            sum += c * 1.5f;
            weightSum += 1.5f;
        }

        return weightSum > 0f ? sum / weightSum : Vector2.Zero;
    }
}
