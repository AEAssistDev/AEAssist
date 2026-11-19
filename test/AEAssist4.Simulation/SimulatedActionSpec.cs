using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

// 模拟环境里的动作类别。与 Contracts 的 `ActionKind` 数值不同也不复用，因为两者管的事不一样：
// 那边是"catalog 怎么声明这个条目"，这边是"世界按哪套复唱规则走"——动作走资源条，道具走普通倒计时。
public enum SimulatedActionKind : byte
{
    Gcd,
    Ogcd,
    Item,
    Potion
}

// 一个动作在模拟环境里的固有属性：复唱多久、几层充能、对谁放、消耗什么、用完挂什么状态。
//
// 它是模拟环境持有的一份技能表，等价于真机上的 Lumina `Action` 表（同一条事实在真机上的来源）：
// 表里的行不随战斗变化，环境按 id 查它，就像真机按 id 查游戏表。所以进世界的是数据不是状态
// （`AGENTS.md` 约定 3）。查不到的 id 一律报不可用——真实环境里"这个技能 CD 好了没"由游戏算，
// 模拟环境里没有游戏数据可查，只能由环境显式持有；"假定就绪"会让等待类规则失去意义（`combat-simulation-dynamics` 第四条）。
//
// 两个 id 的关系：技能表的键是 `ActionId`（也就是提交时真正发出去的那个 id）。`CanonicalId` 是
// catalog 声明的规范 id，两者不同时表示"这个动作在本环境下解析成 `ActionId`"——真实环境里这是等级替换
// （`heavy-shot` 97 在 90 级解析成 `burst-shot` 16495），`Declare` 会据此建一条替换边。
public readonly record struct SimulatedActionSpec(
    // 动作/物品 id，技能表的键。
    uint ActionId,
    // catalog 声明的规范 id；0 表示与 ActionId 相同。不同时建一条 `CanonicalId → ActionId` 的替换边。
    uint CanonicalId,
    // 类别，决定复唱走哪套规则。
    SimulatedActionKind Kind,
    // 单次复唱时长毫秒（一层）。
    float RecastMs,
    // 满充能层数。无充能动作是 1。
    byte Charges,
    // 射程（雅尔姆）。`CheckActionRange` 按它与目标距离比较。
    float RangeYalms,
    // 魔力消耗。`IsResourceSufficient` 只看这一项。
    uint ResourceCost,
    // 单步替换目标 id；0 表示没有替换。多步链由多条规格各自的这一步接起来，世界沿链走到底（防环）。
    // 声明它是无条件替换——相当于真机上 `GetAdjustedActionId` 必然走这一跳；proc 那类条件替换
    // 由场景在需要的时候改声明，世界从不掷骰子（`combat-simulation-dynamics` 的确定性要求）。
    uint ReplacementInto,
    // 咏唱时长毫秒；瞬发是 0（真实事实，不是缺失）。
    long CastMs,
    // 动画锁毫秒；不声明就是 0（瞬间解锁）。
    float AnimationLockMs,
    // 复唱组下标；null 表示"这个动作独占一组"，由 `Declare` 自动分配一个。
    // 共用一个组就是共用复唱计时：所有 GCD 都声明成 `GcdRecastGroup`，与游戏一致。
    ushort? RecastGroup,
    // 学会该动作所需等级。等级是这张表与玩家等级这一个标量算出来的读数，不是随战斗变化的状态：
    // 世界按它算 `IsUnlocked`/`IsLevelEnough`（真机上是 `GetActionStatus(...) != 559`，`MemApiAction.cs:46-49`）。
    // 默认 1 = 任何等级都能用，与引入本字段之前的语义一致。与真实适配器的一处已知分歧（充能上限）：真机的充能上限按等级算（`MemApiAction.cs:202` 报 `GetMaxCharges(GetAdjustedActionId(spellId), PlayerLevel)`），这里一律报 `Charges` 那个常量——`--level=50` 会把满级的充能上限报给读帧的 ACR 作者；今天没有规则读它，影响为零。不实现按等级算充能（那要 Lumina 的 `Action` 表，是物理墙），记在这里免得下次有人把帧上那个数当成"游戏给的"。
    byte Level = 1,
    // 上面那条替换边生效的最低等级；0 = 无条件。旧的那条"声明即必然走这一跳"的无条件替换原样保留
    // （见上面 `ReplacementInto` 的注释——本条只是给它加一道"几级起才生效"的门，那条语义没变）。
    byte ReplacementMinLevel = 0,
    // 可用性前提：全部满足才可用。null = 无前提（绝大多数动作如此，不给它们付列表分配）。
    IReadOnlyList<SimulatedSkillCondition>? Preconditions = null,
    // 提交成功时挂到目标身上的状态：可以多条、每条可以带自己的条件（`Condition` 为 null = 无条件）、
    // 自己的 proc 采样率（`ProcPermille`）、自己的挂载方（`Side`：DoT 挂目标、自身 buff 挂自己）。
    // null = 不挂任何状态（绝大多数动作如此，不给它们付列表分配）。三个动因都是查实的行为：
    // Iron Jaws 要同时刷新毒与风两条 DoT，Apex Arrow 只在灵魂之声 ≥ 80 时授予 Blast Arrow Ready，
    // Burst Shot 按 35% 的概率给鹰眼。
    IReadOnlyList<SimulatedAppliedStatus>? AppliedStatuses = null,
    // 提交成功时对量谱做的变更：可以多条、每条可以带自己的条件（null = 无条件）。
    // null = 这个动作不改量谱（绝大多数动作如此，不给它们付列表分配）；也不用空列表占位——
    // "不改量谱"与"改而不生效"是两件事，读的人不该去分辨一个空集合。
    // 施加顺序：状态 → 量谱效果 → 累积规则，全部在成功路径上、失败路径一个字段都不改。
    IReadOnlyList<SimulatedGaugeEffect>? GaugeEffects = null,
    // 提交成功时从自己身上移除的状态（真机上的"消耗 proc"：辉煌箭吃掉鹰眼、纷乱箭那几发吃掉纷乱箭）。
    // 判定与移除都发生在伤害结算之后——威力/段数取档要看到这一发落下时身上还挂着的那条状态，
    // 先移除再结算会把"纷乱箭的 3 段"算成 1 段。null = 不消耗任何状态（绝大多数动作如此）。
    IReadOnlyList<uint>? ConsumedStatuses = null,
    // 二选一资源按列表优先级消耗首个存在的状态，其余保留；默认仍全部消耗。
    bool ConsumeOnlyFirstAvailableStatus = false)
{
    /// <summary>这个动作的威力（100 级口径）；0 = 不造成伤害（buff/歌/道具）。只用于世界记账与 DoT 快照测试，
    /// 不是 ACR 能读到的事实——ACR 读的是 `ActionStateSnapshot`，那里没有威力。</summary>
    public float Potency { get; init; }
    /// <summary>此战技耗自己的复唱或充能，同时启动和受公共 GCD 限制。</summary>
    public bool UsesAdditionalGlobalCooldown { get; init; }
    /// <summary>
    /// AoE 半径（雅尔姆）；0 = 单体。非 0 时直伤在主目标之外，对圆心（主目标位置）半径内、可选中的其余敌对实体
    /// 各结算一份同样的威力（见 `DealAoeSplash`）。圆形是对扇形/地面圈的统一近似，口径与 AI 估值的
    /// 覆盖数（`BardStateProjector.GreedyCoverage`，半径 5）同一个，两边对"打到几个"才是同一个答案。
    /// </summary>
    public float AoeRadiusYalms { get; init; }
    /// <summary>非零时使用以玩家为原点、朝向主目标的扇形；半径沿用 AoeRadiusYalms。</summary>
    public float AoeConeHalfAngleRadians { get; init; }
    /// <summary>把目标侧状态同时施加到范围内的其余敌人；自身状态仍只施加一次。</summary>
    public bool AoeAppliesTargetStatuses { get; init; }
    /// <summary>GCD：默认 2.5 秒、共享 GCD 复唱组。catalog 里绝大多数 GCD 都是这个形状。</summary>
    public static SimulatedActionSpec Gcd(
        uint actionId,
        uint canonicalId = 0,
        float recastMs = SimulatedActionSpecs.GcdRecastMs,
        float rangeYalms = 25f,
        uint replacementInto = 0,
        ushort? recastGroup = SimulatedActionSpecs.GcdRecastGroup,
        // 读条与动画锁：诗人绝大多数技能是瞬发，所以读条默认 0。
        // 动画锁默认 600ms：真机探针实测全部诗人动作峰值 535~540ms、整段 608~657ms
        // （`WORLD lock`，`docs/world-probe.md`），0.6s 是这一档动作的锁；`0` 会让世界造不出
        // "oGCD 把 GCD 推后 / 锁里不能插"这两条真机行为。需要"锁恒 0"的用例显式声明 0。
        long castMs = 0,
        float animationLockMs = SimulatedActionSpecs.DefaultAnimationLockMs) =>
        new(actionId, canonicalId, SimulatedActionKind.Gcd, recastMs, 1, rangeYalms, 0, replacementInto, castMs,
            animationLockMs, recastGroup);

    /// <summary>oGCD：自带一个独占复唱组（真机上每个能力技有各自的复唱组）。</summary>
    public static SimulatedActionSpec Ogcd(
        uint actionId,
        uint canonicalId = 0,
        float recastMs = SimulatedActionSpecs.OgcdRecastMs,
        float rangeYalms = 25f,
        uint replacementInto = 0,
        long castMs = 0,
        float animationLockMs = SimulatedActionSpecs.DefaultAnimationLockMs) =>
        new(actionId, canonicalId, SimulatedActionKind.Ogcd, recastMs, 1, rangeYalms, 0, replacementInto, castMs,
            animationLockMs, null);

    /// <summary>道具/药水：普通倒计时，没有充能层数。动画锁默认不声明（0 = 瞬间解锁），既有的裸
    /// `Item(...)` 用例保持原语义；共享药 spec（`SimulatedActionSpecs.BardPotion`）显式给 1500ms。</summary>
    public static SimulatedActionSpec Item(
        uint itemId,
        SimulatedActionKind kind = SimulatedActionKind.Potion,
        float recastMs = SimulatedActionSpecs.ItemRecastMs,
        float animationLockMs = 0f) =>
        new(itemId, 0, kind, recastMs, 1, 0, 0, 0, 0, animationLockMs, null);
}

// 模拟环境默认的动作规格集，以及几个"世界与场景要共用同一个数"的常量。
//
// 这份表由环境持有，场景不各声明一份：它就是模拟环境版的 Lumina `Action` 表，世界按 id 查行。
// 它是数据（可换、可覆盖），不是世界的私货——但一份就够，谁要用就查同一份。
public static class SimulatedActionSpecs
{
    // GCD 复唱组下标。真机上 `MemApiAction.GcdCooldownGroup = 58` 是 Action 表的1 基组号，
    // 而 `GetRecastGroup`/`GetRecastGroupDetail` 收的是 0 基下标，所以这个常量是 58 - 1
    // （`Framework/MemApi/MemApiAction.cs:18`、`:86`）。同组的动作共用复唱计时——这是"打完一个 GCD
    // 别的 GCD 也进 CD"这条规则在模拟环境里的唯一落点，别给每个 GCD 各发一个组。
    public const ushort GcdRecastGroup = 57;

    // 诗人 AoE（箭雨/辉煌三连类 GCD 与死亡箭雨）统一按半径 5 的圆结算。真机里有扇形与地面圈之分，这里取与 AI 估值覆盖数
    // （BardStateProjector.AoeCoverageRadiusYalms）同一个数：估值算几个、世界付几个，才是同一个答案。
    public const float BardAoeRadiusYalms = 5f;

    // GCD 单次复唱时长。真机上它由技能速度与动作本身共同决定，模拟环境里没有那份数据，
    // 所以按 2.5 秒这个通用值声明；要验"急速下 GCD 变短"的场景在这里覆盖。
    public const float GcdRecastMs = BardJobFacts.GcdSlotMs;

    // 满级（100）的等级修正：BaseSub=420、Div=2780。真机 1162 技能速度下实测 GCD 2415ms，
    // 与这条公式一致（130*(420-1162)/2780 = -34.7 → 向上取整 -34 → 2500*966/1000 = 2415）。
    // 只对满级成立；低等级没有同一组等级修正，别拿它做跨等级断言。
    public const uint Level100BaseSkillSpeed = 420;
    private const int Level100SpeedDivisor = 2_780;

    /// <summary>按满级技能速度算 GCD 基准时长（毫秒）。<paramref name="skillSpeed"/> 是面板总值，不是加成。</summary>
    public static float GcdMsForSkillSpeed(uint skillSpeed) => SpeedScaledMs(GcdRecastMs, skillSpeed);

    /// <summary>按满级咏唱速度缩放一个读条时长（毫秒）。</summary>
    public static float CastMsForSpellSpeed(float baseCastMs, uint spellSpeed) => SpeedScaledMs(baseCastMs, spellSpeed);

    /// <summary>满级速度公式的公共部分：`base * (1000 + ceil(130*(420-speed)/2780)) / 1000`，向下取整到毫秒。</summary>
    public static float SpeedScaledMs(float baseMs, uint speed)
    {
        var delta = (int)Math.Ceiling(130.0 * (Level100BaseSkillSpeed - (double)speed) / Level100SpeedDivisor);
        return MathF.Floor(baseMs * (1000 + delta) / 1000f);
    }

    // oGCD 与道具的复唱时长：模拟器约定的值，不是从游戏数据抄的。
    // 仓库里没有数据源：Action 表要经 `IDataManager`（模拟环境里是物理墙），两个 ACR 包的 catalog
    // 也只声明 id/种类/目标兼容性，没有复唱时长。判据是"这个值只影响同一次推演里它会不会第二次就绪，
    // 不影响任何规则的正确性"——所以给约定值比编一份"看起来像游戏数据"的假表要好。
    public const float OgcdRecastMs = 60_000;
    public const float ItemRecastMs = 30_000;

    // 诗人动作的动画锁：真机实测峰值 535~540ms、整段 608~657ms，按 0.6s 这一档声明。
    // 它是环境数据而不是场景数据；`Gcd`/`Ogcd` 的默认值就是它，需要"锁恒 0"的用例显式传 0。
    public const float DefaultAnimationLockMs = 600f;

    // ── 药水（4级巧力之宝药，item 49235）的建模：训练器与模拟器两条跑道共用的单一来源 ──────
    //
    // 数据依据（本地国服客户端 sqpack 手工读表 + 外部 wiki 交叉核对；读数附录见
    // `artifacts/reports/potion-runway.md`）：ilvl 770；HQ 灵巧 +10%（上限 541）、NQ +8%（上限 432）；
    // 持续时间 30 秒；状态 49「强化药」；复唱 NQ 300 秒（Item 表 Cooldowns 列 = 300）、HQ 270 秒（HQ 缩短 10%）。
    //
    // 建模口径：世界按 HQ 全套建模——+10% 灵巧不走"主属性 → 伤害"的推导
    //（各来源的系数打架且未经本仓标定），折成一条 ×1.10 的定时增伤（`BardDamageModifiers` 里状态 49 那行）；
    // 复唱同样取 HQ 的 270 秒。×1.10 是建模值不是实测值（真机折算约 +6~8%），敏感性记在报告。
    // 喝药在真机上占手约 1.5 秒——与宿主已有的 `ItemAttemptWindowMs` / `PotionStepBudgetMs`（都是 1500）同一档。
    /// <summary>药水物品 id：4级巧力之宝药（与 `MockMemApiData.DexterityPotionItemId` 同一瓶）。</summary>
    public const uint BardPotionItemId = 49235;
    /// <summary>药水动画锁毫秒：喝药占手 1.5 秒。裸 `Item()` 的默认锁是 0，这一条必须显式声明。</summary>
    public const float BardPotionAnimationLockMs = 1_500f;
    /// <summary>药水复唱毫秒：HQ 口径 4 分 30 秒（NQ 是 5 分钟）。不是 `ItemRecastMs` 的 30 秒约定——
    /// 那条是"没有名字的道具"的通用占位值，这瓶有真机数据。</summary>
    public const float BardPotionRecastMs = 270_000f;
    /// <summary>药水授予的状态 id：49「强化药」（真机 Status 表）。</summary>
    public const uint BardPotionStatusId = 49;
    /// <summary>药水状态时长毫秒：客户端物品说明原文"持续时间：30秒"。</summary>
    public const long BardPotionStatusDurationMs = 30_000;
    /// <summary>药水的增伤倍率：×1.10 定时增伤（把 HQ +10% 灵巧建模成伤害提高；owner 口径）。</summary>
    public const float BardPotionDamageMultiplier = 1.10f;

    /// <summary>共享药 spec 的唯一一份：`TrainingWorld.Create` 与 `BardScenarioController` 都引用它，
    /// 谁都不许再自己拼一条（拼第二条就是"训练/验证两个世界"的起手式）。刻意不进 `BardDefaults`：
    /// 技能表的 tableHash 面只有动作表，药水是道具，走 `SetPotionItemId` 那一路解析。</summary>
    public static SimulatedActionSpec BardPotion { get; } = SimulatedActionSpec.Item(
        BardPotionItemId, recastMs: BardPotionRecastMs, animationLockMs: BardPotionAnimationLockMs) with
    {
        AppliedStatuses = [new SimulatedAppliedStatus(BardPotionStatusId, BardPotionStatusDurationMs, Side: SimulatedStatusSide.Self)]
    };

    // 1-100 替换链上会出现的全部动作 id（现役 `src/AEAssist.ACR.BardAI/Valuation/BardActions.cs` 加上低级形态）。
    // id 抄自那张 catalog 与客户端数据，改客户端版本时跟着重核。
    //
    // 等级、替换链、复唱与充能是查证后人工填上去的数据，不是从 catalog 反推的：那份 catalog 只声明
    // id/种类/目标兼容性/`RequiresReplacementResolution`，没有等级、复唱、时长（`Contracts` 的既定
    // 边界）。它唯一的用处是校验动作集合——凡是排查到的动作，都应在 `Entries` 里找得到对应条目；
    // 找不到就是这份表或那份 catalog 有一处错了。分档规则（多源一致 / 单源 / 约定）与残留不确定项见下面
    // 两段的头注释。
    //
    // 一条替换边只有一个源头：升级形态用 `CanonicalId` 指回低级形态，学会门（`Level`）与替换门
    // （`ReplacementMinLevel`）都写在升级形态上，`Declare` 据此建出 `低级 → 升级` 那条边；低级形态
    // 是一条不带边的普通条目。两边都写会让同一条边有两个可能各自变得不一致的源头。
    //
    // 低级形态必须与升级形态同时进表：`ResolveActionId` 在替换门以下会停在原形态，原形态不在表里，
    // 帧就会把"这个技能你现在有"答成 `NotDeclared`——那不是"还没学会"，是"根本没这东西"。
    //
    // 前提的取材：对着真机客户端说明逐条核过再写，只声明真机上也成立的那些。
    // 真机上没有"能不能放"的门的动作一律不加前提——加了就是无中生有。其余动作不加前提。
    public static IReadOnlyList<SimulatedActionSpec> BardDefaults { get; } =
    [
        // ── GCD（2.5 秒，共享 GCD 组）──────────────────────────────────
        // 等级与替换链：多源一致（真机 trait 驱动，不是 proc，所以由升级形态的 `CanonicalId` 表达）。
        // Heavy Shot Mastery @76、Bite Mastery @64（venomous-bite→caustic-bite 与 windbite→stormbite 同一档）、
        // Wide Volley Mastery @72、Quick Nock Mastery @82。
        // 官方 Job Guide 7.5（"All descriptions are based on action attributes and bonuses
        // attained by level 100"）：Heavy Shot 160 + 20% 鹰眼；Quick Nock 110 + 20% 鹰眼；
        // Burst Shot / Ladonsbite / Caustic Bite / Stormbite / Iron Jaws 各 35% 鹰眼（Bite Mastery II @76 覆盖后三者）。
        // 按真概率采样（`ProcPermille`）：20% = 200‰、35% = 350‰。不用"每第 5 次 / 每第 3 次"
        // 的确定性节拍：它的方差、连击长度与相邻相关都错，而那三样正是策略要应对的。
        SimulatedActionSpec.Gcd(97) with
        {
            Level = 1,
            Potency = 160,
            AppliedStatuses = [new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 200, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)]
        },  // heavy-shot（低级形态：不带边）
        // 直线射击不给鹰眼（官方词条只写"Can only be executed when under the effect of Hawk's Eye or
        // Barrage"）。无条件挂 3861 是错的：低等级段真正的 proc 来源是 Heavy Shot / Quick Nock。
        // 真机上 70 级起它被 `refulgent-arrow` 取代（替换边由 7409 的 `CanonicalId` 建，`resolvedId` 来自真机探针）。
        SimulatedActionSpec.Gcd(98) with { Level = 2, Potency = 200 },  // straight-shot
        // 毒系 DoT 在等级替换的两侧各有自己的状态 id（真机：Venomous Bite 给 124、Caustic Bite 给 1200），
        // 所以下面 100→124 与 7406→1200 是两条不同的事实，不是重复声明——读取方按同族把这两对归并。
        SimulatedActionSpec.Gcd(100) with { Level = 6, Potency = 100, AppliedStatuses = [new SimulatedAppliedStatus(124, BardJobFacts.DotDurationMs, Potency: 15f)] },   // venomous-bite（低级形态：不带边）
        SimulatedActionSpec.Gcd(106) with
        {
            AoeRadiusYalms = BardAoeRadiusYalms,
            Level = 18,
            Potency = 110,
            AppliedStatuses = [new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 200, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)]
        },  // quick-nock（低级形态：不带边）
        SimulatedActionSpec.Gcd(113) with { Level = 30, Potency = 60, AppliedStatuses = [new SimulatedAppliedStatus(129, BardJobFacts.DotDurationMs, Potency: 20f)] },  // windbite（低级形态：不带边）
        // Iron Jaws 只刷新已有的那一条（`RefreshOnly`）：官方词条是"If the target is suffering from a
        // Caustic Bite or Stormbite effect inflicted by you, the effect timer is reset"——已有的续、没有的不铺。
        // 一次声明两条是为了让 `GcdDotRules.IronJawsRefreshDue` 的两条 DoT 同时被续上；
        // 没有 `RefreshOnly` 时，"没 DoT 时打 Iron Jaws"会白送两条 45 秒 DoT，
        // 训练出的策略把它当起手；真机上那一发只有 100 威力。
        // 另加 35% 鹰眼（Bite Mastery II @76）。
        SimulatedActionSpec.Gcd(3560) with
        {
            Level = 56,
            Potency = BardJobFacts.IronJawsBasePotency,
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(1200, BardJobFacts.DotDurationMs, Potency: BardJobFacts.CausticTickPotency, RefreshOnly: true),
                new SimulatedAppliedStatus(1201, BardJobFacts.DotDurationMs, Potency: BardJobFacts.StormTickPotency, RefreshOnly: true),
                new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)
            ]
        },  // iron-jaws
        SimulatedActionSpec.Gcd(7406, canonicalId: 100) with
        {
            Level = 64,
            ReplacementMinLevel = 64,
            Potency = BardJobFacts.CausticBiteBasePotency,
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(1200, BardJobFacts.DotDurationMs, Potency: BardJobFacts.CausticTickPotency),
                new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)
            ]
        },   // caustic-bite ← venomous-bite
        SimulatedActionSpec.Gcd(7407, canonicalId: 113) with
        {
            Level = 64,
            ReplacementMinLevel = 64,
            Potency = BardJobFacts.StormbiteBasePotency,
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(1201, BardJobFacts.DotDurationMs, Potency: BardJobFacts.StormTickPotency),
                new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)
            ]
        },   // stormbite ← windbite
        // 前提：鹰眼或纷乱箭（客户端说明："发动条件：鹰眼或纷乱箭状态中"）。这里不是"锦上添花"：
        // 纷乱箭（`barrage`）的说明就写着它可以让你发动辉煌箭，所以只判鹰眼会让"纷乱箭→辉煌箭"这条
        // 真机联动在模拟器里永远走不到。消耗：优先纷乱箭；没有纷乱箭才吃鹰眼，不能一次双吃。
        // 两者同存时下一发仍可用鹰眼（FFLogs 的移除事件与官方纷乱箭说明一致）。
        SimulatedActionSpec.Gcd(7409, canonicalId: 98) with
        {
            Level = 70,
            ReplacementMinLevel = 70,
            Potency = 280,
            Preconditions = [SimulatedSkillCondition.OwnsAnyStatus(3861, 128)],
            ConsumedStatuses = [128, 3861],
            ConsumeOnlyFirstAvailableStatus = true
        },   // refulgent-arrow ← straight-shot（真机探针的 resolvedId=7409）
        // 前提：鹰眼或纷乱箭（同上；`shadowbite` 的客户端说明与 `refulgent-arrow` 逐字同一条）。
        // 威力：平时 200；纷乱箭状态中 300（`BardPotencyScalings` 里那一档，客户端说明原文）。
        SimulatedActionSpec.Gcd(16494, canonicalId: 36974) with
        {
            AoeRadiusYalms = BardAoeRadiusYalms,
            Level = 72,
            ReplacementMinLevel = 72,
            Potency = 200,
            Preconditions = [SimulatedSkillCondition.OwnsAnyStatus(3861, 128)],
            ConsumedStatuses = [128, 3861],
            ConsumeOnlyFirstAvailableStatus = true
        },   // shadowbite ← wide-volley
        // 鹰眼 proc：真概率 35% 采样（不用"每第 3 次成功提交"近似：均值对，方差与连击长度都错）。不挂这条的话，满级循环里没有任何地方会产生鹰眼——辉煌箭/影噬箭的前提
        // 恒 false，整个 proc 环在模拟器里等于不存在（`--combat-run` 的伤害账会因此少掉最大的一类 GCD）。
        // `Proc: HawksEye` 是脚本路由标签：声明了 `SimulatedProcScript` 时改由脚本决定第几发武器技能后给，
        // 没声明时按 `ProcPermille` 采样；两者互斥，不会双触发。
        SimulatedActionSpec.Gcd(16495, canonicalId: 97) with
        {
            Level = 76,
            ReplacementMinLevel = 76,
            Potency = 220,
            AppliedStatuses = [new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)]
        },   // burst-shot ← heavy-shot
        // 前提：灵魂之声 ≥ 20（`GcdResourceRules` 判 `SoulVoice >= soulVoiceThreshold`，默认阈值就是 20——Apex Arrow
        // 的最低消耗是 20，不是 50）。
        // 效果两件：消耗整条灵魂之声（-100 把读数打到下限，钳制在这里就是"消耗到底"），以及有条件地授予
        // Blast Arrow Ready 2692——真机口径是灵魂之声 ≥ 80 才授予。这是"效果可带条件"的现有唯一消费者。
        SimulatedActionSpec.Gcd(16496) with
        {
            Level = 80,
            Potency = 140,   // 基础档；按灵魂之声取档见 `BardPotencyScalings`（20→140、100→700）
            Preconditions = [SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 20)],
            GaugeEffects = [BardGaugeEffects.AddSoulVoice(-100)],
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(2692, 10_000, Condition: SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 80), Side: SimulatedStatusSide.Self)
            ]
        },  // apex-arrow
        SimulatedActionSpec.Gcd(25783, canonicalId: 106) with
        {
            AoeRadiusYalms = BardAoeRadiusYalms,
            Level = 82,
            ReplacementMinLevel = 82,
            Potency = 140,
            AppliedStatuses = [new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)]
        },  // ladonsbite ← quick-nock（鹰眼 proc 与 burst-shot 同一口径）
        // 前提：Blast Arrow Ready 2692（`GcdResourceRules` 判 proc）。
        // 不给它声明量谱效果：真机上 Blast Arrow 不消耗灵魂之声，但它吃掉 2692——不消耗的话
        // 只要灵魂之声那一条还挂着，循环就能每个 GCD 打一发 700 的 Blast Arrow，直到 10 秒结束。
        SimulatedActionSpec.Gcd(25784) with
        {
            Level = 86,
            Potency = 700,
            Preconditions = [SimulatedSkillCondition.OwnsStatus(2692)],
            ConsumedStatuses = [2692]
        },  // blast-arrow
        SimulatedActionSpec.Gcd(36974) with { Level = 25, Potency = 140, AoeRadiusYalms = BardAoeRadiusYalms },                   // wide-volley（低级形态：不带边）
        // 前提：Resonant Arrow Ready 3862（`GcdBurstRules` 判 proc）。打出去就吃掉 3862：
        // 它是 weaponskill，复唱只有 GCD 那一格；不消耗的话 ACR 会一整个 GCD 接一个地打 640 的共鸣箭。
        SimulatedActionSpec.Gcd(36976) with
        {
            Level = 96,
            Potency = 640,
            Preconditions = [SimulatedSkillCondition.OwnsStatus(3862)],
            ConsumedStatuses = [3862]
        },  // resonant-arrow
        // 前提：Radiant Encore Ready 3863（`GcdBurstRules` 判 proc）。同理，打出去就吃掉 3863。
        SimulatedActionSpec.Gcd(36977) with
        {
            Level = 100,
            Potency = 700,
            Preconditions = [SimulatedSkillCondition.OwnsStatus(3863)],
            ConsumedStatuses = [3863]
        }, // radiant-encore

        // 上面那几条 `OwnsStatus` / `OwnsAnyStatus` 前提（refulgent-arrow 与 shadowbite 的"鹰眼 3861 或
        // 纷乱箭 128"，blast-arrow 2692、resonant-arrow 3862、radiant-encore 3863）由下面那几条技能的
        // `AppliedStatuses` 供给：straight-shot 与 burst-shot/ladonsbite 给 3861、apex-arrow 给 2692、
        // barrage 给 128+3862、radiant-finale 给 3863。
        // 供给断了（有人顺手删掉一条效果）这些前提就重新变成恒 false，而那时没有别的东西会红——
        // 所以两头各有一组断言钉着（`SimulatedBardEffectDataTests`）。
        // 不为了让它变真而编一个状态出来：每一条都对着 `BardActions.cs` 的状态常量与 ACR 的读取点核过。

        // ── oGCD（各自独占复唱组）──────────────────────────────────────
        // 等级：多源一致。复唱与充能：多源一致（真机值），就是下面标了时长的那十一条
        //（raging-strikes 120s、barrage 120s、bloodletter 与 rain-of-death 15s 三层、battle-voice 120s、
        // empyreal-arrow 15s、sidewinder 60s、troubadour 90s、wardens-paean 45s、radiant-finale 110s、
        // heartbreak-shot 15s 三层）。
        //
        // 其余 oGCD 的复唱按官方 Job Guide 7.5 补全：natures-minne 120s、
        // repelling-shot 30s、second-wind 120s、arms-length 120s、head-graze / foot-graze / leg-graze 各 30s、
        // peloton 5s。这些值来自 Job Guide，不是"没有数据源"时的 60 秒约定。
        // 歌的复唱 120s 与 pitch-perfect 的 1000ms 是真机实测值（`use.dur`，`docs/world-probe.md`）。
        // GCD 的 2500ms 是0 技能速度的基准；真机 1162 速度下实测 2415ms——速度→GCD 的模型等
        // `stats` 段与更多等级/速度读数确认后再加，今天不把某个人的速度写死进基准。
        //
        // 状态时长（`AppliedStatuses` 的第二个参数）的口径：查到的按查到值，没查到的一律 30 秒。
        // Raging Strikes 与 Battle Voice 各 20 秒；Resonant Arrow Ready / Radiant Encore Ready 各 30 秒；
        // 真机把 DoT 1200/1201 定为 45 秒、Blast Arrow Ready 2692 改成 10 秒。
        // 这条统一口径不覆盖歌时长（45 秒，见下）与已经查实的复唱。
        // 自身 buff：125 Raging Strikes——爆发档位由"它在身"推出来（`BardBurst.Tier`），窗口靠它才开。
        SimulatedActionSpec.Ogcd(101, recastMs: 120_000) with { Level = 4, AppliedStatuses = [new SimulatedAppliedStatus(125, 20_000, Side: SimulatedStatusSide.Self)] },  // raging-strikes
        // 自身 proc：3862 Resonant Arrow Ready（`GcdBurstRules.ResonantArrowReady` 读它）+ 128 纷乱箭本身。
        // 128 是 `BardBurst.Tier` 读的那一条（有小爆发 tier），也是"下一发单体武器技能打 3 段 /
        // 影噬箭威力 300"的开关（见 `BardHitScalings` / `BardPotencyScalings`）。时长 10 秒是客户端
        // 说明原文（"持续时间：10秒"），不是统一口径那条 30 秒——写错会让整段爆发里都挂着纷乱箭。
        SimulatedActionSpec.Ogcd(107, recastMs: 120_000) with
        {
            Level = 38,
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(128, 10_000, Side: SimulatedStatusSide.Self),
                new SimulatedAppliedStatus(3862, 30_000, Side: SimulatedStatusSide.Self)
            ]
        }, // barrage
        SimulatedActionSpec.Ogcd(110, recastMs: 15_000) with { Level = 12, Charges = 3, RecastGroup = 9, Potency = 130 },   // bloodletter（与 heartbreak-shot / rain-of-death 共用 grp=9）
        SimulatedActionSpec.Ogcd(112, recastMs: 30_000) with { Level = 15 },   // repelling-shot（官方 30s）
        // 歌：效果是设置活动歌，时长 45 秒——`BardSongs.MaxSongLengthMs = 45_000`
        //（歌最长 45 秒）。ACR 的换歌判据按这个上限算窗口
        //（`OgcdSongRules.AdvanceSongCycle`：`SongRemainingMs > MaxSongLengthMs - duration`），
        // 声明别的值会让换歌时机整体错位。歌的复唱是真机实测 120s。
        SimulatedActionSpec.Ogcd(114, recastMs: BardJobFacts.SongCycleMs) with
        {
            Level = 30,
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.MagesBallad, BardJobFacts.SongDurationMs)],
            // 团辅状态 2217（"Damage dealt is increased."）：伤害修正与发动率增益都读它，
            // 换歌时由下一条歌的 `ConsumedStatuses` 把另外两条歌状态清掉。
            AppliedStatuses = [new SimulatedAppliedStatus(2217, BardJobFacts.SongDurationMs, Side: SimulatedStatusSide.Self)],
            ConsumedStatuses = [2216, 2218]
        },   // mages-ballad（真机复唱 120s）
        SimulatedActionSpec.Ogcd(116, recastMs: BardJobFacts.SongCycleMs) with
        {
            Level = 40,
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.ArmysPaeon, BardJobFacts.SongDurationMs)],
            AppliedStatuses = [new SimulatedAppliedStatus(2218, BardJobFacts.SongDurationMs, Side: SimulatedStatusSide.Self)],
            ConsumedStatuses = [2216, 2217]
        },    // armys-paeon（真机复唱 120s）
        // 不在替换链上：92 级只升级 bloodletter（Enhanced Bloodletter 只加充能层数），rain-of-death
        // 一直是它自己。`BardActions.cs` 给它标 `RequiresReplacementResolution` 只是"宿主侧要走
        // `GetAdjustedActionId`"的提示，不等于它有等级升级边。
        SimulatedActionSpec.Ogcd(117, recastMs: 15_000) with { Level = 45, Charges = 3, RecastGroup = 9, Potency = 100, AoeRadiusYalms = BardAoeRadiusYalms },   // rain-of-death（与失血箭/碎心箭共用 grp=9）
        // 自身 buff：141 Battle Voice——Radiant Finale 的顺序判断读它。
        SimulatedActionSpec.Ogcd(118, recastMs: 120_000) with { Level = 50, AppliedStatuses = [new SimulatedAppliedStatus(141, 20_000, Side: SimulatedStatusSide.Self)] }, // battle-voice
        // 九天连箭：等级 ≥68 时，若自身有歌，额外给 1 层诗心（客户端说明原文）。条件化效果，
        // 没有歌时这一条不发生；贤者段它加不了层（上限 0），但真机上它同样会触发 7.5 秒减复唱——
        // 那一半今天没有声明入口，记在 `test/AEAssist4.Simulation/AGENTS.md`。
        SimulatedActionSpec.Ogcd(3558, recastMs: 15_000) with { Level = 54, Potency = 260, GaugeEffects = [BardGaugeEffects.AddRepertoire(+1) with { Condition = SimulatedSkillCondition.SongActive() }] }, // empyreal-arrow
        SimulatedActionSpec.Ogcd(3559, recastMs: BardJobFacts.SongCycleMs) with
        {
            Level = 52,
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.WanderersMinuet, BardJobFacts.SongDurationMs)],
            AppliedStatuses = [new SimulatedAppliedStatus(2216, BardJobFacts.SongDurationMs, Side: SimulatedStatusSide.Self)],
            ConsumedStatuses = [2217, 2218]
        }, // wanderers-minuet（真机复唱 120s）
        SimulatedActionSpec.Ogcd(3561, recastMs: 45_000) with { Level = 35 }, // wardens-paean
        SimulatedActionSpec.Ogcd(3562, recastMs: 60_000) with { Level = 60, Potency = 400 }, // sidewinder
        // 复唱是真机实测 1000ms（不是 60s 约定）；Pitch Perfect 的可用性由诗心/歌决定，复唱只挡连发。
        // 它消耗全部 Repertoire（官方词条 "Consumes all Repertoire"），没有层数时不可用；-4 是
        // 技能表的"最多 4 层"口径，模型按上界钳住。消耗后 GCD 的 4%/层加速随之消失。
        SimulatedActionSpec.Ogcd(7404, recastMs: 1_000) with
        {
            Level = 52,
            Potency = 220,   // 2 档；1/3 档是 100/360，按诗心取档见 `BardPotencyScalings`
            Preconditions =
            [
                SimulatedSkillCondition.ActiveSongIs(BardSong.WanderersMinuet),
                SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 1)
            ],
            GaugeEffects = [BardGaugeEffects.AddRepertoire(-4)]
        },  // pitch-perfect
        SimulatedActionSpec.Ogcd(7405, recastMs: 90_000) with { Level = 62 }, // troubadour
        SimulatedActionSpec.Ogcd(7408, recastMs: 120_000) with { Level = 66 },  // natures-minne（官方 120s）
        SimulatedActionSpec.Ogcd(7541, recastMs: 120_000) with { Level = 8 },   // second-wind（官方 120s）
        SimulatedActionSpec.Ogcd(7548, recastMs: 120_000) with { Level = 32 },  // arms-length（官方 120s）
        SimulatedActionSpec.Ogcd(7551, recastMs: 30_000) with { Level = 24 },   // head-graze（官方 30s）
        SimulatedActionSpec.Ogcd(7553, recastMs: 30_000) with { Level = 10 },   // foot-graze（官方 30s）
        SimulatedActionSpec.Ogcd(7554, recastMs: 30_000) with { Level = 6 },    // leg-graze（官方 30s）
        SimulatedActionSpec.Ogcd(7557, recastMs: 5_000) with { Level = 20 },   // peloton（官方 5s）
        // 光明神的最终乐章：按尾声种类数给团辅（2%/4%/6%）、并清空全部尾声。
        //   1. 前提"至少 1 种尾声"是真机发动条件；尾声由唱歌累积（`BardGaugeModel.Apply` 的 SetSong）。
        //   2. `ClearCodas` 必须在状态施加之前：2964/3863 的层数要读清除之前那份快照（`castGauge`）。
        //   3. 2964 是真正的"伤害提高"状态（客户端状态表：Radiant Finale / Damage dealt is increased），
        //      层数 = 尾声种类数，伤害倍率在 `BardDamageModifiers` 里按 1 + 2%×层数 算。
        //   4. 3863 的层数同样是尾声种类数，返场余音的威力按它取 700/800/1100（`BardPotencyScalings`）。
        SimulatedActionSpec.Ogcd(25785, recastMs: 110_000) with
        {
            Level = 90,
            Preconditions = [SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.CodaCount, 1)],
            GaugeEffects = [BardGaugeEffects.ClearCodas()],
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(2964, 20_000, Side: SimulatedStatusSide.Self,
                    StacksFromGauge: SimulatedGaugeField.CodaCount),
                new SimulatedAppliedStatus(3863, 30_000, Side: SimulatedStatusSide.Self,
                    StacksFromGauge: SimulatedGaugeField.CodaCount)
            ]
        },  // radiant-finale
        // Bloodletter Mastery @92：bloodletter 解析成 heartbreak-shot，充能跟过来（三层）。
        SimulatedActionSpec.Ogcd(36975, canonicalId: 110, recastMs: 15_000) with { Level = 92, ReplacementMinLevel = 92, Charges = 3, RecastGroup = 9, Potency = 180 }  // heartbreak-shot ← bloodletter（共用 grp=9）
    ];

    // 诗人的量谱累积规则：没有按 GCD 的规则。
    //
    // 官方 Job Guide 7.5 特性原文（Soul Voice @80）："Increases Soul Voice Gauge by 5 each time
    // Repertoire is granted."——灵魂之声跟着诗心走，不是跟着 GCD 走。诗心由三处产生：歌自己的
    // 3 秒计时器（`BardGaugeModel.AdvanceTime` / `JudgeRepertoire`）、九天连箭的 +1 层（`AddRepertoire` 效果）、
    // 以及它们换来的诗心层数；三处都在 `BardGaugeModel.GrantRepertoire` 里顺带 +5 灵魂之声。
    // 不要加"歌生效期间每 GCD +5"这类近似规则：它会叠在模型上，把灵魂之声双记一份。
    public static IReadOnlyList<SimulatedGaugeRule> BardGaugeRules { get; } = [];

    // 诗人增伤：Raging Strikes 125 = +15%；Radiant Finale 2964 = +2%/层尾声（1 种 2%、3 种 6%）；
    // 贤者的叙事谣 2217 = +1%（客户端说明原文"令自身及周围50米内的队员攻击伤害提高1%"）；
    // 药水 49「强化药」= ×1.10（建模值；数据依据见 `BardPotion` 那段注释）。
    // Battle Voice 141 给的是直击发动率，不是伤害倍率——它在 `BardRateModifiers` 里。
    //
    // `PartyWide` 的口径：只有猛者强击与药水是自身增益。战斗之声、光明神的最终乐章、三首战歌在真机上
    // 都是给队伍的（客户端说明里写着"令自身及周围 50 米内的队员…"），所以它们对 `SimulatedPartySpec`
    // 那份队友伤害同样生效。标错的症状是"团辅不值钱"，而不是任何一条断言会红。
    // 药水那行不带 `PartyWide`：它与猛者强击走同一条自身 buff 路径——只进自己的 `TotalExpectedDamage`
    // 账，不进 `PartyBuffDamage`（队友不喝你这瓶药）。
    public static IReadOnlyList<SimulatedDamageModifier> BardDamageModifiers { get; } =
    [
        new(125, SimulatedDamageSide.Player, 1.15f),
        new(2964, SimulatedDamageSide.Player, 1f, PerStackBonus: 0.02f, PartyWide: true),
        new(2217, SimulatedDamageSide.Player, 1.01f, PartyWide: true),
        new(BardPotionStatusId, SimulatedDamageSide.Player, BardPotionDamageMultiplier)
    ];

    // 发动率增益（客户端说明原文）：
    //   放浪神的小步舞曲 2216：暴击发动率 +2%；
    //   军神的赞美歌 2218：直击发动率 +3%；
    //   战斗之声 141：直击发动率 +20%。
    // 三首歌的团辅在真机上是挂在队友身上的状态，模拟器把它们也挂在自己身上（唱歌时施加、换歌时清掉），
    // 所以这里读的是状态——与真机同一套判据。三条都是团辅（`PartyWide`）。
    public static IReadOnlyList<SimulatedRateModifier> BardRateModifiers { get; } =
    [
        new(SimulatedSkillCondition.OwnsStatus(2216), CriticalHitRateBonus: 0.02, PartyWide: true),
        new(SimulatedSkillCondition.OwnsStatus(2218), DirectHitRateBonus: 0.03, PartyWide: true),
        new(SimulatedSkillCondition.OwnsStatus(141), DirectHitRateBonus: 0.20, PartyWide: true)
    ];

    // 分段威力（100 级口径，来源：客户端宏里的 <if> 分支与职业说明）：
    //   Pitch Perfect：诗心 1/2/3 档 → 100/220/360；
    //   Shadowbite：平时 200，纷乱箭状态中 300；Wide Volley：平时 140，纷乱箭中 220（客户端说明原文）；
    //   Radiant Encore：按 3863 的层数（尾声种类数）700/800/1100。
    // 绝峰箭不在这里：它每一点灵魂之声都涨，用线性形式（`BardLinearPotencyScalings`）才准。
    // 档必须从高到低声明：世界取第一个成立的条件，顺序写反会永远命中低档。
    public static IReadOnlyList<SimulatedPotencyScaling> BardPotencyScalings { get; } =
    [
        new(7404,
        [
            new(SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 3), 360),
            new(SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 2), 220),
            new(SimulatedSkillCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 1), 100)
        ]),
        new(16494, [new(SimulatedSkillCondition.OwnsStatus(128), 300)]),
        new(36974, [new(SimulatedSkillCondition.OwnsStatus(128), 220)]),
        // 光明神的返场余音：按发动光明神的最终乐章时消耗的尾声种类数取档（客户端说明原文 700/800/1100）。
        // 层数写在 3863（Radiant Encore Ready）上，所以这里读的是"那一发留下的层数"，不是当前尾声。
        new(36977,
        [
            new(SimulatedSkillCondition.OwnsStatusWithStacks(3863, 3), 1100),
            new(SimulatedSkillCondition.OwnsStatusWithStacks(3863, 2), 800),
            new(SimulatedSkillCondition.OwnsStatusWithStacks(3863, 1), 700)
        ])
    ];

    // 线性分段威力：绝峰箭 灵魂之声 20→140，每 +1 点 +7，100→700（客户端说明原文）。
    public static IReadOnlyList<SimulatedLinearPotencyScaling> BardLinearPotencyScalings { get; } =
    [
        new(16496, SimulatedGaugeField.SoulVoice, FieldBase: 20, PotencyAtBase: 140, PotencyPerPoint: 7)
    ];

    // 分段段数：真机上 纷乱箭（128）让下一发单体武器技能打 3 段（客户端说明："发动时造成3次伤害"）。
    // 只对"直线射击/辉煌箭"那一对成立；AoE 的影噬箭/百首龙牙箭在纷乱箭下是威力变 300/220，不是 3 段
    // （见上面的 `BardPotencyScalings`）——把这两条混成一条会让群怪循环凭空多出两倍段数。
    // 98 是 70 级以下的形态（未建替换边），7409 是 70 级以上的形态；两条都声明，低等级那一侧才成立。
    public static IReadOnlyList<SimulatedHitScaling> BardHitScalings { get; } =
    [
        new(98, [new(SimulatedSkillCondition.OwnsStatus(128), 3)]),
        new(7409, [new(SimulatedSkillCondition.OwnsStatus(128), 3)])
    ];

    // catalog key → 技能表里的动作 id。
    //
    // 两边是两份独立的声明：key 由 ACR 包的 catalog 声明（`BardActions.Entries`），id 在这张环境持有的表里。
    // 真机上它们是同一行数据表的两列，模拟环境里没有那张表可查，所以这份对应关系只能手写——而手写就会漂。
    // 提供这条查找的用处是让"漂了"变成一次断言而不是一次静默：`--combat-run` 的起手逐条问"这个 rotation
    // 声明的 key 在技能表里找得到吗"，找不到就当场红（否则那个动作在模拟器里永远打不出去，而失败消息
    // 只会说"GCD lane 一个动作都没成功提交过"）。
    //
    // 药水的值是 null 而不是 0：它的 catalog 条目 `CanonicalId` 声明成 0（"物品 id 由宿主按用户配置
    // 解析"），所以这张表里没有一个固定的动作 id 可写；模拟器替用户挑的那瓶由场景声明（`PotionSpec`）。
    // null 与 0 是两件事——"这条 key 没有固定 id" vs "根本没这条 key"——分开报，别把前者写成后者：
    // 起手检查拿到 0 会说"key 表漏了这一条"，而真相是那一类动作本来就不该在这张表里。
    //
    // 键抄自 `src/AEAssist.ACR.BardAI/Valuation/BardActions.cs` 的 `ActionCatalogKey`，低级形态的键按客户端数据补，改版本时跟着重核。
    private static readonly Dictionary<string, uint?> BardActionIdsByKey = new(StringComparer.Ordinal)
    {
        ["heavy-shot"] = 97, ["straight-shot"] = 98, ["venomous-bite"] = 100, ["raging-strikes"] = 101,
        ["quick-nock"] = 106, ["barrage"] = 107, ["bloodletter"] = 110, ["repelling-shot"] = 112,
        ["windbite"] = 113, ["mages-ballad"] = 114, ["armys-paeon"] = 116, ["rain-of-death"] = 117,
        ["battle-voice"] = 118, ["empyreal-arrow"] = 3558, ["wanderers-minuet"] = 3559, ["iron-jaws"] = 3560,
        ["wardens-paean"] = 3561, ["sidewinder"] = 3562, ["pitch-perfect"] = 7404, ["troubadour"] = 7405,
        ["caustic-bite"] = 7406, ["stormbite"] = 7407, ["natures-minne"] = 7408, ["refulgent-arrow"] = 7409,
        ["second-wind"] = 7541, ["arms-length"] = 7548, ["head-graze"] = 7551, ["foot-graze"] = 7553,
        ["leg-graze"] = 7554, ["peloton"] = 7557, ["shadowbite"] = 16494, ["burst-shot"] = 16495,
        ["apex-arrow"] = 16496, ["ladonsbite"] = 25783, ["blast-arrow"] = 25784, ["radiant-finale"] = 25785,
        ["wide-volley"] = 36974, ["heartbreak-shot"] = 36975, ["resonant-arrow"] = 36976, ["radiant-encore"] = 36977,
        // 药水：catalog key 在，但没有固定动作 id（见上面的注释）。
        ["potion"] = null
    };

    /// <summary>
    /// catalog key 对应的动作 id；这条 key 没有固定 id 时返回 <c>null</c>，没有这条 key 时返回 <c>false</c>。
    /// 两者是不同的事实：前者是"这类动作的 id 由宿主解析"（今天只有药水），后者是漏配。
    /// </summary>
    public static bool TryGetBardActionId(string key, out uint actionId)
    {
        actionId = 0;
        if (!BardActionIdsByKey.TryGetValue(key, out var mapped))
            return false;
        actionId = mapped ?? 0u;
        return true;
    }

    /// <summary>动作 id 反向查 catalog key；表外 id 返回 false。facts 导出的只读查询。</summary>
    public static bool TryGetBardActionKey(uint actionId, out string key)
    {
        foreach (var pair in BardActionIdsByKey)
        {
            if (pair.Value == actionId)
            {
                key = pair.Key;
                return true;
            }
        }

        key = string.Empty;
        return false;
    }

    /// <summary>这张表里有几个 key（供"有没有漏配"这类核对用，不必让调用方去数常量）。</summary>
    public static int BardActionKeyCount => BardActionIdsByKey.Count;
}


