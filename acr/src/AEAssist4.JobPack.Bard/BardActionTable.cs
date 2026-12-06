using System.Collections.Frozen;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.JobPack.Bard;

// 诗人的动作规格集，以及几个"世界与场景共用同一个数"的常量。
// 这份表相当于诗人版的 Lumina `Action` 表：世界按 id 查行，场景不各声明一份。
public static class BardActionTable
{
    /// <summary>世界侧读取的动作表，与 <see cref="BardDefaults"/> 是同一份。</summary>
    public static IReadOnlyList<SimulatedActionSpec> Actions => BardDefaults;

    // GCD 复唱组下标。真机 `MemApiAction.GcdCooldownGroup = 58` 是 Action 表的 1 基组号，
    // 而 `GetRecastGroup` 收 0 基下标，所以这里是 58 - 1（`Framework/MemApi/MemApiAction.cs:18`、`:86`）。
    // 同组共用复唱计时——"打完一个 GCD 别的 GCD 也进 CD"的唯一落点，别给每个 GCD 各发一个组。
    public const ushort GcdRecastGroup = SimulatedActionTiming.GcdRecastGroup;

    // 诗人 AoE 统一按半径 5 的圆结算，与 AI 估值覆盖数（`BardStateProjector.AoeCoverageRadiusYalms`）取同一个数：
    // 估值算几个、世界付几个，才是同一个答案。
    public const float BardAoeRadiusYalms = 5f;

    // GCD 单次复唱时长。真机由技能速度与动作共同决定，模拟环境没有那份数据，所以声明 2.5 秒这个通用值。
    public const float GcdRecastMs = SimulatedActionTiming.GcdRecastMs;

    // 满级（100）速度公式的等级修正基数（BaseSub=420、Div=2780），换算见 `SimulatedActionTiming`。
    // 只对满级成立；低等级没有同一组等级修正，别拿它做跨等级断言。
    public const uint Level100BaseSkillSpeed = SimulatedActionTiming.Level100BaseSkillSpeed;

    // oGCD 与道具的复唱时长：模拟器约定的值，不是从游戏数据抄的——仓库里没有数据源
    //（Action 表要经 `IDataManager`，模拟环境里是物理墙）。判据是"它只影响同一次推演里会不会第二次就绪"。
    public const float OgcdRecastMs = SimulatedActionTiming.OgcdRecastMs;
    public const float ItemRecastMs = SimulatedActionTiming.ItemRecastMs;

    // 诗人动作的动画锁：真机实测峰值 535~540ms、整段 608~657ms，按 0.6s 这一档声明。
    // 它是环境数据；`Gcd`/`Ogcd` 的默认值就是它，需要"锁恒 0"的用例显式传 0。
    public const float DefaultAnimationLockMs = SimulatedActionTiming.DefaultAnimationLockMs;

    // ── 药水（4级巧力之宝药，item 49235）：训练器与模拟器两条跑道共用的单一来源 ─────────────
    //
    // 数据依据（本地国服客户端 sqpack 手工读表 + wiki 交叉核对）：ilvl 770；HQ 灵巧 +10%（上限 541）、
    // NQ +8%；持续 30 秒；状态 49「强化药」；复唱 NQ 300 秒、HQ 270 秒（HQ 缩短 10%）。
    // 世界按 HQ 全套建模：+10% 灵巧不走"主属性 → 伤害"推导，折成 ×1.10 定时增伤（见 `BardDamageModifiers`）。
    // ×1.10 是建模值不是实测值（真机折算约 +6~8%）。喝药占手 1.5 秒。
    /// <summary>药水物品 id：4级巧力之宝药（与 `MockMemApiData.DexterityPotionItemId` 同一瓶）。</summary>
    public const uint BardPotionItemId = 49235;
    /// <summary>药水动画锁毫秒：喝药占手 1.5 秒。裸 `Item()` 的默认锁是 0，这一条必须显式声明。</summary>
    public const float BardPotionAnimationLockMs = 1_500f;
    /// <summary>药水复唱毫秒：HQ 口径 4 分 30 秒（NQ 是 5 分钟）；不是 `ItemRecastMs` 的通用占位值。</summary>
    public const float BardPotionRecastMs = 270_000f;
    /// <summary>药水授予的状态 id：49「强化药」（真机 Status 表）。</summary>
    public const uint BardPotionStatusId = BardJobStatusIds.Potion;
    /// <summary>药水状态时长毫秒：客户端物品说明"持续时间：30秒"。</summary>
    public const long BardPotionStatusDurationMs = 30_000;
    /// <summary>药水的增伤倍率：×1.10 定时增伤（把 HQ +10% 灵巧建模成伤害提高）。</summary>
    public const float BardPotionDamageMultiplier = 1.10f;

    /// <summary>共享药 spec 的唯一一份：`TrainingWorld.Create` 与 `BardScenarioController` 都引用它，不许再拼第二条。
    /// 刻意不进 <see cref="BardDefaults"/>：技能表只放动作，药水是道具，走 `SetPotionItemId` 那一路解析。</summary>
    public static SimulatedActionSpec BardPotion { get; } = SimulatedActionSpec.Item(
        BardPotionItemId, recastMs: BardPotionRecastMs, animationLockMs: BardPotionAnimationLockMs) with
    {
        AppliedStatuses = [new SimulatedAppliedStatus(BardPotionStatusId, BardPotionStatusDurationMs, Side: SimulatedStatusSide.Self)]
    };

    // ── DoT 与本体威力手写源（上游事实，不反向引用下游生成的 BardJobFacts / GeneratedFacts）──
    // `BardDefaults` 是 `facts.json` 与 `Facts.g.cs` 的上游源头；引用下游生成物会形成自引用环。

    /// <summary>烈毒咬箭（Caustic Bite）单跳威力。出处：官方 "DoT 20/跳"。</summary>
    public const float CausticTickPotency = 20f;

    /// <summary>狂风蚀箭（Stormbite）单跳威力。出处：官方 "DoT 25/跳"。</summary>
    public const float StormTickPotency = 25f;

    /// <summary>伶牙俐齿（Iron Jaws）本体威力。出处：官方 100。</summary>
    public const float IronJawsBasePotency = 100f;

    /// <summary>烈毒咬箭本体威力。出处：官方 "初始 150"。</summary>
    public const float CausticBiteBasePotency = 150f;

    /// <summary>狂风蚀箭本体威力。出处：官方 "初始 100"。</summary>
    public const float StormbiteBasePotency = 100f;

    // 1-100 替换链上会出现的全部动作 id（现役 `src/AEAssist.ACR.BardAI/Valuation/BardActions.cs` 加上低级形态），
    // 改客户端版本时跟着重核。等级、替换链、复唱与充能是查证后人工填的，不是从 catalog 反推的
    //（那份 catalog 只声明 id/种类/目标兼容性，没有等级、复唱、时长）。
    //
    // 一条替换边只有一个源头：升级形态用 `CanonicalId` 指回低级形态，学会门与替换门都写在升级形态上。
    // 低级形态必须与升级形态同时进表：停在原形态时若它不在表里，帧会答 `NotDeclared`——
    // 那不是"还没学会"，是"根本没这东西"。
    public static IReadOnlyList<SimulatedActionSpec> BardDefaults { get; } =
    [
        // ── GCD（2.5 秒，共享 GCD 组）──────────────────────────────────
        // 等级与替换链由真机 trait 驱动，用升级形态的 `CanonicalId` 表达。鹰眼按真概率采样
        //（20% = 200‰、35% = 350‰），不用"每第 5 次 / 每第 3 次"的确定性节拍：后者方差、连击长度与
        // 相邻相关都错，而那三样正是策略要应对的。
        SimulatedActionSpec.Gcd(97) with
        {
            Level = 1,
            Potency = 160,
            AppliedStatuses = [new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 200, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)]
        },  // heavy-shot（低级形态：不带边）
        // 直线射击不给鹰眼：词条只写"Can only be executed when under the effect of Hawk's Eye or Barrage"。
        // 70 级起被 `refulgent-arrow` 取代（替换边由 7409 的 `CanonicalId` 建）。
        SimulatedActionSpec.Gcd(98) with { Level = 2, Potency = 200 },  // straight-shot
        // 毒系 DoT 在等级替换两侧各有状态 id（真机：Venomous Bite 给 124、Caustic Bite 给 1200），
        // 所以 100→124 与 7406→1200 是两条事实，不是重复声明。
        SimulatedActionSpec.Gcd(100) with { Level = 6, Potency = 100, AppliedStatuses = [new SimulatedAppliedStatus(124, BardGaugeFacts.DotDurationMs, Potency: 15f)] },   // venomous-bite（低级形态：不带边）
        SimulatedActionSpec.Gcd(106) with
        {
            AoeRadiusYalms = BardAoeRadiusYalms,
            Level = 18,
            Potency = 110,
            AppliedStatuses = [new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 200, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)]
        },  // quick-nock（低级形态：不带边）
        SimulatedActionSpec.Gcd(113) with { Level = 30, Potency = 60, AppliedStatuses = [new SimulatedAppliedStatus(129, BardGaugeFacts.DotDurationMs, Potency: 20f)] },  // windbite（低级形态：不带边）
        // Iron Jaws 只刷新已有的那一条（`RefreshOnly`）：词条是"If the target is suffering from a Caustic Bite
        // or Stormbite effect inflicted by you, the effect timer is reset"——已有的续、没有的不铺。
        // 没有 `RefreshOnly` 时"没 DoT 时打 Iron Jaws"会白送两条 45 秒 DoT，训练出的策略把它当起手。
        SimulatedActionSpec.Gcd(3560) with
        {
            Level = 56,
            Potency = IronJawsBasePotency,
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(1200, BardGaugeFacts.DotDurationMs, Potency: CausticTickPotency, RefreshOnly: true),
                new SimulatedAppliedStatus(1201, BardGaugeFacts.DotDurationMs, Potency: StormTickPotency, RefreshOnly: true),
                new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)
            ]
        },  // iron-jaws
        SimulatedActionSpec.Gcd(7406, canonicalId: 100) with
        {
            Level = 64,
            ReplacementMinLevel = 64,
            Potency = CausticBiteBasePotency,
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(1200, BardGaugeFacts.DotDurationMs, Potency: CausticTickPotency),
                new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)
            ]
        },   // caustic-bite ← venomous-bite
        SimulatedActionSpec.Gcd(7407, canonicalId: 113) with
        {
            Level = 64,
            ReplacementMinLevel = 64,
            Potency = StormbiteBasePotency,
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(1201, BardGaugeFacts.DotDurationMs, Potency: StormTickPotency),
                new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)
            ]
        },   // stormbite ← windbite
        // 前提：鹰眼或纷乱箭（客户端说明"发动条件：鹰眼或纷乱箭状态中"）。只判鹰眼会让
        // "纷乱箭→辉煌箭"这条真机联动在模拟器里永远走不到。消耗优先纷乱箭，没有才吃鹰眼，不能一次双吃。
        SimulatedActionSpec.Gcd(7409, canonicalId: 98) with
        {
            Level = 70,
            ReplacementMinLevel = 70,
            Potency = 280,
            Preconditions = [SimulatedActionCondition.OwnsAnyStatus(3861, 128)],
            ConsumedStatuses = [128, 3861],
            ConsumeOnlyFirstAvailableStatus = true
        },   // refulgent-arrow ← straight-shot（真机探针的 resolvedId=7409）
        // 前提：鹰眼或纷乱箭（同 `refulgent-arrow` 的词条）。威力平时 200，纷乱箭中 300（见 `BardPotencyScalings`）。
        SimulatedActionSpec.Gcd(16494, canonicalId: 36974) with
        {
            AoeRadiusYalms = BardAoeRadiusYalms,
            Level = 72,
            ReplacementMinLevel = 72,
            Potency = 200,
            Preconditions = [SimulatedActionCondition.OwnsAnyStatus(3861, 128)],
            ConsumedStatuses = [128, 3861],
            ConsumeOnlyFirstAvailableStatus = true
        },   // shadowbite ← wide-volley
        // 鹰眼 proc，真概率 35% 采样。不挂这条的话满级循环里没有任何地方产生鹰眼，辉煌箭/影噬箭的前提恒 false，
        // 整个 proc 环在模拟器里等于不存在。`Proc: HawksEye` 是脚本路由标签：声明了 `SimulatedProcScript` 时
        // 改由脚本决定，没声明时按 `ProcPermille` 采样，两者互斥。
        SimulatedActionSpec.Gcd(16495, canonicalId: 97) with
        {
            Level = 76,
            ReplacementMinLevel = 76,
            Potency = 220,
            AppliedStatuses = [new SimulatedAppliedStatus(3861, 30_000, ProcPermille: 350, Side: SimulatedStatusSide.Self, Proc: SimulatedProcKind.HawksEye)]
        },   // burst-shot ← heavy-shot
        // 前提：灵魂之声 ≥ 20（Apex Arrow 的最低消耗是 20，不是 50）。
        // 效果两件：消耗整条灵魂之声（-100 打到下限，钳制即"消耗到底"），以及灵魂之声 ≥ 80 才授予
        // Blast Arrow Ready 2692——"效果可带条件"的现有唯一消费者。
        SimulatedActionSpec.Gcd(16496) with
        {
            Level = 80,
            Potency = 140,   // 基础档；按灵魂之声取档见 `BardPotencyScalings`（20→140、100→700）
            Preconditions = [SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 20)],
            GaugeEffects = [BardGaugeEffects.AddSoulVoice(-100)],
            AppliedStatuses =
            [
                new SimulatedAppliedStatus(2692, 10_000, Condition: SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.SoulVoice, 80), Side: SimulatedStatusSide.Self)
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
        // 前提：Blast Arrow Ready 2692。不给它声明量谱效果，但必须吃掉 2692——否则只要灵魂之声还挂着，
        // 循环就能每个 GCD 打一发 700 的 Blast Arrow，直到 10 秒结束。
        SimulatedActionSpec.Gcd(25784) with
        {
            Level = 86,
            Potency = 700,
            Preconditions = [SimulatedActionCondition.OwnsStatus(2692)],
            ConsumedStatuses = [2692]
        },  // blast-arrow
        SimulatedActionSpec.Gcd(36974) with { Level = 25, Potency = 140, AoeRadiusYalms = BardAoeRadiusYalms },                   // wide-volley（低级形态：不带边）
        // 前提：Resonant Arrow Ready 3862。打出去就吃掉 3862：它是 weaponskill，复唱只有 GCD 那一格，
        // 不消耗的话 ACR 会一整个 GCD 接一个地打 640 的共鸣箭。
        SimulatedActionSpec.Gcd(36976) with
        {
            Level = 96,
            Potency = 640,
            Preconditions = [SimulatedActionCondition.OwnsStatus(3862)],
            ConsumedStatuses = [3862]
        },  // resonant-arrow
        // 前提：Radiant Encore Ready 3863。同理，打出去就吃掉 3863。
        SimulatedActionSpec.Gcd(36977) with
        {
            Level = 100,
            Potency = 700,
            Preconditions = [SimulatedActionCondition.OwnsStatus(3863)],
            ConsumedStatuses = [3863]
        }, // radiant-encore

        // 上面那几条 `OwnsStatus` / `OwnsAnyStatus` 前提由下面技能的 `AppliedStatuses` 供给：
        // straight-shot 与 burst-shot/ladonsbite 给 3861、apex-arrow 给 2692、barrage 给 128+3862、
        // radiant-finale 给 3863。供给断了这些前提就重新变成恒 false，而那时没有别的东西会红，
        // 所以两头各有一组断言钉着（`SimulatedBardEffectDataTests`）。不为让它变真而编一个状态出来。

        // ── oGCD（各自独占复唱组）──────────────────────────────────────
        // 标了时长的条目是真机值；其余按官方 Job Guide 7.5 补全。歌的复唱 120s 与 pitch-perfect 的 1000ms
        // 是真机实测（`use.dur`）。GCD 的 2500ms 是 0 技能速度基准（真机 1162 速度实测 2415ms 是单样本，不进基准）。
        // 状态时长口径：查到的按查到值，没查到的一律 30 秒；不覆盖歌时长（45 秒）与已查实的复唱。
        // 自身 buff：125 Raging Strikes——爆发档位由"它在身"推出来（`BardBurst.Tier`），窗口靠它才开。
        SimulatedActionSpec.Ogcd(101, recastMs: 120_000) with { Level = 4, AppliedStatuses = [new SimulatedAppliedStatus(125, 20_000, Side: SimulatedStatusSide.Self)] },  // raging-strikes
        // 自身 proc：3862 Resonant Arrow Ready + 128 纷乱箭本身。128 是 `BardBurst.Tier` 读的那一条，
        // 也是"下一发单体武器技能打 3 段 / 影噬箭威力 300"的开关（见 `BardHitScalings` / `BardPotencyScalings`）。
        // 128 的 10 秒是词条原文，不是统一口径的 30 秒——写错会让整段爆发里都挂着纷乱箭。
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
        // 歌：效果是设置活动歌，时长 45 秒。ACR 的换歌判据按这个上限算窗口
        //（`OgcdSongRules.AdvanceSongCycle`），声明别的值会让换歌时机整体错位。复唱是真机实测 120s。
        SimulatedActionSpec.Ogcd(114, recastMs: BardGaugeFacts.SongCycleMs) with
        {
            Level = 30,
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.MagesBallad, BardGaugeFacts.SongDurationMs)],
            // 团辅状态 2217：伤害修正与发动率增益都读它；换歌时由下一条歌的 `ConsumedStatuses` 清掉另两条。
            AppliedStatuses = [new SimulatedAppliedStatus(2217, BardGaugeFacts.SongDurationMs, Side: SimulatedStatusSide.Self)],
            ConsumedStatuses = [2216, 2218]
        },   // mages-ballad（真机复唱 120s）
        SimulatedActionSpec.Ogcd(116, recastMs: BardGaugeFacts.SongCycleMs) with
        {
            Level = 40,
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.ArmysPaeon, BardGaugeFacts.SongDurationMs)],
            AppliedStatuses = [new SimulatedAppliedStatus(2218, BardGaugeFacts.SongDurationMs, Side: SimulatedStatusSide.Self)],
            ConsumedStatuses = [2216, 2217]
        },    // armys-paeon（真机复唱 120s）
        // 不在替换链上：92 级只升级 bloodletter（Enhanced Bloodletter 只加充能层数），rain-of-death 一直是它自己。
        // `BardActions.cs` 给它标 `RequiresReplacementResolution` 只是"宿主侧要走 `GetAdjustedActionId`"的提示。
        SimulatedActionSpec.Ogcd(117, recastMs: 15_000) with { Level = 45, Charges = 3, RecastGroup = 9, Potency = 100, AoeRadiusYalms = BardAoeRadiusYalms },   // rain-of-death（共用 grp=9）
        // 自身 buff：141 Battle Voice——Radiant Finale 的顺序判断读它。
        SimulatedActionSpec.Ogcd(118, recastMs: 120_000) with { Level = 50, AppliedStatuses = [new SimulatedAppliedStatus(141, 20_000, Side: SimulatedStatusSide.Self)] }, // battle-voice
        // 九天连箭：等级 ≥68 时，若自身有歌，额外给 1 层诗心（词条原文）。贤者段它加不了层（上限 0），
        // 但真机上它同样会触发 7.5 秒减复唱——那一半今天没有声明入口，记在 `test/AEAssist4.Simulation/AGENTS.md`。
        SimulatedActionSpec.Ogcd(3558, recastMs: 15_000) with { Level = 54, Potency = 260, GaugeEffects = [BardGaugeEffects.AddRepertoire(+1) with { Condition = SimulatedActionCondition.SongActive() }] }, // empyreal-arrow
        SimulatedActionSpec.Ogcd(3559, recastMs: BardGaugeFacts.SongCycleMs) with
        {
            Level = 52,
            GaugeEffects = [BardGaugeEffects.SetSong(BardSong.WanderersMinuet, BardGaugeFacts.SongDurationMs)],
            AppliedStatuses = [new SimulatedAppliedStatus(2216, BardGaugeFacts.SongDurationMs, Side: SimulatedStatusSide.Self)],
            ConsumedStatuses = [2217, 2218]
        }, // wanderers-minuet（真机复唱 120s）
        SimulatedActionSpec.Ogcd(3561, recastMs: 45_000) with { Level = 35 }, // wardens-paean
        SimulatedActionSpec.Ogcd(3562, recastMs: 60_000) with { Level = 60, Potency = 400 }, // sidewinder
        // 复唱是真机实测 1000ms（不是 60s 约定）；可用性由诗心/歌决定，复唱只挡连发。
        // 它消耗全部诗心（-4 是"最多 4 层"口径，模型按上界钳住），消耗后 4%/层的 GCD 加速随之消失。
        SimulatedActionSpec.Ogcd(7404, recastMs: 1_000) with
        {
            Level = 52,
            Potency = 220,   // 2 档；1/3 档是 100/360，按诗心取档见 `BardPotencyScalings`
            Preconditions =
            [
                SimulatedActionCondition.ActiveSongIs((int)BardSong.WanderersMinuet),
                SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 1)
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
        // 光明神的最终乐章：按尾声种类数给团辅（2%/4%/6%）并清空全部尾声。
        // 前提"至少 1 种尾声"是真机发动条件。`ClearCodas` 必须在状态施加之前：2964/3863 的层数要读
        // 清除之前那份快照（`castGauge`）。2964 是真正的"伤害提高"状态，层数 = 尾声种类数，倍率在
        // `BardDamageModifiers` 里按 1 + 2%×层数 算；3863 的层数同样，返场余音按它取 700/800/1100。
        SimulatedActionSpec.Ogcd(25785, recastMs: 110_000) with
        {
            Level = 90,
            Preconditions = [SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.CodaCount, 1)],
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

    // 诗人的量谱累积规则：没有按 GCD 的规则。灵魂之声跟着诗心走——诗心由歌的 3 秒计时器、九天连箭的 +1 层
    // 产生，两处都在 `BardGaugeModel.GrantRepertoire` 里顺带 +5。不要加"歌生效期间每 GCD +5"这类近似：
    // 它会叠在模型上，把灵魂之声双记一份。
    public static IReadOnlyList<SimulatedGaugeRule> BardGaugeRules { get; } = [];

    // 诗人增伤：Raging Strikes 125 = +15%；Radiant Finale 2964 = +2%/层尾声；贤者的叙事谣 2217 = +1%；
    // 药水 49 = ×1.10（建模值）。Battle Voice 141 给的是直击发动率，在 `BardRateModifiers` 里。
    // `PartyWide` 口径：只有猛者强击与药水是自身增益；战斗之声、光明神的最终乐章、三首战歌在真机上给队伍，
    // 所以对队友那份伤害同样生效。标错的症状是"团辅不值钱"，不会有断言变红。
    public static IReadOnlyList<SimulatedDamageModifier> BardDamageModifiers { get; } =
    [
        new(125, SimulatedDamageSide.Player, 1.15f),
        new(2964, SimulatedDamageSide.Player, 1f, PerStackBonus: 0.02f, PartyWide: true),
        new(2217, SimulatedDamageSide.Player, 1.01f, PartyWide: true),
        new(BardPotionStatusId, SimulatedDamageSide.Player, BardPotionDamageMultiplier)
    ];

    // 发动率增益（词条原文）：放浪神 2216 暴击 +2%；军神 2218 直击 +3%；战斗之声 141 直击 +20%。
    // 三首歌的团辅在真机上挂在队友身上，模拟器也挂在自己身上（唱歌时施加、换歌时清掉），
    // 所以这里读状态——与真机同一套判据。三条都是团辅（`PartyWide`）。
    public static IReadOnlyList<SimulatedRateModifier> BardRateModifiers { get; } =
    [
        new(SimulatedActionCondition.OwnsStatus(2216), CriticalHitRateBonus: 0.02, PartyWide: true),
        new(SimulatedActionCondition.OwnsStatus(2218), DirectHitRateBonus: 0.03, PartyWide: true),
        new(SimulatedActionCondition.OwnsStatus(141), DirectHitRateBonus: 0.20, PartyWide: true)
    ];

    // 分段威力（100 级口径）：Pitch Perfect 100/220/360；Shadowbite 200/300；Wide Volley 140/220；
    // Radiant Encore 按 3863 层数 700/800/1100。绝峰箭每点灵魂之声都涨，走线性形式。
    // 档必须从高到低声明：世界取第一个成立的条件，顺序写反会永远命中低档。
    public static IReadOnlyList<SimulatedPotencyScaling> BardPotencyScalings { get; } =
    [
        new(7404,
        [
            new(SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 3), 360),
            new(SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 2), 220),
            new(SimulatedActionCondition.GaugeAtLeast(SimulatedGaugeField.Repertoire, 1), 100)
        ]),
        new(16494, [new(SimulatedActionCondition.OwnsStatus(128), 300)]),
        new(36974, [new(SimulatedActionCondition.OwnsStatus(128), 220)]),
        // 返场余音：按发动最终乐章时消耗的尾声种类数取档，层数写在 3863 上，
        // 所以这里读"那一发留下的层数"，不是当前尾声。
        new(36977,
        [
            new(SimulatedActionCondition.OwnsStatusWithStacks(3863, 3), 1100),
            new(SimulatedActionCondition.OwnsStatusWithStacks(3863, 2), 800),
            new(SimulatedActionCondition.OwnsStatusWithStacks(3863, 1), 700)
        ])
    ];

    // 线性分段威力：绝峰箭 灵魂之声 20→140，每 +1 点 +7，100→700。
    public static IReadOnlyList<SimulatedLinearPotencyScaling> BardLinearPotencyScalings { get; } =
    [
        new(16496, SimulatedGaugeField.SoulVoice, FieldBase: 20, PotencyAtBase: 140, PotencyPerPoint: 7)
    ];

    // 分段段数：真机上纷乱箭（128）让下一发单体武器技能打 3 段。只对直线射击/辉煌箭那一对成立；
    // AoE 的影噬箭/广域齐射在纷乱箭下是威力变 300/220，不是 3 段——混成一条会让群怪循环凭空多两倍段数。
    // 98 是 70 级以下形态、7409 是 70 级以上形态，两条都声明。
    public static IReadOnlyList<SimulatedHitScaling> BardHitScalings { get; } =
    [
        new(98, [new(SimulatedActionCondition.OwnsStatus(128), 3)]),
        new(7409, [new(SimulatedActionCondition.OwnsStatus(128), 3)])
    ];

    // catalog key → 动作 id。两边是两份独立声明：key 由 ACR 包的 catalog 声明（`BardActions.Entries`），
    // id 在这张环境持有的表里——真机上是同一行数据表的两列，模拟环境没有那张表可查。
    // 这条查找让"对不上"变成一次断言而不是静默：`--combat-run` 的起手逐条问"这个 key 找得到吗"。
    //
    // 药水的值是 null 而不是 0：它的 catalog 条目 `CanonicalId` 声明成 0（"物品 id 由宿主按用户配置解析"），
    // 这条 key 没有固定 id。null 与 0 是两件事——"没有固定 id" vs "根本没这条 key"——分开报。
    // 键抄自 `src/AEAssist.ACR.BardAI/Valuation/BardActions.cs` 的 `ActionCatalogKey`，改版本时跟着重核。
    // 药水存 0u（无固定动作 id），对外经 `TryGetActionId` 还原为 null。
    private static readonly FrozenDictionary<string, uint> BardActionIdsByKey = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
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
        // 药水：catalog key 在，但没有固定动作 id（以 0 哨兵表示）。
        ["potion"] = 0
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<uint, string> BardActionKeysById = BardActionIdsByKey
        .Where(pair => pair.Value != 0)
        .ToFrozenDictionary(pair => pair.Value, pair => pair.Key);

    /// <summary>
    /// catalog key 对应的动作 id；这条 key 没有固定 id 时返回 0，没有这条 key 时返回 <c>false</c>。
    /// </summary>
    public static bool TryGetBardActionId(string key, out uint actionId) =>
        BardActionIdsByKey.TryGetValue(key, out actionId);

    /// <summary>动作 id 反向查 catalog key；表外 id 返回 false。facts 导出的只读查询。</summary>
    public static bool TryGetBardActionKey(uint actionId, out string key)
    {
        if (BardActionKeysById.TryGetValue(actionId, out var mapped))
        {
            key = mapped;
            return true;
        }

        key = string.Empty;
        return false;
    }

    /// <summary>
    /// 按 catalog key 取动作 id。key 不在表里返回 <c>false</c>；值为 <c>null</c> 表示 key 在、但没有固定
    /// 动作 id（今天只有药水），也算"查到了"。
    /// </summary>
    public static bool TryGetActionId(string key, out uint? actionId)
    {
        if (BardActionIdsByKey.TryGetValue(key, out var id))
        {
            actionId = id == 0 ? null : id;
            return true;
        }

        actionId = null;
        return false;
    }
}
