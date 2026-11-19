using System;
using System.Collections.Generic;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从 `masterData.actors` 里挑出**这一份报告里那个诗人**。抽成独立类型而不是留在
/// `FflogsV2Command` 里，是因为它是纯函数、又是唯一一处需要区分站点形状的地方：
/// 国际服玩家 `subType = "Player"` + 职业 id 在 `gameID`；国服 `type = "Player"` +
/// 职业名在 `subType`（`Bard` / `Summoner` …）。
///
/// <para>
/// 约定：给 `--actor` 就认它（备用 actor id 是合法输入，哪怕认不出职业）；没给就按职业形状找，
/// 找到 0 个或 2 个以上一律抛——猜一个会静默分析错人，比报错贵得多。
/// </para>
/// </summary>
public static class FflogsBardActorPicker
{
    /// <summary>诗人的职业 id（`gameID`，国际服与合成数据用这个）。</summary>
    public const int BardJobId = 23;

    /// <summary>
    /// 选出诗人 actor id。
    /// </summary>
    /// <param name="actors">报告的全部 actor。</param>
    /// <param name="requested">`--actor` 的取值；null = 自动挑。</param>
    /// <exception cref="ArgumentException">显式 id 不在报告里，或自动挑出了 0 / 多个候选。</exception>
    public static int Pick(IReadOnlyList<FflogsActor> actors, int? requested)
    {
        ArgumentNullException.ThrowIfNull(actors);

        if (requested is { } explicitId)
        {
            foreach (var actor in actors)
            {
                if (actor.Id == explicitId)
                    return explicitId;
            }

            throw new ArgumentException($"actor id {explicitId} is not in this report.");
        }

        var candidates = new List<FflogsActor>();
        foreach (var actor in actors)
        {
            if (IsBard(actor))
                candidates.Add(actor);
        }

        if (candidates.Count == 1)
            return (int)candidates[0].Id;

        var listing = new List<string>();
        foreach (var actor in actors)
        {
            if (IsPlayer(actor) || IsBard(actor))
                listing.Add($"{actor.Id}:{actor.Name ?? "?"}(job={actor.GameId},subType={actor.SubType ?? "?"})");
        }

        throw new ArgumentException(
            $"Cannot pick the bard actor automatically ({candidates.Count} match the bard shape). "
            + "Pass --actor=<id>. Players: " + string.Join(", ", listing));
    }

    /// <summary>玩家：国际服写 `subType`，国服写 `type`。</summary>
    public static bool IsPlayer(FflogsActor actor) =>
        string.Equals(actor.Type, "Player", StringComparison.Ordinal)
        || string.Equals(actor.SubType, "Player", StringComparison.Ordinal);

    /// <summary>诗人：国际服/合成数据看 `gameID`，国服看职业名 `subType`。</summary>
    public static bool IsBard(FflogsActor actor) =>
        actor.GameId == BardJobId
        || string.Equals(actor.SubType, "Bard", StringComparison.OrdinalIgnoreCase);
}
