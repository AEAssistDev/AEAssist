using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Bard;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 动作表：下标、catalog、静态事实的唯一出处。加动作只改这里 + <see cref="BardAction"/> 末尾；
/// 按 <see cref="BardAction"/> 分支的估值（期望威力）也必须一起补，否则新动作拿到 0 价值。
/// 100 级形态直接声明成规范 id，不做替换解析。
/// </summary>
public static class BardActions
{
    // 目标兼容性只影响宿主锁定目标的方式，不影响权重。
    private const ActionTargetCompatibility Hostile = ActionTargetCompatibility.Hostile;
    private const ActionTargetCompatibility Self = ActionTargetCompatibility.Self;

    /// <summary>
    /// 逐动作表的编译期容量（= <see cref="BardAction"/> 成员数，28）。`[InlineArray]` 只认常量，
    /// 所以必须写死；与之分叉时静态构造器当场抛，而不是让越界下标悄悄写坏内存。
    /// </summary>
    public const int SlotCapacity = 28;

    /// <summary>动作条数；权重数组按它开尺寸。</summary>
    public static readonly int Count = Enum.GetValues<BardAction>().Length;

    /// <summary>
    /// 被有意排除在决策空间之外的诗人动作（按规范 id）：后跃射击、伤头/伤脚/伤腿、peloton。
    /// 它们都不产生输出，进决策空间只会挤掉候选额度。它们仍留在保真度的 cast 分母里
    /// （`DirectWorldReplay` 记 <c>skipped</c>，`FidelityCastLedger` 逐条说明原因），
    /// 所以「不打它们」不会让 recall 变好看。要收进来就同时改 <see cref="Defs"/>、<see cref="BardAction"/>
    /// 末尾与 <see cref="SlotCapacity"/>，候选表缓冲容量也要一起改。
    /// </summary>
    public static readonly uint[] DeliberatelyExcludedActionIds =
    [
        BardActionIds.RepellingShot,
        BardActionIds.HeadGraze,
        BardActionIds.FootGraze,
        BardActionIds.LegGraze,
        BardActionIds.Peloton,
    ];

    // 枚举成员数 = 内联表容量，且取值必须是 0..SlotCapacity-1 的稠密整数（内联表按下标寻址）。
    static BardActions()
    {
        var values = Enum.GetValues<BardAction>();
        if (values.Length != SlotCapacity)
            throw new InvalidOperationException(
                $"BardAction has {values.Length} members but BardActions.SlotCapacity is {SlotCapacity}. "
                + "Update SlotCapacity, ActionFloatTable and ActionByteTable together.");
        for (var index = 0; index < values.Length; index++)
        {
            if ((int)values[index] != index)
                throw new InvalidOperationException(
                    $"BardAction.{values[index]} has value {(int)values[index]}; inline action tables index by 0.."
                    + $"{SlotCapacity - 1}, so enum values must stay dense and in declaration order.");
        }
    }

    /// <summary>按 <see cref="BardAction"/> 下标索引的静态定义。</summary>
    public static readonly BardActionDef[] Defs =
    [
        Gcd(BardAction.BurstShot, "burst-shot", BardActionIds.BurstShot, 220, BardActionTag.Gcd),
        Gcd(BardAction.RefulgentArrow, "refulgent-arrow", BardActionIds.RefulgentArrow, 280, BardActionTag.Gcd | BardActionTag.Proc),
        Gcd(BardAction.CausticBite, "caustic-bite", BardActionIds.CausticBite, BardJobFacts.CausticBiteBasePotency, BardActionTag.Gcd | BardActionTag.Dot),
        Gcd(BardAction.Stormbite, "stormbite", BardActionIds.Stormbite, BardJobFacts.StormbiteBasePotency, BardActionTag.Gcd | BardActionTag.Dot),
        Gcd(BardAction.IronJaws, "iron-jaws", BardActionIds.IronJaws, BardJobFacts.IronJawsBasePotency, BardActionTag.Gcd | BardActionTag.DotRefresh),
        Gcd(BardAction.ApexArrow, "apex-arrow", BardActionIds.ApexArrow, 140, BardActionTag.Gcd),
        Gcd(BardAction.BlastArrow, "blast-arrow", BardActionIds.BlastArrow, 700, BardActionTag.Gcd | BardActionTag.Proc),
        Gcd(BardAction.ResonantArrow, "resonant-arrow", BardActionIds.ResonantArrow, 640, BardActionTag.Gcd | BardActionTag.Proc),
        Gcd(BardAction.RadiantEncore, "radiant-encore", BardActionIds.RadiantEncore, 700, BardActionTag.Gcd | BardActionTag.Proc),
        Gcd(BardAction.Ladonsbite, "ladonsbite", BardActionIds.Ladonsbite, 140, BardActionTag.Gcd | BardActionTag.Aoe),
        Gcd(BardAction.Shadowbite, "shadowbite", BardActionIds.Shadowbite, 200, BardActionTag.Gcd | BardActionTag.Aoe | BardActionTag.Proc),

        Ogcd(BardAction.RagingStrikes, "raging-strikes", BardActionIds.RagingStrikes, 120_000, 1, 0, Self, BardActionTag.BurstBuff | BardActionTag.BurstCooldown),
        Ogcd(BardAction.BattleVoice, "battle-voice", BardActionIds.BattleVoice, 120_000, 1, 0, Self, BardActionTag.BurstBuff | BardActionTag.BurstCooldown),
        Ogcd(BardAction.RadiantFinale, "radiant-finale", BardActionIds.RadiantFinale, 110_000, 1, 0, Self, BardActionTag.BurstBuff | BardActionTag.BurstCooldown),
        Ogcd(BardAction.Barrage, "barrage", BardActionIds.Barrage, 120_000, 1, 0, Self, BardActionTag.BurstCooldown),
        Ogcd(BardAction.EmpyrealArrow, "empyreal-arrow", BardActionIds.EmpyrealArrow, 15_000, 1, 260, Hostile, BardActionTag.Ogcd),
        Ogcd(BardAction.HeartbreakShot, "heartbreak-shot", BardActionIds.HeartbreakShot, 15_000, 3, 180, Hostile, BardActionTag.Ogcd),
        Ogcd(BardAction.RainOfDeath, "rain-of-death", BardActionIds.RainOfDeath, 15_000, 3, 100, Hostile, BardActionTag.Ogcd | BardActionTag.Aoe),
        Ogcd(BardAction.Sidewinder, "sidewinder", BardActionIds.Sidewinder, 60_000, 1, 400, Hostile, BardActionTag.Ogcd),
        Ogcd(BardAction.PitchPerfect, "pitch-perfect", BardActionIds.PitchPerfect, 1_000, 1, 220, Hostile, BardActionTag.Ogcd),
        // 三首歌是射程 0 的自身技：声明 Self 后宿主把目标锁给玩家，射程判定才是自对自。
        Ogcd(BardAction.WanderersMinuet, "wanderers-minuet", BardActionIds.WanderersMinuet, 120_000, 1, 0, Self, BardActionTag.Song),
        Ogcd(BardAction.MagesBallad, "mages-ballad", BardActionIds.MagesBallad, 120_000, 1, 0, Self, BardActionTag.Song),
        Ogcd(BardAction.ArmysPaeon, "armys-paeon", BardActionIds.ArmysPaeon, 120_000, 1, 0, Self, BardActionTag.Song),
        // 两个「友方」动作按自身声明：真机两者都可以指向自己，声明成 Friendly 会让宿主去锁队友目标，
        // 而训练器没有「选中队友」这个事实。
        Ogcd(BardAction.Troubadour, "troubadour", BardActionIds.Troubadour, 90_000, 1, 0, Self, BardActionTag.Defensive),
        // 这三个的复唱必须读生成表（Job Guide 7.5 是 120 s）：本地写小会让减伤方案在真机上交不出去。
        OgcdFromFacts(BardAction.NaturesMinne, "natures-minne", BardActionIds.NaturesMinne, 1, 0, Self, BardActionTag.Defensive),
        Ogcd(BardAction.WardensPaean, "wardens-paean", BardActionIds.WardensPaean, 45_000, 1, 0, Self, BardActionTag.Defensive),
        OgcdFromFacts(BardAction.SecondWind, "second-wind", BardActionIds.SecondWind, 1, 0, Self, BardActionTag.Defensive),
        OgcdFromFacts(BardAction.ArmsLength, "arms-length", BardActionIds.ArmsLength, 1, 0, Self, BardActionTag.Defensive),
    ];

    /// <summary>爆发药的目录键：起手 plan 与稳态的 <see cref="Bard.BardPotionRule"/> 共用这一个。</summary>
    public static readonly ActionCatalogKey PotionKey = new("potion");

    /// <summary>
    /// 起手 plan 里的爆发药。只给 plan 解析，不进策略决策空间（<see cref="BardAction"/> 里没有它）：
    /// `CanonicalId = 0` 表示物品 id 由宿主按玩家设置解析；没配药时宿主跳过本步，plan 继续。
    /// </summary>
    private static readonly ActionCatalogEntry PotionEntry = new(
        PotionKey,
        ActionKind.Potion,
        CanonicalId: 0,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    /// <summary>包声明的动作目录条目。起手序列（<see cref="BardAiPlans"/>）按它解析 key → 动作。</summary>
    public static readonly ActionCatalogEntry[] Entries =
    [
        .. Defs.Where(static def => IsRoutineAction(def.Id)).Select(static def => new ActionCatalogEntry(
            def.Key, def.Kind, def.CanonicalId, def.Target, RequiresReplacementResolution: false)
        {
            StartsBurst = (def.Tags & BardActionTag.BurstCooldown) != 0,
            IsOffensiveAoe = DealsAreaDamage(def),
        }),
        PotionEntry,
    ];

    /// <summary>包声明的动作目录：策略只能从这张表里选，宿主按它采样可用性。</summary>
    public static readonly ActionCatalog Catalog = new(Entries);

    internal static readonly ulong OffensiveAoeMask = Defs.Where(DealsAreaDamage)
        .Aggregate(0UL, static (mask, def) => mask | (1UL << (int)def.Id));

    // 伤害类别包含溅射技；估值标签仍按策略原有的命中模型。
    private static bool DealsAreaDamage(BardActionDef def) => (def.Tags & BardActionTag.Aoe) != 0
        || def.Id is BardAction.ApexArrow or BardAction.BlastArrow or BardAction.ResonantArrow
            or BardAction.RadiantEncore or BardAction.PitchPerfect;

    // 反查表：设置里的禁用清单是字符串 key。声明在 Defs 之后——静态字段按文本顺序初始化。
    private static readonly Dictionary<string, BardAction> ByKey = BuildByKey();

    public static ref readonly BardActionDef Of(BardAction action) => ref Defs[(int)action];

    // 内丹由框架按「技能」页调度，不进 ACR 动作目录与候选域。
    internal static bool IsRoutineAction(BardAction action) => action != BardAction.SecondWind;

    /// <summary>按 catalog key 反查动作；不认识的 key 返回 false（禁用清单里写了错字不炸循环）。</summary>
    public static bool TryParseKey(string key, out BardAction action) => ByKey.TryGetValue(key, out action);

    /// <summary>按规范动作 id 反查动作；报告与场景对账用，不在表里返回 false。</summary>
    public static bool TryFindByCanonicalId(uint canonicalId, out BardAction action)
    {
        for (var index = 0; index < Defs.Length; index++)
        {
            if (Defs[index].CanonicalId != canonicalId)
                continue;
            action = (BardAction)index;
            return true;
        }

        action = default;
        return false;
    }

    private static Dictionary<string, BardAction> BuildByKey()
    {
        var map = new Dictionary<string, BardAction>(Defs.Length, StringComparer.Ordinal);
        foreach (ref readonly var def in Defs.AsSpan())
            if (IsRoutineAction(def.Id))
                map[def.Key.Value] = def.Id;
        return map;
    }

    // 工厂只省重复字段，不藏语义：GCD 的复唱由世界按技能速度另算，这里的 2500 只是声明口径。
    // lane 标签由工厂补上——`Select(GcdTag)`/`Select(OgcdTag)` 只按 tag 过滤，调用点漏写就等于整类动作不进候选。
    private static BardActionDef Gcd(BardAction id, string key, uint canonicalId, float potency, BardActionTag tags) =>
        new(id, new ActionCatalogKey(key), canonicalId, ActionKind.Gcd, Hostile, (float)BardJobFacts.GcdSlotMs, 1, potency,
            tags | BardActionTag.Gcd);

    private static BardActionDef Ogcd(BardAction id, string key, uint canonicalId, float recastMs, byte charges,
        float potency, ActionTargetCompatibility target, BardActionTag tags) =>
        new(id, new ActionCatalogKey(key), canonicalId, ActionKind.Ogcd, target, recastMs, charges, potency,
            tags | BardActionTag.Ogcd);

    /// <summary>
    /// 同上，但复唱与层数读生成表（`GeneratedFacts.Actions`）：必须与世界读的 `facts.json` 同源，
    /// 两边各写一次必然分叉。按 <paramref name="canonicalId"/> 对齐，找不到就抛。
    /// </summary>
    private static BardActionDef OgcdFromFacts(BardAction id, string key, uint canonicalId, byte charges,
        float potency, ActionTargetCompatibility target, BardActionTag tags) =>
        new(id, new ActionCatalogKey(key), canonicalId, ActionKind.Ogcd, target,
            RecastOfFacts(canonicalId, key), charges, potency, tags | BardActionTag.Ogcd);

    // 生成表里那个动作的复唱；没有就抛。
    private static float RecastOfFacts(uint canonicalId, string key)
    {
        foreach (var action in GeneratedFacts.Actions)
        {
            if (action.Id == canonicalId)
                return action.RecastMs;
        }

        throw new InvalidOperationException(
            $"GeneratedFacts has no action id {canonicalId} (key '{key}'), so its recast is unknown. "
            + "The facts table and the package catalog must describe the same actions.");
    }
}
