using AEAssist4.CombatRoutine.DataPipeline.Axes;

namespace AEAssist4.CombatRoutine.DataPipeline.Buffs;

/// <summary>
/// 一个 buff 源 actor 的归类结果。`role` 决定进哪个 section；`reason` 是机读的归类依据，
/// 归不了类时原样写进 `unknownSources[]`，不猜。
/// </summary>
public enum PartyBuffSourceRole
{
    /// <summary>`sourceID` 等于本 parse 的诗人 actor。</summary>
    Bard,

    /// <summary>`actors.json` 里有这个 actor，且 `subType` 是玩家职业 / 基础职业。</summary>
    Teammate,

    /// <summary>缺 actor、子类型不可用、宠物、或与诗人同名但 id 不同的 actor。</summary>
    Unknown,
}

/// <summary>`role` + `reason`；`reason` 同时是 `unknownSources[].reason` 的取值。</summary>
public readonly record struct PartyBuffSourceClassification(PartyBuffSourceRole Role, string Reason);

/// <summary>
/// 队友 / 自己 / 未知源的归类器。只读 `actors.json` 的 `subType` 与名字，不猜宠物归属，
/// 不把 `Unknown` 子类型当玩家。规则写进 `docs/contracts/brd-party-buffs-v1.md`。
/// </summary>
public static class PartyBuffsClassifier
{
    /// <summary>归类依据的机读值。</summary>
    public static class Reasons
    {
        /// <summary>源 actor 就是本 parse 的诗人。</summary>
        public const string Self = "self";

        /// <summary>源 actor 是另一个玩家职业。</summary>
        public const string PartyMember = "party-member";

        /// <summary>源 actor 不在 `actors.json` 里。</summary>
        public const string NotInActors = "not-in-actors";

        /// <summary>`sourceID` 缺失。</summary>
        public const string MissingSource = "missing-source";

        /// <summary>`subType` 为空或 `Unknown`；v2 没说这个 actor 是不是玩家。</summary>
        public const string SubTypeUnknown = "actor-subtype-unknown";

        /// <summary>`subType == Pet`；v2 不记录宠物归属，不能确认是队友的宠物。</summary>
        public const string PetSource = "pet-source-owner-unknown";

        /// <summary>`subType` 是 NPC / Boss / LimitBreak 等非玩家类型。</summary>
        public const string NonPartySubType = "non-party-subtype";

        /// <summary>与诗人同名但 actor id 不同；可能是同一玩家的另一个 actor 条目。</summary>
        public const string SameNameAsBard = "same-name-as-bard";
    }

    /// <summary>`actors.json` 的玩家职业 / 基础职业子类型；不在此表的一律不当作队友。</summary>
    private static readonly string[] PlayerSubTypes =
    [
        "Paladin", "Warrior", "DarkKnight", "Gunbreaker",
        "WhiteMage", "Scholar", "Astrologian", "Sage",
        "Monk", "Dragoon", "Ninja", "Samurai", "Reaper", "Viper",
        "Bard", "Machinist", "Dancer",
        "BlackMage", "Summoner", "RedMage", "Pictomancer", "BlueMage",
        "Gladiator", "Marauder", "Lancer", "Pugilist", "Rogue",
        "Archer", "Thaumaturge", "Arcanist", "Conjurer",
    ];

    /// <summary>`subType` 是否是一个玩家职业 / 基础职业。</summary>
    public static bool IsPlayerSubType(string subType) =>
        subType.Length > 0 && Array.IndexOf(PlayerSubTypes, subType) >= 0;

    /// <summary>目标 actor 是否是队伍成员：`actors.json` 里的玩家职业。</summary>
    public static bool IsPartyTarget(long targetId, int bardActorId, IReadOnlyDictionary<long, BardAxesActor> actors) =>
        targetId == bardActorId
        || (actors.TryGetValue(targetId, out var actor) && IsPlayerSubType(actor.SubType));

    /// <summary>把一个 buff 源 actor 归成诗人 / 队友 / 未知，并给出机读理由。</summary>
    public static PartyBuffSourceClassification ClassifySource(
        long? sourceId,
        int bardActorId,
        string bardActorName,
        IReadOnlyDictionary<long, BardAxesActor> actors)
    {
        ArgumentNullException.ThrowIfNull(actors);

        if (sourceId is not { } id)
            return new PartyBuffSourceClassification(PartyBuffSourceRole.Unknown, Reasons.MissingSource);
        if (id == bardActorId)
            return new PartyBuffSourceClassification(PartyBuffSourceRole.Bard, Reasons.Self);
        if (!actors.TryGetValue(id, out var actor))
            return new PartyBuffSourceClassification(PartyBuffSourceRole.Unknown, Reasons.NotInActors);

        // 同名不同 id 多半是同一玩家的另一条 actor 记录（FFLogs 的 actors 是整份报告的）；
        // 不能确认是不是"另一个队友"，所以不猜，进 unknown。
        if (bardActorName.Length > 0 && string.Equals(actor.Name, bardActorName, StringComparison.Ordinal))
            return new PartyBuffSourceClassification(PartyBuffSourceRole.Unknown, Reasons.SameNameAsBard);

        if (IsPlayerSubType(actor.SubType))
            return new PartyBuffSourceClassification(PartyBuffSourceRole.Teammate, Reasons.PartyMember);
        if (string.Equals(actor.SubType, "Pet", StringComparison.Ordinal))
            return new PartyBuffSourceClassification(PartyBuffSourceRole.Unknown, Reasons.PetSource);
        if (actor.SubType.Length == 0 || string.Equals(actor.SubType, "Unknown", StringComparison.Ordinal))
            return new PartyBuffSourceClassification(PartyBuffSourceRole.Unknown, Reasons.SubTypeUnknown);
        return new PartyBuffSourceClassification(PartyBuffSourceRole.Unknown, Reasons.NonPartySubType);
    }
}
