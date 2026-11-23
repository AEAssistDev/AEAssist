using AEAssist.ACR.BardAI.Bard;
using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 动作表：下标、catalog、静态事实的唯一出处。**加动作只改这里 + <see cref="BardAction"/> 末尾**；
/// 策略代码按 <see cref="BardAction"/> 分支的地方（期望威力）也必须一起补，否则新动作拿到 0 价值。
/// 100 级形态直接声明成规范 id（不做替换解析）：这个包第一阶段只对满级负责，
/// 声明 heavy-shot 再让宿主走替换链会把"低等级也要能跑"这件没做完的事伪装成做完了。
/// </summary>
public static class BardActions
{
    // 目标兼容性只影响宿主锁定目标的方式，不影响权重。
    private const ActionTargetCompatibility Hostile = ActionTargetCompatibility.Hostile;
    private const ActionTargetCompatibility Self = ActionTargetCompatibility.Self;

    /// <summary>
    /// 逐动作表的**编译期容量**（= <see cref="BardAction"/> 的成员数，28）。
    /// `[InlineArray]` 只认常量，所以这里必须写死；按它开尺寸的内联表也要一起核。
    /// 追加 <see cref="BardAction"/> 成员时这里与上面 `Count` 会分叉——静态构造器**当场抛**，
    /// 而不是让越界的下标悄悄写坏栈上/结构体里的内存。
    /// </summary>
    public const int SlotCapacity = 28;

    /// <summary>动作条数；权重数组按它开尺寸。</summary>
    public static readonly int Count = Enum.GetValues<BardAction>().Length;

    /// <summary>
    /// **被有意排除在决策空间之外**的诗人动作（按规范 id）。
    ///
    /// <para>
    /// 事实表里还有五条诗人 ogcd 不在 <see cref="BardAction"/> 里，这是刻意的，不是漏配：
    /// <list type="bullet">
    /// <item><c>112 repelling-shot</c>（后跃射击）——位移，零威力。</item>
    /// <item><c>7551</c>/<c>7553</c>/<c>7554</c>（伤头/伤脚/伤腿）——打断与减速，25 威力，
    /// 低于任何一发普通 GCD 的 180，且对免疫打断的目标完全无效。</item>
    /// <item><c>7557 peloton</c>——团队加速，零威力，战斗外才有意义。</item>
    /// </list>
    /// 它们都**不产生输出**，进决策空间只会给搜索增加与本职业目标无关的分支（还会挤掉
    /// `PlanCapacity.CandidateActions` 的额度）。所以这里显式登记"我们知道它们存在、且不要它们"，
    /// 而不是让"缺 5 条"在缺口表里长期挂成一个看起来像待修的缺陷。
    /// </para>
    /// <para>
    /// **它们仍留在保真度的 cast 分母里**：`DirectWorldReplay` 对这类 mapped cast 记 <c>skipped</c>
    /// （每场个位数），`FidelityCastLedger` 会按动作 id 逐条说明原因——见
    /// `DirectWorldReplay.IsExecutable`。也就是说"不打它们"不会让 recall 变好看，分母里照样扣着。
    /// </para>
    /// <para>
    /// 若要重新评估（例如某个副本里减速真的能换出一发输出），把它加进 <see cref="Defs"/>
    /// 与 <see cref="BardAction"/> 末尾，同时改 <see cref="SlotCapacity"/>——注意那会改变候选表
    /// 的形状，`BardCandidates` 的缓冲容量要一起改。
    /// </para>
    /// </summary>
    public static readonly uint[] DeliberatelyExcludedActionIds = [112u, 7551u, 7553u, 7554u, 7557u];

    // 枚举成员数 = 内联表容量，且**取值必须是 0..SlotCapacity-1 的稠密整数**（内联表按下标寻址，
    // 显式值 `Foo = 30` 会让 Count 仍等于 28、却写下标 30 越界）。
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
        Gcd(BardAction.BurstShot, "burst-shot", 16495, 220, BardActionTag.Gcd),
        Gcd(BardAction.RefulgentArrow, "refulgent-arrow", 7409, 280, BardActionTag.Gcd | BardActionTag.Proc),
        Gcd(BardAction.CausticBite, "caustic-bite", 7406, BardJobFacts.CausticBiteBasePotency, BardActionTag.Gcd | BardActionTag.Dot),
        Gcd(BardAction.Stormbite, "stormbite", 7407, BardJobFacts.StormbiteBasePotency, BardActionTag.Gcd | BardActionTag.Dot),
        Gcd(BardAction.IronJaws, "iron-jaws", 3560, BardJobFacts.IronJawsBasePotency, BardActionTag.Gcd | BardActionTag.DotRefresh),
        Gcd(BardAction.ApexArrow, "apex-arrow", 16496, 140, BardActionTag.Gcd),
        Gcd(BardAction.BlastArrow, "blast-arrow", 25784, 700, BardActionTag.Gcd | BardActionTag.Proc),
        Gcd(BardAction.ResonantArrow, "resonant-arrow", 36976, 640, BardActionTag.Gcd | BardActionTag.Proc),
        Gcd(BardAction.RadiantEncore, "radiant-encore", 36977, 700, BardActionTag.Gcd | BardActionTag.Proc),
        Gcd(BardAction.Ladonsbite, "ladonsbite", 25783, 140, BardActionTag.Gcd | BardActionTag.Aoe),
        Gcd(BardAction.Shadowbite, "shadowbite", 16494, 200, BardActionTag.Gcd | BardActionTag.Aoe | BardActionTag.Proc),

        Ogcd(BardAction.RagingStrikes, "raging-strikes", 101, 120_000, 1, 0, Self, BardActionTag.BurstBuff | BardActionTag.BurstCooldown),
        Ogcd(BardAction.BattleVoice, "battle-voice", 118, 120_000, 1, 0, Self, BardActionTag.BurstBuff | BardActionTag.BurstCooldown),
        Ogcd(BardAction.RadiantFinale, "radiant-finale", 25785, 110_000, 1, 0, Self, BardActionTag.BurstBuff | BardActionTag.BurstCooldown),
        Ogcd(BardAction.Barrage, "barrage", 107, 120_000, 1, 0, Self, BardActionTag.BurstCooldown),
        Ogcd(BardAction.EmpyrealArrow, "empyreal-arrow", 3558, 15_000, 1, 260, Hostile, BardActionTag.Ogcd),
        Ogcd(BardAction.HeartbreakShot, "heartbreak-shot", 36975, 15_000, 3, 180, Hostile, BardActionTag.Ogcd),
        Ogcd(BardAction.RainOfDeath, "rain-of-death", 117, 15_000, 3, 100, Hostile, BardActionTag.Ogcd | BardActionTag.Aoe),
        Ogcd(BardAction.Sidewinder, "sidewinder", 3562, 60_000, 1, 400, Hostile, BardActionTag.Ogcd),
        Ogcd(BardAction.PitchPerfect, "pitch-perfect", 7404, 1_000, 1, 220, Hostile, BardActionTag.Ogcd),
        // 三首歌是射程 0 的自身技：只在战斗状态可用，不需要敌对目标。
        // 声明 Self 后 DeclaredTarget 把目标锁给玩家，射程判定才是自对自。
        Ogcd(BardAction.WanderersMinuet, "wanderers-minuet", 3559, 120_000, 1, 0, Self, BardActionTag.Song),
        Ogcd(BardAction.MagesBallad, "mages-ballad", 114, 120_000, 1, 0, Self, BardActionTag.Song),
        Ogcd(BardAction.ArmysPaeon, "armys-paeon", 116, 120_000, 1, 0, Self, BardActionTag.Song),
        // 两个"友方"动作按自身声明：第一阶段只对自己用（真机两者都可以指向自己），
        // 声明成 Friendly 会让宿主去锁队友目标，训练器没有"选中队友"这个事实。
        Ogcd(BardAction.Troubadour, "troubadour", 7405, 90_000, 1, 0, Self, BardActionTag.Defensive),
        // 下面三个的复唱**读生成表**：事实表是世界真正读的那份（Job Guide 7.5：
        // Natures Minne 120 s、Second Wind 120 s、Arms Length 120 s）。
        // 若按本地估值写小（90 s / 60 s / 60 s），那些减伤方案在真机上交不出去。
        OgcdFromFacts(BardAction.NaturesMinne, "natures-minne", 7408, 1, 0, Self, BardActionTag.Defensive),
        Ogcd(BardAction.WardensPaean, "wardens-paean", 3561, 45_000, 1, 0, Self, BardActionTag.Defensive),
        OgcdFromFacts(BardAction.SecondWind, "second-wind", 7541, 1, 0, Self, BardActionTag.Defensive),
        OgcdFromFacts(BardAction.ArmsLength, "arms-length", 7548, 1, 0, Self, BardActionTag.Defensive),
    ];

    /// <summary>爆发药的目录键：起手 plan 与稳态的 <see cref="Bard.BardPotionRule"/> 共用这一个。</summary>
    public static readonly ActionCatalogKey PotionKey = new("potion");

    /// <summary>
    /// 起手 plan 里的爆发药。**只给 plan 解析，不进策略决策空间**（<see cref="BardAction"/> 里没有它）：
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
            def.Key, def.Kind, def.CanonicalId, def.Target, RequiresReplacementResolution: false)),
        PotionEntry,
    ];

    /// <summary>包声明的动作目录：策略只能从这张表里选，宿主按它采样可用性。</summary>
    public static readonly ActionCatalog Catalog = new(Entries);

    // 反查表：设置里的禁用清单是**字符串 key**，翻译成本文件里的动作下标。
    // 声明在 `Defs` 之后：静态字段按文本顺序初始化，放前面会先跑这一句、拿到空表。
    private static readonly Dictionary<string, BardAction> ByKey = BuildByKey();

    public static ref readonly BardActionDef Of(BardAction action) => ref Defs[(int)action];

    // 保留内丹的历史分析序号；施放由框架决定，不进入 ACR 动作目录和候选域。
    internal static bool IsRoutineAction(BardAction action) => action != BardAction.SecondWind;

    /// <summary>按 catalog key 反查动作；不认识的 key 返回 false（禁用清单里写了错字不炸循环）。</summary>
    public static bool TryParseKey(string key, out BardAction action) => ByKey.TryGetValue(key, out action);

    /// <summary>按规范动作 id 反查动作；报告与"场景对账"用，不在表里返回 false。</summary>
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

    // 两个工厂只省重复的字段，不藏语义：GCD 的复唱由世界按技能速度另算，这里的 2500 只是声明口径。
    // **lane 标签由工厂补上**：`Select(GcdTag)`/`Select(OgcdTag)` 只按 tag 过滤，调用点漏写一次
    // 就等于那个动作永远不进候选（歌与爆发开关就这么整类消失过一次）。
    private static BardActionDef Gcd(BardAction id, string key, uint canonicalId, float potency, BardActionTag tags) =>
        new(id, new ActionCatalogKey(key), canonicalId, ActionKind.Gcd, Hostile, (float)BardJobFacts.GcdSlotMs, 1, potency,
            tags | BardActionTag.Gcd);

    private static BardActionDef Ogcd(BardAction id, string key, uint canonicalId, float recastMs, byte charges,
        float potency, ActionTargetCompatibility target, BardActionTag tags) =>
        new(id, new ActionCatalogKey(key), canonicalId, ActionKind.Ogcd, target, recastMs, charges, potency,
            tags | BardActionTag.Ogcd);

    /// <summary>
    /// 同上，但复唱与层数**读生成表**（`GeneratedFacts.Actions`，按 action id 对齐）。
    ///
    /// <para>
    /// 为什么这几个动作要走这条路：它们的复唱必须与世界读的 `facts.json` 表同源，两边各写一次必然分叉
    /// （`natures-minne` / `second-wind` / `arms-length` 在生成表里是 120 s，按 Job Guide 7.5 那一边是对的）。
    /// 分叉的后果不是"数字差一点"，而是包以为某个减伤还有 30 秒就好了、世界说还有 60 秒，
    /// 搜索出来的方案在真机上交不出去。
    /// </para>
    /// <para>
    /// 对齐方式：按 <paramref name="canonicalId"/> 在生成表里找。<b>找不到就抛</b>——
    /// 一个"表里没有这个动作"的包不该靠猜一个默认复唱继续跑。
    /// </para>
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

