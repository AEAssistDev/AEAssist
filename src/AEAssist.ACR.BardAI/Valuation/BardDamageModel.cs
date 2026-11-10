using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// 玩家侧的**增伤倍率**：把"这一发现在打出去值多少"折成同一个尺度。
/// 为什么需要它：模拟世界与真机同口径——DoT 在**施加/刷新那一刻**锁住增伤倍率（快照），之后每跳都按
/// 那份快照结算，刷新即重拍（`SimulatedCombatWorld.Effects.cs` 的"刷新 = 重拍快照"）。所以"爆发窗内刷
/// DoT"赚不赚，只能拿**当前倍率**与**身上那份快照倍率**比。
/// **只列世界表里真正乘在玩家伤害上的那几条常数**，来源全部在 `test/AEAssist4.Simulation/`：
/// `SimulatedActionSpec.BardDamageModifiers`（125 猛者 / 2964 光明神 / 49 药水）与
/// `SimulatedPartySpec.SupportFactor`（支援窗口）。**改技能表要一起核**：这里多一条或少一条，刷新判定式
/// 就会整体偏一点，而读数上只表现为"窗内刷早/刷晚"，不会报错。
/// 贤者的叙事谣 2217（×1.01）**故意不在表里**：它由本包自己唱的贤者之歌给，两边通常同时带或同时不带，
/// 在比值里约掉。要把它算进 <see cref="CurrentMultiplier"/> 之前，先重做
/// 倍率比的手算——不要只加一行常数。
/// </summary>
public static class BardDamageModel
{
    // 猛者强击（状态 125，20 秒）：`SimulatedActionSpec.cs` 的 `new(125, Player, 1.15f)`。
    private const float RagingStrikesMultiplier = 1.15f;

    // 光明神的最终乐章（状态 2964，20 秒，`PerStackBonus: 0.02f`）：每层尾声 +2%，层数 = 尾声种类数。
    private const float RadiantFinalePerStackBonus = 0.02f;

    // 队友支援窗口：`SimulatedPartySpec.Default` 的 `SupportFactor: 1.15f`，窗口内乘在**玩家自己**的伤害上
    // （相位由 `BardObservation.PartyBuffPhase` 按 `ElapsedMs` 重算，与世界的窗口同相位）。
    private const float PartySupportMultiplier = 1.15f;

    // 爆发药（状态 49「强化药」，30 秒）：`SimulatedActionSpec.BardPotionDamageMultiplier`（1.10，
    // owner 2026-10-21 口径）。**读得到该状态才乘**——真机上药水状态是否可读不由本包决定，
    // 读不到就按 1.0（不猜），见 `BardState.HasPotionBuff`。
    private const float PotionMultiplier = 1.10f;

    // 夹取上下界：世界的表加起来最高是 1.15 × 1.06 × 1.15 × 1.10 ≈ 1.542，2.0 只用来兜住
    // "以后技能表加了新 buff"这类改动，不让倍率无界放大。
    private const float LowerBound = 1f;
    private const float UpperBound = 2f;

    /// <summary>
    /// **面板假设**：裸装 100 级的暴击率 5 %（`SimulatedCombatStats.Level100Base`，`SimulatedCombatStats.cs:36`）。
    /// 真机面板看不到，率增益只能按这一套折算（见 <see cref="BardSongCoverage"/>）。
    /// </summary>
    public const float BaseCriticalHitRate = 0.05f;

    /// <summary>面板假设：暴击伤害倍率 1.4（`SimulatedCombatStats.CriticalHitMultiplier` 的基准值，`:39`）。</summary>
    public const float CriticalHitMultiplier = 1.4f;

    /// <summary>面板假设：直击率 0 %（`SimulatedCombatStats.DirectHitRate` 的基准值，`:42`）。</summary>
    public const float BaseDirectHitRate = 0f;

    /// <summary>直击伤害倍率：**固定 1.25**，直击属性只加发动率（`SimulatedCombatStats.cs:46`）。</summary>
    public const float DirectHitMultiplier = 1.25f;

    // 辉煌箭的基础威力（`SimulatedActionSpec.cs:292`）。纷乱箭那一发打 3 段，于是它开出来的
    // 额外伤害 = (3 − 1) × 280。
    private const float RefulgentArrowPotency = 280f;

    // 纷乱箭让下一发单体武器技能打几段（`SimulatedActionSpec.cs:574-575` 只对 98 / 7409 声明）。
    private const int BarrageHitCount = 3;

    // 两条"施加型" DoT 的本体威力（`SimulatedActionSpec.cs:263` 的 150、`:274` 的 100）。
    // 伶牙俐齿的本体复用 `BardDotValuation.IronJawsBasePotency`（100）。
    private const float CausticBiteBodyPotency = BardJobFacts.CausticBiteBasePotency;
    private const float StormbiteBodyPotency = BardJobFacts.StormbiteBasePotency;

    // ── 团辅的**队伍增量**权重 θ ──────────────────────────────────────────────────────
    //
    // `ObjectiveValue = ExpectedDamage + PartyBuffDamage`（`EpisodeResult.cs:178`），而 `ExpectedDamage` 只算
    // **自己**的伤害。技能表里 `PartyWide` 的只有五条：战斗之声 141、光明神 2964、三首歌
    // 2216/2217/2218（`SimulatedActionSpec.cs:510-521`）；猛者 125 与药水 49 是**自身**，不许乘。
    // 实测依据：`partyBuff` 臂 −25 %（lindwurm 11 648 → 8 573），主因是光明神少交一发。

    /// <summary>
    /// 这一发是否只**经队伍**才把伤害兑现（技能表里 `PartyWide` 的五条：战斗之声 / 光明神 / 三首歌）。
    /// 猛者的 1.15 与药水的 1.10 只作用于玩家自己，不在名单里。
    /// </summary>
    public static bool IsPartyBuffAction(BardAction action) => action is
        BardAction.BattleVoice or BardAction.RadiantFinale
        or BardAction.WanderersMinuet or BardAction.MagesBallad or BardAction.ArmysPaeon;

    /// <summary>
    /// **目标口径的伤害**（`Model` 通道的打分那个数）：自身伤害 + 团辅带给队伍的那一份。
    /// 两条通道**分开**是有代价意识的：把 θ 乘进 `ExpectedDamage` 会让"逐动作世界预言"门
    /// 对五条动作整体偏 +35 %，那道门就再也说不出"模型算错了"——而它是唯一的红/绿判据。
    /// θ 是**唯一一份收益类参数集**里的一维（<see cref="BardTuning.PartyBuffWeight"/>，先验 2.0）：
    /// 只在 `ObjectiveDamage` 这一条通道上生效，`ExpectedDamage` 保持"自身伤害"。
    /// </summary>
    /// <param name="tuning">当次参数集（生产传 <see cref="BardPolicy.Tuning"/>，先验 2.0）。</param>
    public static float ObjectiveDamage(in BardState state, BardAction action, in BardTuning tuning) =>
        ExpectedDamage(in state, action) * PartyBuffFactor(action, in tuning);

    /// <summary>
    /// 目标口径的倍率因子（团辅 = `1 + θ`，其余 = 1）；给"带倍率重算"的调用点用。
    /// </summary>
    public static float PartyBuffFactor(BardAction action, in BardTuning tuning) =>
        IsPartyBuffAction(action) ? 1f + tuning.PartyBuffWeight : 1f;

    /// <summary>
    /// 此刻玩家侧的总增伤倍率（1.0 = 没有任何增伤）。乘完夹到 [1.0, 2.0]。
    /// </summary>
    /// <param name="state">本帧状态事实（buff 剩余、光明神层数、支援窗口、药水状态）。</param>
    public static float CurrentMultiplier(in BardState state)
    {
        var multiplier = 1f;
        if (state.RagingRemainingMs > 0)
            multiplier *= RagingStrikesMultiplier;
        // 层数为 0 时不乘（状态在但没层数 = 读不全，按"没有"处理，不留下一个 1.0 的空乘）。
        if (state.RadiantFinaleRemainingMs > 0 && state.RadiantFinaleStacks > 0)
            multiplier *= 1f + (RadiantFinalePerStackBonus * state.RadiantFinaleStacks);
        if (state.PartyBuffActive)
            multiplier *= PartySupportMultiplier;
        if (state.HasPotionBuff)
            multiplier *= PotionMultiplier;
        return Math.Clamp(multiplier, LowerBound, UpperBound);
    }

    /// <summary>
    /// **定价用的期望倍率**：<see cref="CurrentMultiplier"/> × 发动率因子（暴击 / 直击 / 贤者的 1 %）。
    ///
    /// <para>
    /// <b>为什么必须与 <see cref="CurrentMultiplier"/> 分开。</b>后者是**世界表的增伤乘区**，
    /// 只含真正乘在伤害上的四条常数；DoT 快照（`BardSessionMemory.ProjectDotSnapshots`）锁的就是它，
    /// 而世界在施加那一刻锁的是同一份乘区——两者必须逐位同口径，否则刷新判定整体偏一点。
    /// 战斗之声（直击率 +20 %）与三首歌的率增益改的是**判定概率**，世界把它们锁在
    /// `StatusRuntime` 的另一份快照里，不在 `DamageMultiplierFor` 里。
    /// </para>
    /// <para>
    /// <b>但定价必须按"这一发现在值多少"算</b>：战斗之声挂上之后每一发 GCD 的世界期望伤害真的高 5 %，
    /// 而 `ExpectedDamage` 此前只乘 `CurrentMultiplier` ⇒ 模型说"没变"，可
    /// `ExpectedDamage(BattleVoice)` 又说它值 +5 % 的窗内增量。同一条 buff 在两条通道上算出两个答案，
    /// 这就是 §40.5 记的那处不一致。
    /// </para>
    /// <para>
    /// 率因子的形状与 <see cref="BardRateModifiers.ExpectedFactorAt"/> 同一份算式：
    /// <c>(1 + 暴击率 × 0.4) × (1 + 直击率 × 0.25)</c>，除以裸装基准那一份（1.02），
    /// 于是"没有任何 buff"时返回 1.0。
    /// </para>
    /// </summary>
    /// <param name="state">本帧事实（战斗之声 / 歌 / 增伤三条）。</param>
    public static float ExpectedMultiplier(in BardState state) =>
        Math.Clamp(
            CurrentMultiplier(in state) * SongDamageFactor(in state)
            * RateFactorOf(in state) / BaseRateFactor,
            LowerBound, UpperBound);

    /// <summary>
    /// 歌的**伤害乘区**那一条（贤者 2217 ×1.01）；另外两首改的是发动率，不在这里。
    /// </summary>
    private static float SongDamageFactor(in BardState state) =>
        state.SongRemainingMs > 0 && state.Song == BardSong.MagesBallad
            ? BardDamageModifiers.MagesBalladMultiplier
            : 1f;

    /// <summary>这一刻的绝对暴击 / 直击率（含裸装基准，钳在 0..1），与世界侧 `CurrentHitRates` 同形。</summary>
    private static void RatesOf(in BardState state, out float criticalRate, out float directRate)
    {
        var critical = BaseCriticalHitRate;
        var direct = BaseDirectHitRate;

        // 歌的三条增益只在**还在唱**时成立（到期后状态没了）。
        if (state.SongRemainingMs > 0)
        {
            switch (state.Song)
            {
                // 2216：暴击率 +2 %。
                case BardSong.WanderersMinuet:
                    critical += BardRateModifiers.WanderersMinuetCriticalBonus;
                    break;
                // 2218：直击率 +3 %。
                case BardSong.ArmysPaeon:
                    direct += BardRateModifiers.ArmysPaeonDirectBonus;
                    break;
            }
        }

        // 141：直击率 +20 %（只有玩家自己唱得出来）。
        if (state.BattleVoiceRemainingMs > 0)
            direct += BardRateModifiers.BattleVoiceDirectBonus;

        criticalRate = Math.Clamp(critical, 0f, 1f);
        directRate = Math.Clamp(direct, 0f, 1f);
    }

    /// <summary>这一刻的绝对期望伤害系数（含裸装基准 1.02）。</summary>
    private static float RateFactorOf(in BardState state)
    {
        RatesOf(in state, out var criticalRate, out var directRate);
        return RateFactor(criticalRate, directRate);
    }

    // 一份 (暴击率, 直击率) 下的期望伤害系数，与世界侧 `SimulatedCombatWorld.Damage.cs` 同形。
    private static float RateFactor(float criticalRate, float directRate) =>
        (1f + (criticalRate * (CriticalHitMultiplier - 1f)))
        * (1f + (directRate * (DirectHitMultiplier - 1f)));

    /// <summary>裸装基准下的期望伤害系数（5 % 暴击 ⇒ 1.02），即"一点发动率增益都没有"那一档。</summary>
    private static float BaseRateFactor => RateFactor(BaseCriticalHitRate, BaseDirectHitRate);

    /// <summary>
    /// 战斗之声那一发把窗内每一发的期望伤害抬高多少（相对比例）。
    ///
    /// <para>
    /// **必须按当时的暴击/直击率算，不能写死 0.05**：直击率本来就是 0 时 <c>0.20 × 0.25 = 5 %</c>，
    /// 但军神（2218 +3 %）同时在唱时边际只有 4.96 %，放浪神（暴击 +2 %）在的时候又会不同。
    /// 写死常数会让"同一 buff 两条通道一致"这件事在别的 buff 共存时不再成立，
    /// 而那种偏差只表现为"某一天爆发顺序变了"，没有任何断言指得出来。
    /// </para>
    /// </summary>
    private static float DirectRateWindowGain(in BardState state)
    {
        RatesOf(in state, out var criticalRate, out var directRate);
        var before = RateFactor(criticalRate, directRate);
        var after = RateFactor(
            criticalRate, Math.Clamp(directRate + BardRateModifiers.BattleVoiceDirectBonus, 0f, 1f));
        return before > 0f ? (after / before) - 1f : 0f;
    }

    /// <summary>
    /// **统一价值函数**：这一发动作此刻值多少**伤害单位**（= 威力 × 增伤倍率）。
    /// 单位与世界同口径：`potency × DamageMultiplierFor(target)`（`SimulatedCombatWorld.Damage.cs:139`），
    /// **不含信念 / 暴击 / 直击**——同状态下那三者对所有动作是公共因子，比值里约掉（世界一致性测试
    /// 正是按"同状态下的相对值"比）。
    /// 这是**另一条通道**，不是 `BardObservation.ExpectedPotency` 的替代：后者是等价威力口径（DoT 按倍率
    /// 快照定价）；本函数把库存、快照、proc、窗内增量直接算成伤害。**它不含团辅的队伍增量**：那一份在
    /// <see cref="ObjectiveDamage"/>（乘 `1 + θ`），两条分开的理由见那里。
    /// 统一约定三条：① **每笔价值只在消费者动作上计一次**（纷乱箭只算它开出来的 2 段额外，辉煌箭自己
    /// 在有纷乱箭时算 840；完美音调算 360，放浪神只算那 2 % 暴击率）；② **DoT 按快照语义 + 重挂基线**：
    /// `D = M × 等价威力`，跳数部分是 `tick·[15·M − n·M_old − (15 − n)]/M`——`(15 − n)` 是"反正到期也要
    /// 重挂"的反事实基线；不在场按"重新铺满 15 跳"计价，伶牙俐齿对不在场的 DoT 计 0（`RefreshOnly`）；
    /// ③ **爆发开关按"这一发开启的窗内增量"**，只在那条"窗内打满爆发射击"的排程臂上成立。
    /// </summary>
    /// <param name="action">catalog 里的动作；28 条全部有值（五个防御动作恒 0）。</param>
    public static float ExpectedDamage(in BardState state, BardAction action)
    {
        var schedule = BardWindowSchedule.FromState(in state);
        return ExpectedDamage(in state, action, in schedule);
    }

    /// <summary>
    /// 带**时间表**的重载：四个爆发开关的"窗内增量"按 <paramref name="schedule"/> 算。
    /// **适用面的硬约束**：`0.15·M·G·P` / `0.20·(1.25−1)·M·G·P` / `0.02·Coda·M·G·P` 是"窗内只有 `G` 发
    /// **爆发射击**"这条排程臂上的增量——`G·P` 就是那条臂在窗内的总威力。真实窗里 oGCD 与 DoT 跳也在吃
    /// 这份增伤，所以本式**只作相对定价**：回答"现在交这个开关 vs 不交"，不回答"这一轮爆发能多打多少"。
    /// 一致性测试也只按"窗内 8 发爆发射击"这条臂对齐。
    /// </summary>
    /// <param name="schedule">窗内增量用的时间表（用 <see cref="BardWindowSchedule.FromState"/>）。</param>
    public static float ExpectedDamage(in BardState state, BardAction action, in BardWindowSchedule schedule) =>
        // 默认倍率就是"此刻"，走**定价口径**（含发动率因子）：否则同一条战斗之声在
        // "它自己的窗内增量"与"后续每一发的期望伤害"两条通道上会算出两个答案。
        ExpectedDamageAt(in state, action, in schedule, ExpectedMultiplier(in state));

    /// <summary>
    /// **前瞻入口**：同一条动作在**另一个倍率**下值多少伤害。
    /// 为什么必须是这个函数而不是 `D_now × M_next / M_now`：那个比例只对**纯直伤**成立。三条 DoT 动作的
    /// 伤害含**快照语义**（跳数按身上那份快照结算），换倍率时它跟着变的方式与本体不同；爆发开关的
    /// "窗内增量"还乘着 `schedule.WindowPotency`。让 `D_next` 走同一个 switch、只换倍率，是"同一条动作
    /// 在 `M_next` 下"唯一的机械实现。`D_next == D_now` 当且仅当 `multiplier == CurrentMultiplier(state)`。
    /// </summary>
    /// <param name="multiplier">要代入的玩家侧增伤倍率（`M_next`）。</param>
    public static float ExpectedDamageAtMultiplier(in BardState state, BardAction action, float multiplier) =>
        ExpectedDamageAt(in state, action, BardWindowSchedule.FromState(in state), multiplier);
    // 唯一的伤害实现：`m` 由调用方给（"此刻"或"下一个窗"），其余一个字不差。
    private static float ExpectedDamageAt(
        in BardState state, BardAction action, in BardWindowSchedule schedule, float m)
    {
        // 窗内总威力：G 发 × 每发 P。四个爆发开关的增量都乘它。
        var windowPotency = schedule.WindowPotency;
        // AoE 按实际命中数折算（世界是单目标；> 1 的倍率是模型口径，不在一致性门里，见测试的 Tier D）。
        var hostile = Math.Max(1, state.HostileCount);
        // 目标寿命能覆盖的 DoT 跳数：没有目标寿命证据时是 15。
        var dotTicks = state.CurrentTarget.IsValid
            ? state.CurrentTarget.EstimatedDotTicks
            : BardDotValuation.DotFullTicks;

        return action switch
        {
            // ── 直伤（威力 × M_now）。行号全部指 `test/AEAssist4.Simulation/SimulatedActionSpec.cs` ──
            BardAction.BurstShot => 220f * m,                                   // :312
            // 辉煌箭：280；纷乱箭（状态 128）下这一发打 3 段 → 840（`:289`、`:572-576`）。
            BardAction.RefulgentArrow => (state.HasBarrage ? 280f * BarrageHitCount : RefulgentArrowPotency) * m,
            // ── 三条 DoT 动作：**M × 等价威力**（P2fix 修正 1）───────────────────────────────
            //
            // 口径（45 秒视界、两边**都花一个 GCD 重挂**，差别只在跳数与本体）：
            //
            //     D(IronJaws)      = 100·M + Σ_在场 tick·[15·M − n·M_old − (15 − n)]
            //     D(CausticBite)   = 150·M + 20 ·[15·M − n·M_old − (15 − n)]     （在场时）
            //     D(Stormbite)     = 100·M + 25 ·[15·M − n·M_old − (15 − n)]     （在场时）
            //
            // 老口径少了一条 `−(15 − n)`：它把"到期后还得重挂"算成免费，于是伶牙俐齿恒高于填充
            // （实测模型臂 `iron-jaws 9 → 36` 发、`blast-arrow 3 → 0` 发）。补上之后 `M = M_old` 时
            // 伶牙俐齿恰为 `100·M`（打不过 220 的填充），两条通道在这一点上**一致**了。
            // 不在场仍按"重新铺"：烈毒咬箭 450·M、狂风蚀箭 475·M、伶牙俐齿对不在场那条计 0（`RefreshOnly`）。
            // **不夹 0**：往更好的快照里重拍是负收益（世界同样给负的存量差），见
            // `BardDamageModelTests.DotRefreshGoesNegativeWhenTheSnapshotIsBetter`。
            BardAction.CausticBite => m * DotActionEquivalentPotency(                // :263（本体 150 + 20/跳）
                state.CausticRemainingMs, BardDotValuation.CausticTickPotency,
                CausticBiteBodyPotency, m, state.CausticSnapshotMultiplier, dotTicks),
            BardAction.Stormbite => m * DotActionEquivalentPotency(                  // :274（本体 100 + 25/跳）
                state.StormRemainingMs, BardDotValuation.StormTickPotency,
                StormbiteBodyPotency, m, state.StormSnapshotMultiplier, dotTicks),
            BardAction.IronJaws => m * IronJawsEquivalentPotency(in state, m, dotTicks),
            // 绝峰箭：灵魂之声每点 +7（20 → 140、100 → 700；`:323` 的前提 ≥ 20 与 `:563` 的线性表）。
            BardAction.ApexArrow => Math.Clamp(140f + (7f * (state.SoulVoice - 20)), 140f, 700f) * m,
            BardAction.BlastArrow => 700f * m,                                  // :344
            BardAction.ResonantArrow => 640f * m,                               // :354
            // 返场余音：按 3863 的层数取档（`:362`、`:554-559`）。
            BardAction.RadiantEncore => (state.EncoreStacks >= 3 ? 1_100f
                : state.EncoreStacks == 2 ? 800f : 700f) * m,
            // AoE 两发：按命中数放大（单目标时 140 / 200，与世界的单发逐位相同）。
            // **注意 25783（百首龙牙箭）在世界表里没有 220 档**——`BardPotencyScalings` 只给低级形态 36974
            // 声明了 128 下的 220（`:550-551`）。按真机口径写 220 会与世界一致性门冲突，而改表会让所有既有
            // 读数整体漂，所以按世界表定价、缺口记在这里（要修是另一个包的事）。
            BardAction.Ladonsbite => 140f * m * hostile,                        // :334
            BardAction.Shadowbite => (state.HasBarrage ? 300f : 200f) * m * hostile, // :299、`:550`

            // ── 爆发开关：这一发开启的窗内增量（已在窗内 = 0：窗已经付过钱，再交不会加伤害）──
            // 猛者：把倍率抬 15 %，窗内 G·P 的伤害都吃它（状态 125，`:396`）。
            BardAction.RagingStrikes => state.RagingRemainingMs > 0
                ? 0f
                : (RagingStrikesMultiplier - 1f) * m * windowPotency,
            // 战斗之声：直击率 +20 %（状态 141，`:437`、`:533`）。增量按**当时的暴击/直击率**算，
            // 不写死 0.05——军神（+3 % 直击）同时在唱时边际只有 4.96 %（见 `DirectRateWindowGain`）。
            BardAction.BattleVoice => state.BattleVoiceRemainingMs > 0
                ? 0f
                : DirectRateWindowGain(in state) * m * windowPotency,
            // 光明神：每层尾声 +2 %（状态 2964，`:479`、`:518`）；尾声 0 时开不了（`:482` 的前提），值 0。
            // **不把 3863（返场余音）算进来**：那份价值在 `RadiantEncore` 自己头上（每笔价值只计一次）。
            BardAction.RadiantFinale => state.RadiantFinaleRemainingMs > 0 || state.CodaCount <= 0
                ? 0f
                : RadiantFinalePerStackBonus * state.CodaCount * m * windowPotency,
            // 纷乱箭：让下一发单体武器技能变成 3 段（状态 128，`:401`），额外 = 2 段 × 280。
            // 已在身上 = 0（不叠）。**3862（共鸣箭）的价值不在它头上**，在 `ResonantArrow` 那里。
            BardAction.Barrage => state.HasBarrage
                ? 0f
                : (BarrageHitCount - 1) * RefulgentArrowPotency * m,

            // ── oGCD 直伤 ──
            BardAction.EmpyrealArrow => 260f * m,                               // :441
            BardAction.HeartbreakShot => 180f * m,                              // :493
            BardAction.RainOfDeath => 100f * m * hostile,                       // :435
            BardAction.Sidewinder => 400f * m,                                  // :450
            // 完美音调：诗心 1/2/3 档 = 100/220/360（`:454`、`:544-549` 从高到低取第一个成立的档）。
            BardAction.PitchPerfect => PitchPerfectPotency(state.Repertoire) * m,

            // ── 歌：换歌的边际价值 = 新歌覆盖价值 − 当前歌剩余时间的价值（机会成本）──
            // 见 `BardSongCoverage.SwitchValue`。同歌重唱 = 0，所以"来回切歌"在算术上不成立。
            BardAction.WanderersMinuet => BardSongCoverage.SwitchValue(in state, BardSong.WanderersMinuet),
            BardAction.MagesBallad => BardSongCoverage.SwitchValue(in state, BardSong.MagesBallad),
            BardAction.ArmysPaeon => BardSongCoverage.SwitchValue(in state, BardSong.ArmysPaeon),

            // —— 防御动作在木桩上价值为 0：它们的价只在第一层相位判定该防御时才有。
            _ => 0f,
        };
    }

    // ── 完美音调的档位表（其它地方只读这里）：诗心 1/2/3 层 = 100/220/360
    // （`SimulatedActionSpec.cs:544-549` 从高到低取第一个成立的档）；三层以上仍是 360。
    /// <summary>完美音调按诗心层数取档：1 / 2 / ≥3 = 100 / 220 / 360，0 层 = 0。</summary>
    public static float PitchPerfectPotency(int repertoire) => repertoire switch
    {
        >= 3 => 360f,
        2 => 220f,
        1 => 100f,
        _ => 0f,
    };

    // ── 三条 DoT 动作的等价威力 ────────────────────────────────────────────────────────
    //
    // 单条"施加型" DoT 动作：在场 = 本体 + 刷新增益（含 `−(15 − n)` 反事实基线），不在场 = 本体 + 重新铺满
    // 15 跳；`D = M × 等价威力`。`n` 用 `TicksLeftForDamage`（`floor`，世界在相位 0 的规则）。
    private static float DotActionEquivalentPotency(
        long remainingMs, float tickPotency, float bodyPotency, float mNow, float mOld, int maxTicks)
    {
        var full = Math.Clamp(maxTicks, 0, BardDotValuation.DotFullTicks);
        if (remainingMs <= 0)
            return bodyPotency + (full * tickPotency);
        var ticks = BardDotValuation.TicksLeftForDamage(remainingMs, full);
        // 不夹 0（见 switch 里的注释）。`mNow` 由 `CurrentMultiplier` / `M_next` 夹在 [1, 2]，不会为 0。
        var numerator = (full * mNow)
                        - (ticks * SnapshotOrOne(mOld))
                        - (full - ticks);
        return bodyPotency + (tickPotency * numerator / mNow);
    }

    // 伶牙俐齿：本体 100 + 两条 DoT 各自的刷新增益。**不在场的那条计 0**（`:246-251` 的 `RefreshOnly`：
    // 它只续已有的，不铺新的）。
    private static float IronJawsEquivalentPotency(in BardState state, float mNow, int maxTicks) =>
        BardDotValuation.IronJawsBasePotency
        + DotRefreshGainEquivalent(
            state.CausticRemainingMs, BardDotValuation.CausticTickPotency, mNow,
            state.CausticSnapshotMultiplier, maxTicks)
        + DotRefreshGainEquivalent(
            state.StormRemainingMs, BardDotValuation.StormTickPotency, mNow,
            state.StormSnapshotMultiplier, maxTicks);

    // 单条 DoT 的刷新增益（等价威力口径，含 `−(maxTicks − n)`）；不在场返回 0。
    private static float DotRefreshGainEquivalent(
        long remainingMs, float tickPotency, float mNow, float mOld, int maxTicks)
    {
        if (remainingMs <= 0)
            return 0f;
        var full = Math.Clamp(maxTicks, 0, BardDotValuation.DotFullTicks);
        if (full == 0)
            return 0f;
        var ticks = BardDotValuation.TicksLeftForDamage(remainingMs, full);
        var numerator = (full * mNow)
                        - (ticks * SnapshotOrOne(mOld))
                        - (full - ticks);
        return tickPotency * numerator / mNow;
    }

    // 快照倍率：读不到 / 没记录（≤ 0、非有限值）一律当 1.0（与 `BardDotValuation` 同一条兜底）。
    private static float SnapshotOrOne(float mOld) => float.IsFinite(mOld) && mOld > 0f ? mOld : 1f;

    // ── 世界口径与决策口径的差额（P2fix 修正 1 的桥）────────────────────────────────────────
    //
    // 世界在"这一发之后 45 秒"里量到的是 `15·M − n·M_old`（不续就是断档、就没了），所以它**不含**
    // `−(15 − n)` 那条反事实基线；而"该打哪一发"必须含（两边都会花一个 GCD 重挂）。
    // 两者的差就是这个函数，只为**世界一致性门**服务：`worldPrediction = ExpectedDamage + DotReapplyBaseline`。
    // 非 DoT 动作恒 0。
    /// <summary>
    /// 决策口径比世界口径**少算**的那部分（= `Σ_在场 tick·(15 − n)`）。只给世界一致性门用：
    /// <c>ExpectedDamage + DotReapplyBaseline</c> 就是"这一发现在加了多少伤害"（世界读数）。
    /// </summary>
    public static float DotReapplyBaseline(in BardState state, BardAction action) => action switch
    {
        BardAction.CausticBite => state.CausticRemainingMs > 0
            ? BardDotValuation.CausticTickPotency * (BardDotValuation.DotFullTicks
                - BardDotValuation.TicksLeftForDamage(state.CausticRemainingMs))
            : 0f,
        BardAction.Stormbite => state.StormRemainingMs > 0
            ? BardDotValuation.StormTickPotency * (BardDotValuation.DotFullTicks
                - BardDotValuation.TicksLeftForDamage(state.StormRemainingMs))
            : 0f,
        BardAction.IronJaws =>
            (state.CausticRemainingMs > 0
                ? BardDotValuation.CausticTickPotency * (BardDotValuation.DotFullTicks
                    - BardDotValuation.TicksLeftForDamage(state.CausticRemainingMs))
                : 0f)
            + (state.StormRemainingMs > 0
                ? BardDotValuation.StormTickPotency * (BardDotValuation.DotFullTicks
                    - BardDotValuation.TicksLeftForDamage(state.StormRemainingMs))
                : 0f),
        _ => 0f,
    };
}


