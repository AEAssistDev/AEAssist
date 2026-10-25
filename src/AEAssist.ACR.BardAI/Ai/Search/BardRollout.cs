using AEAssist.ACR.Shared;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **可复制小状态 + 前进一步**：把"未来 20 秒里还会变的东西"从 <see cref="BardState"/> 里挑出来，
/// 加上逐动作的复唱/充能，给出唯一的演化入口 <see cref="Advance"/> 与两个提交入口
/// <see cref="SubmitGcd"/> / <see cref="SubmitOgcd"/>。
/// **为什么不是整个 `BardState`**：束搜索每个节点都要一份状态，而 `BardState` 里有一半字段（威胁 /
/// 血量 / 敌对单位数 / 待交付意图……）在 20 秒推演里根本不变；带上它们只会让复制变贵、让"哪些量真的
/// 被推进了"看不清。这里的字段只装**会随时间或动作变化**的量。
/// **三条口径写死在这里**：① **DoT 跳伤由本类型结算**——每跨过一个全局 3 秒节拍，当前目标与另一个
/// focus 的在场 DoT 各结算一次 `单跳威力 × 该条 DoT 自己的快照倍率`（相位近似见
/// <see cref="MsToNextDotTick"/>）；② **其它伤害由调用方加**（直伤 / 窗内增量 / 团辅，单位与
/// `ExpectedDamage` 相同）；③ **倍率由调用方给**——`multiplier` 只在"这一发把 DoT 快照重拍成什么"
/// 处被用到，本类型不算增伤倍率（那是 <see cref="BardDamageModel.CurrentMultiplier"/> 的活）。
/// **已知缺口（故意不做）**：帧上的 proc 只有"有没有"、没有"还剩多久"，所以从决策帧铺出来的计时按
/// **满时长**起步（已知的乐观偏差）；九天连箭的 +1 诗心不建模（诗心只从**歌自己的 3 秒判定**来，
/// 与世界的 `BardGaugeModel.AdvanceTime` 同网格）；`Damage` 不含歌与爆发 buff 对直伤的倍率
/// （由调用方按 `ToState()` 的倍率加）。
/// **B3 的网格已对齐，4/5 的成败相位起点仍是已知近似**：帧不带全局判定序号，
/// <see cref="SongElapsedMs"/> 从歌剩余反推、<see cref="ProcTickPhase"/> 从 0 起，所以 4/5 的
/// 成败可能错 1–4 次判定。要修需帧携带全局判定序号（会动 `CombatFrame` 契约面）。
/// </summary>
public struct BardRollout
{
    /// <summary>
    /// DoT 一跳的间隔（毫秒）：世界与真机是**目标身上同一条全局 3 秒时钟**
    /// （`test/AEAssist4.Simulation/SimulatedCombatWorld.cs` 的 `DotTickIntervalMs`），
    /// 与 <see cref="BardDotValuation.DotTickMs"/> 同值。
    /// </summary>
    public const long DotTickMs = BardJobFacts.DotTickMs;

    /// <summary>一条 DoT 的完整时长（毫秒）：45 秒 = 15 跳（`SimulatedActionSpec.cs` 的 1200 / 1201）。</summary>
    public const long DotDurationMs = BardJobFacts.DotDurationMs;

    /// <summary>
    /// 一个 GCD 槽的长度（毫秒）：与 <see cref="BardWindowSchedule.DefaultGcdMs"/>、catalog 的 GCD 复唱
    /// （`BardActions` 的 `Gcd(...)` 工厂）是同一个数。GCD 是**共享复唱组**，所以提交一发就把
    /// 全部 GCD 条目一起置成这个数。
    /// </summary>
    public const long GcdSlotMs = BardJobFacts.GcdSlotMs;

    /// <summary>
    /// 尾声种类数上限：3（三种战歌各给一种）。世界的 `WithCoda` 只累加**不同**的尾声，
    /// 上界由 `SimulatedGaugeField.CodaCount` 的三个槽位给出。
    /// </summary>
    public const int MaxCodaCount = 3;

    /// <summary>灵魂之声上限（世界 `BardGaugeModel.MaxSoulVoice`，官方技能表的 0..100）。</summary>
    public const int MaxSoulVoice = 100;

    /// <summary>绝峰箭授予爆破箭所需的灵魂之声门槛（世界 2692 的授予条件 `GaugeAtLeast(SoulVoice, 80)`）。</summary>
    public const int BlastArrowSoulVoiceThreshold = 80;

    /// <summary>绝峰箭的最低灵魂之声（世界 `PreconditionsMet` 要求 ≥ 20）。</summary>
    public const int ApexArrowSoulVoiceFloor = 20;

    /// <summary>
    /// 灵魂之声溢出价的**先验**：5 点 × 7 = 35。世界在量谱满时既不进灵魂之声、也不给层，所以这笔是
    /// 真丢的，不是估值口径。可训的那一份是 <see cref="SoulVoiceOverflowPrice"/>（`BardTuning` 同名字段），
    /// 本常量只作它的默认值与单测的参照。
    /// </summary>
    public const float SoulVoiceOverflowPotency = BardRolloutRules.SoulVoicePerRepertoire * BardRolloutRules.SoulVoicePotencyPerPoint;

    /// <summary>
    /// 诗心层溢出价的**先验**：放浪神里它的边际就是"2 层 → 3 层"的那一段（完美音调 220 → 360，算式见
    /// <see cref="BardDamageModel.PitchPerfectPotency"/>）；军神的层唱不了完美音调，只剩灵魂之声那一份。
    /// 可训的那一份是 <see cref="RepertoireOverflowPrice"/>。
    /// </summary>
    public static float RepertoireOverflowPotency =>
        BardDamageModel.PitchPerfectPotency(3) - BardDamageModel.PitchPerfectPotency(2);

    /// <summary>
    /// 量谱满时白丢的那一层灵魂之声值多少伤害（正数，结算时记负分）。来源：`BardTuning.SoulVoiceOverflowPrice`；
    /// <see cref="Start"/> 落先验，<see cref="BardSequenceSearch.Decide"/> 用当次参数集覆盖根 rollout，
    /// 子分支靠 <see cref="Clone"/> 继承。
    /// </summary>
    public float SoulVoiceOverflowPrice;

    /// <summary>
    /// 诗心满层时白丢的那一层值多少伤害（正数，结算时记负分）。来源：`BardTuning.RepertoireOverflowPrice`，
    /// 传播方式同 <see cref="SoulVoiceOverflowPrice"/>。
    /// </summary>
    public float RepertoireOverflowPrice;

    // ── 时间 ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 相对**决策帧**的毫秒偏移（决策帧上就是 0）。<see cref="Advance"/> 只增不减。
    /// </summary>
    public long NowMs;

    /// <summary>
    /// 决策帧的战斗时刻（毫秒，`BardState.ElapsedMs`）。它只是**常量**，用来推 DoT 跳的相位：
    /// 世界的跳落在 `ElapsedMs + NowMs` 的 3 秒整点上，而 `BardState` 里看不到相位。
    /// </summary>
    public long ElapsedMs;

    // ── 战斗资源 ──────────────────────────────────────────────────────────────────

    /// <summary>灵魂之声（0..100）。</summary>
    public int SoulVoice;

    /// <summary>诗心层数（上限按当前战歌分：放浪神 3 / 军神 4 / 贤者不显示）。</summary>
    public int Repertoire;

    /// <summary>尾声种类数（0..3），光明神的层数与返场余音的档位读它。</summary>
    public int CodaCount;

    /// <summary>返场余音的层数（世界状态 3863 的层数 = 开光明神那一刻的尾声种类数）。</summary>
    public int EncoreStacks;

    // ── 四条 proc（世界是带时长的状态，这里就是剩余毫秒；0 = 不在身上） ────────────────

    /// <summary>纷乱箭（世界状态 128）剩余毫秒：10 秒。</summary>
    public long BarrageRemainingMs;

    /// <summary>鹰眼（世界状态 3861）剩余毫秒：30 秒。辉煌箭 / 影噬箭的前提与消耗都是它。</summary>
    public long HawksEyeRemainingMs;

    /// <summary>
    /// 爆破箭（世界状态 2692）剩余毫秒：10 秒。**只有灵魂之声 ≥ 80 的绝峰箭才授予**
    /// （世界 `AppliedStatus: 2692` 带 `GaugeAtLeast(SoulVoice, 80)` 条件）——`blast-arrow` 能不能
    /// 出现全看这一条，这也是"攒到 80 再打绝峰箭"要在搜索里被看见的唯一通道。
    /// </summary>
    public long BlastReadyRemainingMs;

    /// <summary>共鸣箭（世界状态 3862）剩余毫秒：30 秒（纷乱箭授予，共鸣箭消耗）。</summary>
    public long ResonantReadyRemainingMs;

    /// <summary>返场余音（世界状态 3863）剩余毫秒：30 秒（光明神授予，返场余音消耗）。层数见 <see cref="EncoreStacks"/>。</summary>
    public long EncoreReadyRemainingMs;

    /// <summary>
    /// 按 <see cref="BardAction"/> 下标索引的"**每第 3 次成功提交给鹰眼**"计数器
    /// （世界四条武器技能的 `EveryNthUse: 3`）。到 3 发一次、给完归零。
    /// </summary>
    public byte[] EveryThirdCounter;

    /// <summary>
    /// 全局 DoT 跳的 **4/5 节拍相位**（0..4）：前 4 次**歌判定**给诗心（并 +5 灵魂之声），第 5 次不给
    /// （世界的 80 % 用确定性节拍近似，见 `BardGaugeModel`）。相位随每次歌判定推进，不再随 DoT 跳。
    /// </summary>
    public byte ProcTickPhase;

    // ── 歌 ────────────────────────────────────────────────────────────────────────

    public BardSong Song;

    /// <summary>当前这首歌已经走过的毫秒数（起唱/换歌归零）；诗心判定按它的 3 秒边界走。</summary>
    public long SongElapsedMs;

    /// <summary>当前这首歌已经判定了多少次（起唱/换歌归零；模拟侧读数，用于与世界 `SongProcCount` 对账）。</summary>
    public int SongProcCount;

    /// <summary>战歌剩余毫秒；到点后 <see cref="Song"/> 归 <see cref="BardSong.None"/>、诗心归零。</summary>
    public long SongRemainingMs;

    /// <summary>Army's Muse 剩余毫秒（0 = 不在场）。离开军神时按当时的诗心层数发放，10 秒。</summary>
    public long MuseRemainingMs;

    /// <summary>Army's Muse 的层数（1/2/3/4 → 速度 1 % / 2 % / 4 % / 12 %；与世界的 `MuseSpeedFor` 同表）。</summary>
    public byte MuseStacks;

    // ── 两条 DoT ──────────────────────────────────────────────────────────────────

    public long CausticRemainingMs;

    public long StormRemainingMs;

    /// <summary>烈毒咬箭身上那份快照的增伤倍率（世界在施加/刷新那一刻锁住，之后每跳都按它结算）。</summary>
    public float CausticSnapshotMultiplier;

    public float StormSnapshotMultiplier;

    public long OffCausticRemainingMs;

    public long OffStormRemainingMs;

    public float OffCausticSnapshotMultiplier;

    public float OffStormSnapshotMultiplier;

    /// <summary>
    /// 当前目标预计还能活多久（毫秒）；-1 = 不知道（按满 15 跳/整段视界处理）。
    /// 有限值时，目标一死 DoT 不再跳、终止存量也按剩余寿命剪。它是**估计**，不是世界真值。
    /// </summary>
    public long TargetRemainingLifeMs;

    /// <summary>另一个 focus 的预计剩余寿命；-1 = 不知道；0/无第二个焦点时与 0 跳等价。</summary>
    public long OffTargetRemainingLifeMs;

    // ── 爆发 buff 剩余 ────────────────────────────────────────────────────────────

    /// <summary>猛者强击剩余毫秒（状态 125，20 秒）。</summary>
    public long RagingRemainingMs;

    /// <summary>战斗之声剩余毫秒（状态 141，20 秒）。</summary>
    public long BattleVoiceRemainingMs;

    /// <summary>光明神的最终乐章剩余毫秒（状态 2964，20 秒）。</summary>
    public long RadiantFinaleRemainingMs;

    /// <summary>光明神的层数（= 开那一刻的尾声种类数，1..3）。</summary>
    public int RadiantFinaleStacks;

    // ── 逐动作复唱与充能 ──────────────────────────────────────────────────────────

    /// <summary>
    /// 按 <see cref="BardAction"/> 下标索引的**复唱剩余毫秒**。语义分两类：
    /// GCD 条目是"共享 GCD 还剩多久"（`0` = 这一格能打）；
    /// oGCD 条目是"**下一层充能**还剩多久"（`0` = 已满层，不会再有新层）。
    /// 能不能打看 <see cref="Charges"/>（见 <see cref="IsReady"/>），不是看这个数。
    /// </summary>
    public float[] RecastRemainingMs;

    /// <summary>按 <see cref="BardAction"/> 下标索引的**当前充能层数**（GCD 恒 1，口径见 <see cref="IsReady"/>）。</summary>
    public byte[] Charges;

    // ── 累计伤害 ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// 本段推演累计的伤害。**只由三处写**：<see cref="Advance"/> 的 DoT 跳伤（`单跳威力 × 快照倍率`）、
    /// 量谱满时的溢出白丢（<see cref="SoulVoiceOverflowPotency"/> 一类，负值），以及调用方自己加的
    /// 其余动作（口径见类注释第 2 条）。
    /// </summary>
    public double Damage;

    // ── 构造 ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 从**当帧**造一份：逐动作的复唱/充能取自 <paramref name="observation"/> 的
    /// <see cref="BardObservation.View"/>（它已经含了"GCD 共享组取更保守的那个"这条规则）。
    /// 生产路径用这一个。
    /// </summary>
    /// <param name="state">本帧事实（<see cref="BardObservation.State"/>）。</param>
    /// <param name="observation">本帧观测层（必须已经 <see cref="BardObservation.Refresh"/> 过）。</param>
    public static BardRollout FromFrame(in BardState state, BardObservation observation)
    {
        Span<BardActionView> views = stackalloc BardActionView[BardActions.Count];
        for (var index = 0; index < BardActions.Count; index++)
            views[index] = observation.View((BardAction)index);
        return FromViews(in state, views);
    }

    /// <summary>
    /// 从**逐动作事实**造一份（<see cref="FromFrame"/> 的核心，离线/单测的入口）。
    /// <paramref name="views"/> 的长度必须是 <see cref="BardActions.Count"/>。
    /// </summary>
    /// <param name="views">按 <see cref="BardAction"/> 下标索引的时变事实。</param>
    public static BardRollout FromViews(in BardState state, ReadOnlySpan<BardActionView> views)
    {
        var roll = Start(in state);
        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            var view = views[index];
            var max = BardRolloutRules.MaxChargesOf(action, view);
            roll.Charges[index] = view.Charges > max ? max : view.Charges;
            roll.RecastRemainingMs[index] = BardRolloutRules.SanitizeRecast(view.CooldownRemainingMs, action, roll.Charges[index]);
        }

        return roll;
    }

    /// <summary>
    /// 造一份"全部复唱都转好"的：除了共享 GCD（取 <paramref name="state"/> 的
    /// <see cref="BardState.GcdRemainingMs"/>），所有动作满层满充能。单测与离线规划用这一个。
    /// </summary>
    public static BardRollout Start(in BardState state)
    {
        var roll = default(BardRollout);
        roll.NowMs = 0;
        roll.ElapsedMs = state.ElapsedMs;
        roll.SoulVoice = state.SoulVoice;
        roll.Repertoire = state.Repertoire;
        roll.CodaCount = state.CodaCount;
        roll.EncoreStacks = state.EncoreStacks;
        // 帧上只有"有没有"，没有"还剩多久"（`BardState` 的四个 proc 都是 bool），所以按满时长起步。
        roll.BarrageRemainingMs = state.HasBarrage ? BardRolloutRules.BarrageDurationMs : 0;
        roll.HawksEyeRemainingMs = state.HasHawksEye ? BardRolloutRules.HawksEyeDurationMs : 0;
        roll.BlastReadyRemainingMs = state.HasBlastReady ? BardRolloutRules.BlastReadyDurationMs : 0;
        roll.ResonantReadyRemainingMs = state.HasResonantReady ? BardRolloutRules.ResonantReadyDurationMs : 0;
        roll.EncoreReadyRemainingMs = state.HasEncoreReady ? BardRolloutRules.EncoreReadyDurationMs : 0;
        if (roll.EncoreReadyRemainingMs == 0)
            roll.EncoreStacks = 0;
        roll.Song = state.Song;
        roll.SongRemainingMs = state.SongRemainingMs <= 0 ? 0 : state.SongRemainingMs;
        // 帧只给"还剩多久"，没有"已经唱了多久"；按 45 秒自然时长反推相位。
        roll.SongElapsedMs = roll.Song == BardSong.None || roll.SongRemainingMs <= 0
            ? 0
            : Math.Max(0, BardRolloutRules.SongDurationMs - roll.SongRemainingMs);
        // 帧不带"全场第几次判定"；从 song elapsed 反推已发生的判定数（4/5 成败相位仍是近似，见类头）。
        roll.SongProcCount = (int)(roll.SongElapsedMs / DotTickMs);
        roll.CausticRemainingMs = state.CausticRemainingMs <= 0 ? 0 : state.CausticRemainingMs;
        roll.StormRemainingMs = state.StormRemainingMs <= 0 ? 0 : state.StormRemainingMs;
        roll.CausticSnapshotMultiplier = BardRolloutRules.SanitizeSnapshot(state.CausticSnapshotMultiplier);
        roll.StormSnapshotMultiplier = BardRolloutRules.SanitizeSnapshot(state.StormSnapshotMultiplier);
        roll.TargetRemainingLifeMs = state.CurrentTarget.EstimatedRemainingLifeMs is { } life
            ? Math.Max(0L, life)
            : -1L;
        if (BardRolloutRules.OtherFocus(in state) is { } offTarget)
        {
            roll.OffCausticRemainingMs = offTarget.CausticRemainingMs <= 0 ? 0 : offTarget.CausticRemainingMs;
            roll.OffStormRemainingMs = offTarget.StormRemainingMs <= 0 ? 0 : offTarget.StormRemainingMs;
            roll.OffCausticSnapshotMultiplier = BardRolloutRules.SanitizeSnapshot(offTarget.CausticSnapshotMultiplier);
            roll.OffStormSnapshotMultiplier = BardRolloutRules.SanitizeSnapshot(offTarget.StormSnapshotMultiplier);
            roll.OffTargetRemainingLifeMs = offTarget.EstimatedRemainingLifeMs is { } offLife
                ? Math.Max(0L, offLife)
                : -1L;
        }

        roll.RagingRemainingMs = state.RagingRemainingMs <= 0 ? 0 : state.RagingRemainingMs;
        roll.BattleVoiceRemainingMs = state.BattleVoiceRemainingMs <= 0 ? 0 : state.BattleVoiceRemainingMs;
        roll.RadiantFinaleRemainingMs = state.RadiantFinaleRemainingMs <= 0 ? 0 : state.RadiantFinaleRemainingMs;
        roll.RadiantFinaleStacks = roll.RadiantFinaleRemainingMs > 0 ? state.RadiantFinaleStacks : 0;
        // 溢出价是**收益参数**（`BardTuning` 的两维）：根集合按先验起步，搜索入口用当次参数集覆盖。
        roll.SoulVoiceOverflowPrice = BardTuning.Prior.SoulVoiceOverflowPrice;
        roll.RepertoireOverflowPrice = BardTuning.Prior.RepertoireOverflowPrice;
        roll.RecastRemainingMs = new float[BardActions.Count];
        roll.Charges = new byte[BardActions.Count];
        roll.EveryThirdCounter = new byte[BardActions.Count];
        // 共享 GCD：起手那一格可能还没转好，先按帧上的剩余铺进去（时间推进与提交都走同一套规则）。
        var gcdRemaining = state.GcdRemainingMs > 0 ? state.GcdRemainingMs : 0;
        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            roll.Charges[index] = BardActions.Of(action).MaxCharges;
            roll.RecastRemainingMs[index] = (BardActions.Of(action).Tags & BardActionTag.Gcd) != 0
                ? gcdRemaining
                : 0f;
        }

        return roll;
    }

    /// <summary>
    /// 深拷贝一份（三个逐动作数组是引用类型，`=` 只会复制引用）。
    /// 束搜索展开子节点时**必须**用它，否则两个分支会共享同一张复唱表。
    /// </summary>
    public BardRollout Clone()
    {
        var copy = this;
        copy.RecastRemainingMs = RecastRemainingMs is null ? new float[BardActions.Count] : (float[])RecastRemainingMs.Clone();
        copy.Charges = Charges is null ? new byte[BardActions.Count] : (byte[])Charges.Clone();
        copy.EveryThirdCounter = EveryThirdCounter is null
            ? new byte[BardActions.Count]
            : (byte[])EveryThirdCounter.Clone();
        return copy;
    }

    // ── 读 ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 距下一次 DoT 跳还有多少毫秒（恒在 1..<see cref="DotTickMs"/>）。
    /// **相位是近似**：世界的跳落在目标身上一条全局 3 秒时钟上（`_dotTickPhaseMs`），而
    /// <see cref="BardState"/> 里没有这个相位——它只给"这条 DoT 还剩多久"。所以这里按
    /// `(ElapsedMs + NowMs) % 3000` 反推：下一跳在 `3000 − (ElapsedMs % 3000)` 毫秒后
    /// （决策帧正好落在整点上时退化成 3000）。P1 的 <see cref="BardDotValuation.TicksLeftForDamage"/>
    /// 是同一个不确定区间的 `floor` 端，因此**两条账最多差 1 跳**（一条满覆盖 DoT 的 1/15）；
    /// 这也是为什么"这一跳到底在到期前还是到期后"只能当成容差，不能当成事实。
    /// </summary>
    public readonly long MsToNextDotTick()
    {
        var phase = ((ElapsedMs + NowMs) % DotTickMs + DotTickMs) % DotTickMs;
        return DotTickMs - phase;
    }

    /// <summary>
    /// 距下一次**歌判定**还有多少毫秒；没有歌 / 歌剩余不足一个判定时返回 <see cref="long.MaxValue"/>
    /// （不参与切段）。判定点是 elapsed 3、6、…，**严格小于**歌时长（45 s 歌 14 次，45.0 s 不判）。
    /// 相位在起唱/换歌时归零，所以它只由 <see cref="SongElapsedMs"/> 决定，与 DoT 跳无关。
    /// </summary>
    public readonly long MsToNextSongTick()
    {
        if (Song == BardSong.None || SongRemainingMs <= 0)
            return long.MaxValue;
        if (SongElapsedMs >= BardRolloutRules.SongDurationMs)
            return long.MaxValue;
        var next = (SongElapsedMs / DotTickMs + 1) * DotTickMs;
        return next < BardRolloutRules.SongDurationMs ? next - SongElapsedMs : long.MaxValue;
    }

    /// <summary>
    /// 诗心层上限（按当前战歌：军神 4 / 放浪神 3 / 贤者 0，与世界 `BardGaugeModel.MaxRepertoireFor` 同源）。
    /// </summary>
    public readonly int MaxRepertoire => BardRolloutRules.MaxRepertoireFor(Song);

    /// <summary>
    /// 这一发现在能不能用——**只回答复唱与充能**（前提条件见类注释的"已知缺口"）。
    /// GCD 读共享复唱（GCD 是共享组，catalog 里每个 GCD 的 `RecastMs` 都是
    /// <see cref="GcdSlotMs"/>）；oGCD 读**有没有可用充能**——三层充能用了两层时它照样能用，
    /// 此时 <see cref="RecastRemainingMs"/> 装的是"下一层还有多久"，不是"这一发能不能打"。
    /// 这两件事分开是刻意的：混成一个读数会让"还有 2 层、下一层 12 秒后"被误判成"不可用"。
    /// </summary>
    public readonly bool IsReady(BardAction action)
    {
        if (RecastRemainingMs is null || Charges is null)
            return false;
        var index = (int)action;
        ref readonly var def = ref BardActions.Of(action);
        if ((def.Tags & BardActionTag.Gcd) != 0)
            return RecastRemainingMs[index] <= 0f;
        return Charges[index] > 0;
    }

    /// <summary>
    /// 这一发现在**能不能放**：复唱/充能（<see cref="IsReady"/>）+ 世界那几条**前提条件**。
    /// 前提逐条对着 `test/AEAssist4.Simulation/SimulatedActionSpec.cs` 的 `Preconditions`：
    /// 绝峰箭要灵魂之声 ≥ 20、光明神要尾声 ≥ 1、完美音调要**放浪神在唱**且诗心 ≥ 1、
    /// 辉煌箭/影噬箭要鹰眼或纷乱箭、爆破箭要 2692、共鸣箭要 3862、返场余音要 3863。
    /// 别的动作没有前提。**束搜索只能用这个判候选**：只判 `IsReady` 会把"没有 proc 的辉煌箭"
    /// 当成可选分支，搜出来的第一发在真机上会被宿主拒掉。
    /// </summary>
    public readonly bool CanUse(BardAction action)
    {
        if (!IsReady(action))
            return false;
        // 目标已经死了（预计寿命到 0）时，GCD 一个都不可用；否则搜索会在目标死后继续记直伤。
        // oGCD 里仍有自施 buff，不能一起挡；`-1` = 寿命未知，不设限。
        if (TargetRemainingLifeMs == 0
            && (BardActions.Of(action).Tags & BardActionTag.Gcd) != 0)
            return false;
        return action switch
        {
            BardAction.ApexArrow => SoulVoice >= ApexArrowSoulVoiceFloor,
            BardAction.RadiantFinale => CodaCount > 0,
            BardAction.PitchPerfect => Song == BardSong.WanderersMinuet && Repertoire > 0,
            BardAction.RefulgentArrow or BardAction.Shadowbite => HawksEyeRemainingMs > 0 || BarrageRemainingMs > 0,
            BardAction.BlastArrow => BlastReadyRemainingMs > 0,
            BardAction.ResonantArrow => ResonantReadyRemainingMs > 0,
            BardAction.RadiantEncore => EncoreReadyRemainingMs > 0 && EncoreStacks > 0,
            _ => true,
        };
    }

    // ── 投影回 `BardState`（给伤害模型定价用） ───────────────────────────────────────

    /// <summary>
    /// 把这份状态投影成一份 <see cref="BardState"/>，好让 <see cref="BardDamageModel"/>（以及
    /// <see cref="BardWindowSchedule"/> / <see cref="BardSongCoverage"/>）照常给候选定价。
    /// **沿用决策帧**：`HostileCount` / `RemainingWeaveCapacity` / 血量 / `HasPotionBuff` / `InCombat`。
    /// **重算**：`NowMs` / `ElapsedMs`、队友支援窗（与 `BardObservation.PartyBuffPhase` 同一条相位式）、
    /// `GcdRemainingMs`（全部 GCD 条目里最大的那个剩余）。**填 0**：`Threat`（不进任何伤害式）。
    /// 四个 proc 从"剩余毫秒 &gt; 0"翻回 bool；返场余音层数只在 3863 还在身上时有效。
    /// </summary>
    /// <param name="frame">决策帧的状态（本类型的构造来源）。</param>
    public readonly BardState ToState(in BardState frame)
    {
        var elapsedMs = frame.ElapsedMs + NowMs;
        var (partyBuffActive, nextPartyBuffMs) = BardRolloutRules.PartyBuffPhase(elapsedMs);
        return frame with
        {
            NowMs = frame.NowMs + NowMs,
            ElapsedMs = elapsedMs,
            Song = Song,
            SongRemainingMs = SongRemainingMs,
            Repertoire = Repertoire,
            SoulVoice = SoulVoice,
            CodaCount = CodaCount,
            CausticRemainingMs = CausticRemainingMs,
            StormRemainingMs = StormRemainingMs,
            RagingRemainingMs = RagingRemainingMs,
            BattleVoiceRemainingMs = BattleVoiceRemainingMs,
            RadiantFinaleRemainingMs = RadiantFinaleRemainingMs,
            RadiantFinaleStacks = RadiantFinaleStacks,
            HasHawksEye = HawksEyeRemainingMs > 0,
            HasBarrage = BarrageRemainingMs > 0,
            HasBlastReady = BlastReadyRemainingMs > 0,
            HasResonantReady = ResonantReadyRemainingMs > 0,
            HasEncoreReady = EncoreReadyRemainingMs > 0,
            EncoreStacks = EncoreReadyRemainingMs > 0 ? EncoreStacks : 0,
            Threat = 0f,
            GcdRemainingMs = GcdRemainingMs(),
            PartyBuffActive = partyBuffActive,
            NextPartyBuffMs = nextPartyBuffMs,
            CausticSnapshotMultiplier = CausticSnapshotMultiplier,
            StormSnapshotMultiplier = StormSnapshotMultiplier,
            CurrentTarget = frame.CurrentTarget with
            {
                EstimatedRemainingLifeMs = TargetRemainingLifeMs >= 0 ? TargetRemainingLifeMs : null,
                CausticRemainingMs = CausticRemainingMs,
                StormRemainingMs = StormRemainingMs,
                CausticSnapshotMultiplier = CausticSnapshotMultiplier,
                StormSnapshotMultiplier = StormSnapshotMultiplier,
            },
        };
    }

    /// <summary>
    /// 共享 GCD 还剩多少毫秒（0 = 这一拍就能打）。束搜索用它把"GCD 还在转的那段"先推掉。
    /// </summary>
    public readonly long GcdRemainingMs()
    {
        if (RecastRemainingMs is null)
            return 0;
        var remaining = 0f;
        for (var index = 0; index < BardActions.Count; index++)
        {
            ref readonly var def = ref BardActions.Of((BardAction)index);
            if ((def.Tags & BardActionTag.Gcd) != 0 && RecastRemainingMs[index] > remaining)
                remaining = RecastRemainingMs[index];
        }

        return remaining > 0f ? (long)remaining : 0;
    }

    // ── 推进 ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 把这份状态向前推 <paramref name="dtMs"/> 毫秒：① 时间推进（<see cref="NowMs"/>）；② 复唱与充能；
    /// ③ 爆发 buff / 歌 / 四条 proc；④ **DoT 跳伤害结算**（跨过几个 3 秒节拍就结算几次，每跳
    /// `单跳威力 × 快照倍率`）。DoT 边界只结算伤害；歌边界才推进 4/5 节拍。
    /// 跳的切分在时间推进那一步做完，所以"这一跳落在区间中间的哪里"是精确的；复唱 / buff 在整段末尾
    /// 一起扣。**负的 `dtMs` 抛**（世界同样对负 delta 抛），`0` 是 no-op。
    /// </summary>
    /// <param name="dtMs">向前推进的毫秒数（≥ 0）。</param>
    public void Advance(long dtMs)
    {
        if (dtMs < 0)
            throw new ArgumentOutOfRangeException(nameof(dtMs), dtMs, "A rollout cannot move backwards in time.");
        if (dtMs == 0)
            return;

        // ① + ④：时间推进、DoT 跳与歌判定。切段取「下一 DoT 跳」与「下一歌判定」的较早者：
        // DoT 边界只结算 DoT 伤害；歌边界才推进 4/5 节拍。同刻时**先 DoT 伤害、后歌判定**
        // （与世界 `AdvanceStatuses` 在 `AdvanceGauge` 之前一致）。复唱 / buff 在整段末尾一起扣。
        var left = dtMs;
        while (left > 0)
        {
            var toDot = MsToNextDotTick();
            var toSong = MsToNextSongTick();
            var step = Math.Min(Math.Min(toDot, toSong), left);
            // 目标在步内死亡则这一步结算不到 DoT 跳；寿命未知（-1）不设限。
            var targetAliveForStep = TargetRemainingLifeMs < 0 || TargetRemainingLifeMs >= step;
            var offAliveForStep = OffTargetRemainingLifeMs < 0 || OffTargetRemainingLifeMs >= step;
            var causticDue = targetAliveForStep && CausticRemainingMs > 0 && CausticRemainingMs >= step;
            var stormDue = targetAliveForStep && StormRemainingMs > 0 && StormRemainingMs >= step;
            var offCausticDue = offAliveForStep && OffCausticRemainingMs > 0 && OffCausticRemainingMs >= step;
            var offStormDue = offAliveForStep && OffStormRemainingMs > 0 && OffStormRemainingMs >= step;
            DecayDots(step);
            if (TargetRemainingLifeMs >= 0)
                TargetRemainingLifeMs = TargetRemainingLifeMs > step ? TargetRemainingLifeMs - step : 0;
            if (OffTargetRemainingLifeMs >= 0)
                OffTargetRemainingLifeMs = OffTargetRemainingLifeMs > step ? OffTargetRemainingLifeMs - step : 0;
            NowMs += step;
            if (Song != BardSong.None && SongRemainingMs > 0)
                SongElapsedMs += step;
            left -= step;
            if (step == toDot)
                SettleDotTicks(causticDue, stormDue, offCausticDue, offStormDue);
            if (step == toSong)
                SettleGaugeTick();
        }

        // ② 复唱与充能、③ buff 剩余。
        AdvanceRecasts(dtMs);
        DecayBuffs(dtMs);
    }

    // ── 提交 ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 打出一发 GCD：扣共享 GCD 复唱，更新量谱 / DoT / proc 这些**状态**（不含伤害）。
    /// 写回：绝峰箭清空灵魂之声、返场余音清空层数、辉煌箭与影噬箭吃掉鹰眼与纷乱箭、烈毒咬箭 /
    /// 狂风蚀箭铺自己那条 DoT、伶牙俐齿**只续已经在场的那条**（世界是 `RefreshOnly`：已有的续、
    /// 没有的不铺）。三条 DoT 动作都会把那条 DoT 的快照重拍成 <paramref name="multiplier"/>。
    /// </summary>
    /// <param name="action">要提交的 GCD 动作。</param>
    /// <param name="multiplier">
    /// 这一发**此刻**的增伤倍率（`BardDamageModel.CurrentMultiplier`）。只用于重拍 DoT 快照；
    /// 非正 / 非有限值按 1.0（与 <see cref="BardDotValuation"/> 同一条兜底）。
    /// </param>
    public void SubmitGcd(BardAction action, float multiplier = 1f)
    {
        ref readonly var def = ref BardActions.Of(action);
        if ((def.Tags & BardActionTag.Gcd) == 0)
            throw new ArgumentException("SubmitGcd needs a GCD action.", nameof(action));

        // GCD 是共享复唱组：一发把所有 GCD 条目一起置成复唱。
        if (RecastRemainingMs is not null)
        {
            for (var index = 0; index < BardActions.Count; index++)
            {
                ref readonly var other = ref BardActions.Of((BardAction)index);
                if ((other.Tags & BardActionTag.Gcd) != 0)
                    RecastRemainingMs[index] = (long)(other.RecastMs * (1f - MuseSpeed()));
            }
        }

        var snapshot = BardRolloutRules.SanitizeSnapshot(multiplier);
        switch (action)
        {
            case BardAction.CausticBite:
                CausticRemainingMs = DotDurationMs;
                CausticSnapshotMultiplier = snapshot;
                CountTowardHawksEye(action);
                break;
            case BardAction.Stormbite:
                StormRemainingMs = DotDurationMs;
                StormSnapshotMultiplier = snapshot;
                CountTowardHawksEye(action);
                break;
            case BardAction.IronJaws:
                // 只续在场的那条（`RefreshOnly`）。不在场时这一发就是 100 威力的白板，不铺新 DoT。
                if (CausticRemainingMs > 0)
                {
                    CausticRemainingMs = DotDurationMs;
                    CausticSnapshotMultiplier = snapshot;
                }

                if (StormRemainingMs > 0)
                {
                    StormRemainingMs = DotDurationMs;
                    StormSnapshotMultiplier = snapshot;
                }

                CountTowardHawksEye(action);
                break;
            case BardAction.BurstShot:
            case BardAction.Ladonsbite:
                CountTowardHawksEye(action);
                break;
            case BardAction.ApexArrow:
                // 世界：`GaugeEffects = [AddSoulVoice(-100)]`（钳到下限 = 清空整条灵魂之声），并在
                // **灵魂之声 ≥ 80** 时授予 2692（条件化效果）。门要看的是**打出去之前**的灵魂之声。
                if (SoulVoice >= BlastArrowSoulVoiceThreshold)
                    BlastReadyRemainingMs = BardRolloutRules.BlastReadyDurationMs;
                SoulVoice = 0;
                break;
            case BardAction.BlastArrow:
                BlastReadyRemainingMs = 0;
                break;
            case BardAction.ResonantArrow:
                ResonantReadyRemainingMs = 0;
                break;
            case BardAction.RadiantEncore:
                // 世界：打出去就吃掉 3863（层数与状态一起没）。
                EncoreReadyRemainingMs = 0;
                EncoreStacks = 0;
                break;
            case BardAction.RefulgentArrow:
            case BardAction.Shadowbite:
                // 世界：这两条 `ConsumedStatuses = [3861, 128]`（鹰眼或纷乱箭，用掉就没）。
                HawksEyeRemainingMs = 0;
                BarrageRemainingMs = 0;
                break;
        }
    }

    /// <summary>
    /// 打出一发 oGCD：扣复唱 / 一层充能，更新 buff、歌与量谱这些**状态**（不含伤害）。
    /// 写回：猛者 / 战斗之声 / 光明神各自置满 20 秒（光明神顺带把尾声种类数搬成层数并清空尾声）、
    /// 纷乱箭置 128 + 3862、三首歌置歌与 45 秒并清空诗心且累加一种尾声（同歌重唱在真机上不加尾声，
    /// 本类型**不区分**——已知粗粒度）、完美音调清空诗心。
    /// </summary>
    /// <param name="action">要提交的 oGCD 动作。</param>
    /// <param name="multiplier">同 <see cref="SubmitGcd"/>；oGCD 里没有动作会重拍 DoT 快照，参数留着只为两个入口同形。</param>
    public void SubmitOgcd(BardAction action, float multiplier = 1f)
    {
        _ = multiplier;
        ref readonly var def = ref BardActions.Of(action);
        if ((def.Tags & BardActionTag.Ogcd) == 0)
            throw new ArgumentException("SubmitOgcd needs an oGCD action.", nameof(action));

        // 复唱 / 充能：用掉一层；如果这一层是"满层的最后那层被用掉"，从完整复唱重新起算。
        if (RecastRemainingMs is not null && Charges is not null)
        {
            var index = (int)action;
            var max = def.MaxCharges;
            if (Charges[index] > 0)
                Charges[index]--;
            if (Charges[index] < max && RecastRemainingMs[index] <= 0f)
                RecastRemainingMs[index] = def.RecastMs;
        }

        switch (action)
        {
            case BardAction.RagingStrikes:
                RagingRemainingMs = BardRolloutRules.BurstBuffDurationMs;
                break;
            case BardAction.BattleVoice:
                BattleVoiceRemainingMs = BardRolloutRules.BurstBuffDurationMs;
                break;
            case BardAction.RadiantFinale:
                // 世界：前提是尾声 ≥ 1；2964 与 3863 的层数都读"清除之前"的尾声种类数，然后清空尾声。
                if (CodaCount > 0)
                {
                    RadiantFinaleRemainingMs = BardRolloutRules.BurstBuffDurationMs;
                    RadiantFinaleStacks = CodaCount;
                    EncoreReadyRemainingMs = BardRolloutRules.EncoreReadyDurationMs;
                    EncoreStacks = CodaCount;
                    CodaCount = 0;
                }

                break;
            case BardAction.Barrage:
                // 世界：128（10 秒）+ 3862（30 秒）一起给。
                BarrageRemainingMs = BardRolloutRules.BarrageDurationMs;
                ResonantReadyRemainingMs = BardRolloutRules.ResonantReadyDurationMs;
                break;
            case BardAction.PitchPerfect:
                // 世界：`AddRepertoire(-4)` 钳到下限 = 消耗全部诗心。
                Repertoire = 0;
                break;
            case BardAction.WanderersMinuet:
                StartSong(BardSong.WanderersMinuet);
                break;
            case BardAction.MagesBallad:
                StartSong(BardSong.MagesBallad);
                break;
            case BardAction.ArmysPaeon:
                StartSong(BardSong.ArmysPaeon);
                break;
        }
    }

    // ── 内部推进 ──────────────────────────────────────────────────────────────────

    // 唱一首歌：歌与 45 秒起转、诗心归零（世界 `Set` 分支同时做这两件事），并累加一种尾声。
    // **离开军神时**按当时的诗心层数发 Army's Muse（10 秒、GCD 加速），与世界的 `GrantMuse` 同口径。
    private void StartSong(BardSong song)
    {
        if (Song == BardSong.ArmysPaeon && Repertoire > 0)
        {
            MuseStacks = (byte)Math.Min(4, Repertoire);
            MuseRemainingMs = 10_000;
        }

        Song = song;
        SongRemainingMs = BardRolloutRules.SongDurationMs;
        SongElapsedMs = 0;
        SongProcCount = 0;
        Repertoire = 0;
        if (CodaCount < MaxCodaCount)
            CodaCount++;
    }

    // Army's Muse 的 GCD 倍率（世界把 `ActionSpeedMultiplier` 乘在复唱上，4 层 = 0.88）。
    private float MuseSpeed() => MuseRemainingMs > 0
        ? MuseStacks switch
        {
            4 => 0.12f,
            3 => 0.04f,
            2 => 0.02f,
            1 => 0.01f,
            _ => 0f,
        }
        : 0f;

    // "每第 3 次成功提交给鹰眼"（世界的 `EveryNthUse: 3`，计数**按动作各一份**：爆发射击 / 百首龙牙箭 /
    // 烈毒咬箭 / 狂风蚀箭 / 伶牙俐齿各数各的，与世界按 spec 各挂一条 `AppliedStatus` 同义）。
    private void CountTowardHawksEye(BardAction action)
    {
        if (EveryThirdCounter is null)
            return;
        var index = (int)action;
        var count = (byte)(EveryThirdCounter[index] + 1);
        if (count >= BardRolloutRules.HawksEyeEveryNthUse)
        {
            EveryThirdCounter[index] = 0;
            HawksEyeRemainingMs = BardRolloutRules.HawksEyeDurationMs;
            return;
        }

        EveryThirdCounter[index] = count;
    }

    // DoT 的剩余时间按段扣，钳在 0（"还在场"这件事由调用方在扣之前判好传进来）。
    private void DecayDots(long dtMs)
    {
        CausticRemainingMs = CausticRemainingMs > dtMs ? CausticRemainingMs - dtMs : 0;
        StormRemainingMs = StormRemainingMs > dtMs ? StormRemainingMs - dtMs : 0;
        OffCausticRemainingMs = OffCausticRemainingMs > dtMs ? OffCausticRemainingMs - dtMs : 0;
        OffStormRemainingMs = OffStormRemainingMs > dtMs ? OffStormRemainingMs - dtMs : 0;
    }

    // 一次全局 DoT 跳：只结算两条**活到这一跳**的 DoT（`单跳威力 × 自己的快照倍率`）。
    // 诗心判定不在这里——它在歌自己的 3 秒边界（`SettleGaugeTick`），与世界 B3 后的行为一致。
    // 世界的规则是 `remaining < offset` 才跳过，所以"正好在边界到期"的那一跳算数 ——
    // 判据在 `Advance` 里按切段之前的剩余算好，这里只负责记账。
    private void SettleDotTicks(bool causticDue, bool stormDue, bool offCausticDue, bool offStormDue)
    {
        if (causticDue)
            Damage += BardDotValuation.CausticTickPotency * CausticSnapshotMultiplier;
        if (stormDue)
            Damage += BardDotValuation.StormTickPotency * StormSnapshotMultiplier;
        if (offCausticDue)
            Damage += BardDotValuation.CausticTickPotency * OffCausticSnapshotMultiplier;
        if (offStormDue)
            Damage += BardDotValuation.StormTickPotency * OffStormSnapshotMultiplier;
    }

    // 歌的 3 秒判定（世界的 `BardGaugeModel.JudgeRepertoire`）：与有没有 DoT 无关，歌自己的计时器
    // 每 3 秒判一次；4/5 节拍的**前 4 次**给"获得诗心"，第 5 次不给。给诗心时按当前歌的层数上限加，
    // 满层不给（世界 `GrantRepertoire` 的 `gained <= 0` 就原样返回，于是灵魂之声也不加）；
    // 贤者的叙事谣不显示层数，但"获得诗心"这件事照样发生——只加 +5 灵魂之声、不加层。
    //
    // 满层 / 满灵魂之声的那一跳**记一笔负分**（`SoulVoiceOverflowPotency` 等）：这不是估值口径，而是
    // "这一层真的丢了"——不记的话搜索看不见"攒着不放"的代价，绝峰箭会一直等到爆发窗（真机
    // 2026-10-25 的两次 40 / 50 灵魂之声绝峰箭与 17 次不满层的完美音调就是这么来的）。
    private void SettleGaugeTick()
    {
        SongProcCount++;
        var granted = ProcTickPhase < BardRolloutRules.ProcSuccessesPerCycle;
        ProcTickPhase = (byte)((ProcTickPhase + 1) % BardRolloutRules.ProcCycleLength);
        if (!granted || Song == BardSong.None || SongRemainingMs <= 0)
            return;

        var cap = BardRolloutRules.MaxRepertoireFor(Song);
        if (cap == 0)
        {
            // 贤者：不给层，只给灵魂之声。
            AddSoulVoice();
            return;
        }

        if (Repertoire >= cap)
        {
            // 满层：层白丢 + 那 5 点灵魂之声也白丢（世界连灵魂之声都不加）。军神的层唱不了完美音调，
            // 所以它只丢灵魂之声那一份；放浪神的层值"2 层 → 3 层"的那 140。
            Damage -= SoulVoiceOverflowPrice
                      + (Song == BardSong.WanderersMinuet ? RepertoireOverflowPrice : 0f);
            return;
        }

        Repertoire++;
        AddSoulVoice();
    }

    // 灵魂之声 +5；已经满了就是白丢（绝峰箭在 100 点封顶，多出来的一点都不兑现）。
    private void AddSoulVoice()
    {
        if (SoulVoice >= MaxSoulVoice)
        {
            Damage -= SoulVoiceOverflowPrice;
            return;
        }

        SoulVoice = Math.Min(MaxSoulVoice, SoulVoice + BardRolloutRules.SoulVoicePerRepertoire);
    }

    // 复唱与充能。GCD 走共享复唱（单一倒计时）；oGCD 按层：
    //   满层时剩余恒 0（"已就绪"），用掉一层才从完整复唱重新起算；
    //   未满层时按单次复唱攒层，一段 dt 里能攒几层就攒几层。
    private void AdvanceRecasts(long dtMs)
    {
        if (RecastRemainingMs is null || Charges is null)
            return;

        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            ref readonly var def = ref BardActions.Of(action);
            if ((def.Tags & BardActionTag.Gcd) != 0)
            {
                var gcd = RecastRemainingMs[index] - dtMs;
                RecastRemainingMs[index] = gcd > 0f ? gcd : 0f;
                continue;
            }

            var max = def.MaxCharges;
            if (max == 0)
                max = 1;
            if (Charges[index] >= max)
            {
                RecastRemainingMs[index] = 0f;
                continue;
            }

            // 读不到的复唱（`long.MaxValue` 一类）永远不转好：地平线里也不该转好。
            if (!(RecastRemainingMs[index] < BardRolloutRules.UnreadableCooldownMs))
                continue;

            var remaining = RecastRemainingMs[index] - dtMs;
            var recastMs = def.RecastMs;
            while (remaining <= 0f && Charges[index] < max)
            {
                Charges[index]++;
                if (Charges[index] >= max || !(recastMs > 0f))
                {
                    remaining = 0f;
                    break;
                }

                remaining += recastMs;
            }

            RecastRemainingMs[index] = remaining > 0f ? remaining : 0f;
        }
    }

    // buff / 歌 / 四条 proc 的剩余。歌到期 = 歌没了、诗心归零（世界的 `AdvanceGauge` 同一条）；
    // 光明神到期 = 层数一起归零（层数是状态的一部分，不该活过状态）；3863 到期 = 返场余音的层数一起归零。
    private void DecayBuffs(long dtMs)
    {
        RagingRemainingMs = BardRolloutRules.Decay(RagingRemainingMs, dtMs);
        BattleVoiceRemainingMs = BardRolloutRules.Decay(BattleVoiceRemainingMs, dtMs);
        RadiantFinaleRemainingMs = BardRolloutRules.Decay(RadiantFinaleRemainingMs, dtMs);
        if (RadiantFinaleRemainingMs == 0)
            RadiantFinaleStacks = 0;
        SongRemainingMs = BardRolloutRules.Decay(SongRemainingMs, dtMs);
        if (SongRemainingMs == 0)
        {
            Song = BardSong.None;
            SongElapsedMs = 0;
            Repertoire = 0;
        }

        MuseRemainingMs = BardRolloutRules.Decay(MuseRemainingMs, dtMs);
        if (MuseRemainingMs == 0)
            MuseStacks = 0;

        BarrageRemainingMs = BardRolloutRules.Decay(BarrageRemainingMs, dtMs);
        HawksEyeRemainingMs = BardRolloutRules.Decay(HawksEyeRemainingMs, dtMs);
        BlastReadyRemainingMs = BardRolloutRules.Decay(BlastReadyRemainingMs, dtMs);
        ResonantReadyRemainingMs = BardRolloutRules.Decay(ResonantReadyRemainingMs, dtMs);
        EncoreReadyRemainingMs = BardRolloutRules.Decay(EncoreReadyRemainingMs, dtMs);
        if (EncoreReadyRemainingMs == 0)
            EncoreStacks = 0;
    }
}
