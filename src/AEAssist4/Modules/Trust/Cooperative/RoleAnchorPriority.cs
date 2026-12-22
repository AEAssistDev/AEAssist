using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Trust;

/// <summary>
/// 分散点名成对裁决结果（用于消除双人互让对称撞车 Symmetry Deadlock）。
/// </summary>
public readonly struct SpreadPairResolution
{
    /// <summary>己方是否拥有锚点优先权（Anchor = true 时己方原地站桩，对方让位）。</summary>
    public bool SelfIsAnchor { get; init; }

    /// <summary>双方是否同级并启用了 Voronoi 半平面确定性分边。</summary>
    public bool UsedVoronoiSplit { get; init; }

    /// <summary>己方是否需要移动让位。</summary>
    public bool NeedsYield { get; init; }

    /// <summary>建议的确定性安全落点。</summary>
    public Vector2 RecommendedPosition { get; init; }

    /// <summary>己方所属 Voronoi 半平面的外向单位法线（指向己方安全侧）。</summary>
    public Vector2 SafeHalfPlaneNormal { get; init; }
}

/// <summary>
/// 确定性让位优先级与 Voronoi 半平面分边计算器（防双人/全员分散对称撞车）。
/// 规则：读条法系/治疗 &gt; 近战/坦克 &gt; 非读条治疗/法系 &gt; 远敏；同级按 Voronoi 半平面严格分边，
/// 坐标重合时以 <c>EntityId</c> 偏序打破对称，保证双方恒向相反侧散开。
/// </summary>
public static class RoleAnchorPriority
{
    /// <summary>计算实体的分散锚点优先级（数值越大越享有原地站桩权）。</summary>
    public static int GetAnchorRank(JobRole role, bool isCasting) =>
        role switch
        {
            JobRole.MagicDps when isCasting => 50,
            JobRole.Healer when isCasting => 45,
            JobRole.MeleeDps => 40,
            JobRole.Tank => 35,
            JobRole.MagicDps => 30,
            JobRole.Healer => 25,
            JobRole.RangedDps => 10,
            _ => 20
        };

    /// <summary>
    /// 裁决己方与一名点名分散队友的让位关系，返回确定性无对称冲突的建议位置。
    /// </summary>
    public static SpreadPairResolution ResolvePair(
        in AllySnapshot self,
        in AllySnapshot ally,
        float requiredSeparationYalms,
        Vector2 arenaCenter,
        float safetyMarginYalms = 0.25f)
    {
        var reqDist = MathF.Max(0.5f, requiredSeparationYalms + safetyMarginYalms);
        var currentDelta = self.Position - ally.Position;
        var currentDist = currentDelta.Length();

        var selfRank = GetAnchorRank(self.Role, self.IsCasting);
        var allyRank = GetAnchorRank(ally.Role, ally.IsCasting);

        // 1. 己方优先级更高：己方作为 Anchor 原地站桩，队友承担让位权。
        if (selfRank > allyRank)
        {
            var normal = ComputeDeterministicNormal(self.Position, ally.Position, self.EntityId, ally.EntityId, arenaCenter);
            return new SpreadPairResolution
            {
                SelfIsAnchor = true,
                UsedVoronoiSplit = false,
                NeedsYield = false,
                RecommendedPosition = self.Position,
                SafeHalfPlaneNormal = normal
            };
        }

        // 2. 队友优先级更高：己方作为 Yielder 让出完整安全间距。
        if (selfRank < allyRank)
        {
            var normal = ComputeDeterministicNormal(self.Position, ally.Position, self.EntityId, ally.EntityId, arenaCenter);
            var needsYield = currentDist < reqDist;
            var target = needsYield ? ally.Position + (normal * reqDist) : self.Position;
            return new SpreadPairResolution
            {
                SelfIsAnchor = false,
                UsedVoronoiSplit = false,
                NeedsYield = needsYield,
                RecommendedPosition = target,
                SafeHalfPlaneNormal = normal
            };
        }

        // 3. 同级：Voronoi 半平面确定性分边（双方严格各退半距，零对称撞车！）。
        var splitNormal = ComputeDeterministicNormal(self.Position, ally.Position, self.EntityId, ally.EntityId, arenaCenter);
        var midpoint = (self.Position + ally.Position) * 0.5f;
        var halfReq = reqDist * 0.5f;
        var signedOffset = Vector2.Dot(self.Position - midpoint, splitNormal);
        var needsMove = signedOffset < halfReq;
        var recommended = needsMove
            ? self.Position + (splitNormal * (halfReq - signedOffset))
            : self.Position;

        return new SpreadPairResolution
        {
            SelfIsAnchor = false,
            UsedVoronoiSplit = true,
            NeedsYield = needsMove,
            RecommendedPosition = recommended,
            SafeHalfPlaneNormal = splitNormal
        };
    }

    /// <summary>
    /// 在多队友分散场景中，为己方生成需避让的等效圆形禁区集合（跳过低优先级应主动让位的队友，对同级按半距构造）。
    /// 返回写入 <paramref name="outHazards"/> 的原语数（零堆分配）。
    /// </summary>
    public static int BuildSpreadHazards(
        in AllySnapshot self,
        ReadOnlySpan<AllySnapshot> spreadAllies,
        float spreadRadiusYalms,
        float startSec,
        float endSec,
        Span<HazardPrimitive> outHazards)
    {
        var selfRank = GetAnchorRank(self.Role, self.IsCasting);
        var count = 0;

        for (var i = 0; i < spreadAllies.Length && count < outHazards.Length; i++)
        {
            ref readonly var ally = ref spreadAllies[i];
            if (ally.EntityId == self.EntityId || (ally.StatusFlags & AllyStatusFlags.Dead) != 0)
                continue;

            var allyRank = GetAnchorRank(ally.Role, ally.IsCasting);
            if (selfRank > allyRank)
            {
                // 己方拥有锚点优先权：标记为 AllyOwnedDynamic，交由 SRD 在对方确实发呆时兜底！
                outHazards[count++] = HazardPrimitive.CreateCircle(
                    ally.Position,
                    spreadRadiusYalms,
                    startSec,
                    endSec,
                    HazardCertainty.AllyOwnedDynamic,
                    ally.EntityId,
                    id: (uint)(0x5000_0000u | (uint)(i + 1)));
            }
            else if (selfRank < allyRank)
            {
                // 对方拥有锚点优先权：己方主动让位，直接作为确定性硬禁区。
                outHazards[count++] = HazardPrimitive.CreateCircle(
                    ally.Position,
                    spreadRadiusYalms,
                    startSec,
                    endSec,
                    HazardCertainty.DeterministicStatic,
                    ally.EntityId,
                    id: (uint)(0x5000_0000u | (uint)(i + 1)));
            }
            else
            {
                // 同级 Voronoi 半平面：以对方位置为圆心、半距为静态禁区 + 完整半径作为协同兜底。
                outHazards[count++] = HazardPrimitive.CreateCircle(
                    ally.Position,
                    spreadRadiusYalms * 0.55f,
                    startSec,
                    endSec,
                    HazardCertainty.DeterministicStatic,
                    ally.EntityId,
                    id: (uint)(0x5000_0000u | (uint)(i + 1)));
            }
        }

        return count;
    }

    private static Vector2 ComputeDeterministicNormal(
        Vector2 selfPos,
        Vector2 allyPos,
        ulong selfId,
        ulong allyId,
        Vector2 arenaCenter)
    {
        var delta = selfPos - allyPos;
        var len = delta.Length();
        if (len > 0.05f)
            return delta / len;

        // 两人几乎重合：以中心切向 + EntityId 偏序严格打破对称，确保双方得到完全相反的单位向量！
        var fromCenter = ((selfPos + allyPos) * 0.5f) - arenaCenter;
        var axis = fromCenter.LengthSquared() > 0.04f
            ? Vector2.Normalize(new Vector2(-fromCenter.Y, fromCenter.X))
            : new Vector2(1f, 0f);

        return selfId < allyId ? axis : -axis;
    }
}
