using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;

namespace AEAssist4.Simulation;

// 诗人的量谱模型：这份文件是诗人量谱知识的全部——槽位读写、效果、计时、字段、钳位、初值。
//
// 逐条对应它从世界里搬出来的那几处（搬的是行为，不是位置）：
//   * 效果施加（`Set` 活动歌／`Add` 灵魂之声／`Add` 诗心）与两个钳位（灵魂之声 ≤ 100、诗心按当前战歌取上限）；
//   * 歌计时的演化（`AdvanceGauge`：剩余递减，归零就结束歌、诗心归零）；
//   * 四个字段的读取（活动歌／灵魂之声／诗心／歌剩余）；
//   * 初值（`Reset()` 往世界里装的那份默认量谱）。
//
// 钳位的上下限是内容知识，出处是官方职业技能表与真机日志：
// 灵魂之声 0..100；诗心 放浪神 3／军神 4／贤者不显示层数（见 `MaxRepertoireFor`）。
// 它们不是宿主判定：发布器只查结构，字段取值一律照原样发布（`CombatFramePublisher.RejectGauge`），
// 所以这里钳住不是为了"让帧过闸"，而是为了让推演里出现的读数与真机上可能出现的读数同一个范围。
internal sealed class BardGaugeModel : JobGaugeModel
{
    /// <summary>灵魂之声上限；数值在 <see cref="BardGaugeFacts"/>，这里只是本文件的短名。</summary>
    private const int MaxSoulVoice = BardGaugeFacts.MaxSoulVoice;

    // 诗心上限按当前战歌分：真机日志与客户端说明都证实三首歌不是同一个上限——
    //   * 放浪神的小步舞曲：3 档（`<if([gnum68==23],...)>` 的说明写“最大档数：3档”），Pitch Perfect 按档数消费；
    //   * 军神的赞美歌：4 档（“最大档数：4档”），每档 4% 速度；
    //   * 贤者的叙事谣：不显示层数（真机整段 `rep=0`），诗心一到就即时把碎心箭复唱减 7.5 秒。
    // 之前统一写 4 是把军神的上界套到了另外两首上。数值本身在 `BardGaugeFacts`。
    private static byte MaxRepertoireFor(BardSong song) => (byte)BardGaugeFacts.MaxRepertoireFor(song);

    // 官方 Job Guide 7.5 的 Army's Muse 曲线：1/2/3/4 层分别加速 1% / 2% / 4% / 12%（不是每层 3%）。
    // 曲线本身在 `BardGaugeFacts`；这里只负责把"没有 Muse"折成 0。
    private static float MuseSpeedFor(byte stacks) => BardGaugeFacts.MuseSpeedFor(stacks);

    // 三首战歌期间每 3 秒判定一次、80% 概率给诗心。节拍是歌自己的 3 秒计时器（起唱/换歌时相位归零），
    // 不是目标身上的全局 DoT 节拍；DoT 跳伤只结算伤害。
    // 采样走 `SimulatedProcSampler`；下面的网格常量只为导出保留。
    // 数值在 `BardGaugeFacts`；这里只是短名。
    private const int ProcCycleLength = BardGaugeFacts.ProcCycleLength;
    private const int ProcSuccessesPerCycle = BardGaugeFacts.ProcSuccessesPerCycle;

    // 贤者的叙事谣的诗心不显示层数，效果是即时把碎心箭/死亡箭雨（与失血箭共用 grp=9）的复唱减 7.5 秒。
    // 数值在 `BardGaugeFacts`。
    private const ushort HeartbreakRecastGroup = BardGaugeFacts.HeartbreakRecastGroup;
    private const long BalladRecastReductionMs = BardGaugeFacts.BalladRecastReductionMs;

    // 78 级特性「军神的赞美歌效果提高」（Action 200286）有两条出口，官方 Job Guide 7.5
    //（"All descriptions are based on action attributes and bonuses attained by level 100"）
    // 把两条写在同一段里，逐字如下：
    //   * "While under the effect of Army's Paeon with at least one stack of Repertoire, singing Mage's Ballad
    //      or the Wanderer's Minuet will grant Army's Muse ... Duration: 10s"；
    //   * "Allowing the effect of Army's Paeon and accumulated stacks of Repertoire to expire without
    //      singing Mage's Ballad or the Wanderer's Minuet will grant Army's Ethos. Duration: 30s"，
    //      "While under the effect of Army's Ethos, singing Mage's Ballad or the Wanderer's Minuet will grant
    //      Army's Muse. Both ... require stacks of Repertoire, the number of which will determine the potency
    //      of the latter."
    //
    // 所以「军神自己到期不给任何东西」是错的：自然到期给 Army's Ethos 30 秒，
    // 它本身不带速度（词条只对 Muse 说 potency），作用是把到期那一刻的诗心层数存下来，让下一次
    // 唱贤者歌/放浪神歌照样能拿到 Muse。真机上这条是"把 Muse 推迟到团辅窗口"的唯一途径——没有它，
    // "晚点切歌"在推演里严格劣于"立刻切歌"，那个选择永远学不到。
    // 同一份事实在三处独立对上：官方 Job Guide 7.5（上面原文）、xivanalysis 的状态表
    //（`STATUSES/root/BRD.ts`：`ARMYS_MUSE` 1932 时长 10000、`ARMYS_ETHOS` 1933 时长 30000）、
    // 本仓的知识文档 `docs/ffxiv-brd-pve.md:135`（"Army's Ethos 30s — 后续切歌可继承 Muse 条件"）。
    //
    // 曲线按官方 Job Guide 7.5：1/2/3/4 层分别 1% / 2% / 4% / 12%，不是每层 3%。
    // 不是每层 3%：4 层 12%，1、2 层分别是 1%、2%。数值在 `BardGaugeFacts`。
    private const long MuseDurationMs = BardGaugeFacts.MuseDurationMs;
    private const byte MuseMaxStacks = BardGaugeFacts.MuseMaxStacks;

    // Army's Ethos 的持仓时长（30 秒，官方词条）。它只存层数、不给速度，所以不进 `ActionSpeedMultiplier`。
    private const long EthosDurationMs = BardGaugeFacts.EthosDurationMs;

    // Soul Voice 特性（80 级，官方 7.5 原文）："Increases Soul Voice Gauge by 5 each time Repertoire is granted."
    private const int SoulVoicePerRepertoire = BardGaugeFacts.SoulVoicePerRepertoire;

    // 军神的加护剩余时长（0 = 没有）。层数在唱新歌那一刻定死，之后不随诗心变。
    private long _museRemainingMs;
    private byte _museStacks;
    // Army's Ethos 剩余时长与它存下来的层数（军神自然到期时从诗心搬过来，0 = 没有）。
    private long _ethosRemainingMs;
    private byte _ethosStacks;

    private BardGauge? _gauge;

    // 已经判定了多少次。由歌自己的 3 秒计时器推进，不是 DoT 跳。
    private int _procTicks;

    // 当前这首歌已经走过的毫秒数（`SetSong` 时归零）。诗心判定按它的 3 秒边界走；
    // 45 秒自然到期那一次不判（边界严格小于歌时长）。
    private long _songElapsedMs;

    // 脚本化诗心的两个下标（只有声明了 `SimulatedProcScript` 才用）：
    //   `_songOrdinal` = 当前是第几首歌（1-based，按唱歌计；0 = 还没唱过）；
    //   `_scriptTicksInSong` = 这首歌开始以来已经判定了多少次（只数歌生效期间的判定）。
    // 与 `_procTicks` 分开：后者是全局判定数，内置 4/5 节拍不随换歌重置（既有行为，别动）。
    // 两个下标随量谱模型走：死亡换新模型（`ResetGaugeToStart`）时从新量谱那一首重新起数（见 `SimulatedProcScript`）。
    private int _songOrdinal = 1;
    private int _scriptTicksInSong;

    // 待世界取走的复唱推进（贤者诗心）。世界在 `AdvanceGauge` 之后取走并施加到复唱组。
    private ushort _pendingRecastGroup;
    private long _pendingRecastMs;

    public override JobGaugeKind Kind => JobGaugeKind.Bard;

    /// <summary>这首歌生效以来判定了几次（`WORLD songProc.checkIndex` 的模拟侧对应量；换歌/死亡归零；
    /// 当前只是模拟侧读数，未与真机探针对照）。</summary>
    public override int SongProcCount => _scriptTicksInSong;

    // 歌会到期，所以这个职业的计时要推。
    public override GaugeTimeScope TimeScope => GaugeTimeScope.Timers;

    /// <summary>默认量谱：模拟器的量谱来源一直只给诗人那一份（见 `DalamudMock/AGENTS.md` 约定 7）。</summary>
    public static JobGaugeModel CreateDefault() => new BardGaugeModel
    {
        _gauge = new BardGauge(BardSong.WanderersMinuet, 30_000, 2, 80, BardCoda.Wanderer, BardCoda.Mage, BardCoda.None)
    };

    /// <summary>
    /// 死亡把这一份量谱清空：歌/灵魂之声/诗心/尾声/军神加护与 Ethos 全部归零，脚本下标也回到"还没唱过"。
    /// 不是 `CreateDefault()`——那是训练跑道的初始资源，不是死亡后的空量谱。
    /// </summary>
    public override void ResetToEmpty()
    {
        // 必须是零值 `BardGauge`，不是 `default`：`_gauge` 是 `BardGauge?`，`default` 是 null，
        // 世界会当成"没有量谱"，之后所有量谱效果（包括唱歌）都被静默跳过。
        _gauge = new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None);
        _museRemainingMs = 0;
        _museStacks = 0;
        _ethosRemainingMs = 0;
        _ethosStacks = 0;
        _procTicks = 0;
        _songElapsedMs = 0;
        _songOrdinal = 0;
        _scriptTicksInSong = 0;
        _pendingRecastGroup = 0;
        _pendingRecastMs = 0;
    }

    public override void SetPayload(in JobGaugePayload payload)
    {
        _gauge = payload.Bard;
        // 换一份量谱 = 换一个局面（`SetGauge` 只在 setup/测试里调）。军神的加护是换歌那一刻的产物，
        // 不是量谱字段，跟着这份载荷一起清掉，否则"铺一个新局面"会带上上一局的加速。
        _museRemainingMs = 0;
        _museStacks = 0;
        _ethosRemainingMs = 0;
        _ethosStacks = 0;
        // 脚本下标也跟着这份载荷重新起数：铺进来的量谱里已经在唱 → 那首歌就是第 1 首；
        // 空量谱 → 还没唱过，第一次唱歌才是第 1 首。
        _songOrdinal = payload.Bard is { ActiveSong: not BardSong.None } ? 1 : 0;
        _scriptTicksInSong = 0;
        _songElapsedMs = 0;
    }

    public override JobGaugePayload GetPayload() =>
        new(JobGaugeKind.Bard, SimulatedGaugeRegistry.PayloadSchemaVersion, _gauge);

    public override void Apply(in SimulatedGaugeEffect effect)
    {
        // 没有诗人量谱时无从施加：效果是内容，量谱结构不在（别的职业、空槽位）时就没有那一项
        // 可改。这里不抛也不编一个量谱出来——静默跳过与"这个动作在这个环境下没有量谱后果"同义。
        if (_gauge is not { } bard)
            return;

        // 换歌清诗心（下面的 Set 分支），并让歌自己的 3 秒判定相位归零（`_songElapsedMs = 0`）。
        // 全局 DoT 时钟只负责跳伤，不再决定诗心判定。

        // 78 级特性的两条出口，都在"唱贤者歌 / 放浪神歌"这一刻结算（`GrantMuse` 里有逐条注释）：
        //   * 旧歌是军神且身上有诗心 → 按换歌前一瞬的层数给 Muse（10 秒）；
        //   * 身上有 Army's Ethos（军神自然到期存下来的）→ 按它存的层数给 Muse，并把 Ethos 用掉。
        // 读的是 `bard`（旧量谱），写入在下面的 switch 里——顺序反过来就只能读到归零后的诗心。
        if (effect.Kind == SimulatedGaugeEffectKind.Set
            && effect.Field.Id == SimulatedGaugeFieldId.ActiveSong
            && (BardSong)effect.Value is BardSong.MagesBallad or BardSong.WanderersMinuet)
        {
            GrantMuse(bard);
        }

        _gauge = effect.Kind switch
        {
            // Set：写入值。诗人只有活动歌这一条 Set，时长跟着一起起转，诗心归零——
            // 真机上换歌就是重新开始，诗心跟着新歌重攒。唱歌同时给这首歌的尾声（官方词条：
            // "Grants Mage's Coda, Army's Coda, or Wanderer's Coda upon singing ..."）。
            SimulatedGaugeEffectKind.Set when effect.Field.Id == SimulatedGaugeFieldId.ActiveSong => WithCoda(
                bard with
                {
                    ActiveSong = (BardSong)effect.Value,
                    SongRemainingMs = effect.DurationMs,
                    Repertoire = 0
                },
                CodaFor((BardSong)effect.Value)),
            SimulatedGaugeEffectKind.Add when effect.Field.Id == SimulatedGaugeFieldId.SoulVoice => bard with
            {
                SoulVoice = Clamp(bard.SoulVoice + effect.Delta, MaxSoulVoice)
            },
            // 获得诗心（九天连箭 +1）时同步灵魂之声；消耗诗心（Pitch Perfect -4）不加。
            SimulatedGaugeEffectKind.Add when effect.Field.Id == SimulatedGaugeFieldId.Repertoire =>
                effect.Delta > 0
                    ? GrantRepertoire(bard, effect.Delta)
                    : bard with { Repertoire = Clamp(bard.Repertoire + effect.Delta, MaxRepertoireFor(bard.ActiveSong)) },
            // 光明神的最终乐章消耗全部尾声：它的伤害加成与返场余音的威力都由"消耗了几种"决定，
            // 所以必须在施加 2964/3863 之前把尾声清掉（层数在清除之前的那份快照上读）。
            SimulatedGaugeEffectKind.ClearCodas => bard with
            {
                Coda1 = BardCoda.None,
                Coda2 = BardCoda.None,
                Coda3 = BardCoda.None
            },
            // 本职业没有这个字段：不改（与"效果不发生"同义）。
            _ => bard
        };

        // 每唱一首歌就是脚本里的下一首（1-based）。重复唱同一首也算新的一首：真机上换歌会清诗心、
        // 重新起转，脚本的"第几首歌"必须跟着这个动作走，而不是跟着歌的枚举值走。
        // 诗心判定相位在这里归零：歌自己的 3 秒计时器从 0 起算。
        if (effect.Kind == SimulatedGaugeEffectKind.Set
            && effect.Field.Id == SimulatedGaugeFieldId.ActiveSong)
        {
            _songElapsedMs = 0;
            if (effect.Value != (int)BardSong.None)
            {
                _songOrdinal++;
                _scriptTicksInSong = 0;
            }
        }
    }

    // 歌 → 它给的尾声。没在唱时不给任何尾声。
    private static BardCoda CodaFor(BardSong song) => song switch
    {
        BardSong.MagesBallad => BardCoda.Mage,
        BardSong.ArmysPaeon => BardCoda.Army,
        BardSong.WanderersMinuet => BardCoda.Wanderer,
        _ => BardCoda.None
    };

    // 唱贤者歌／放浪神歌这一刻，把 78 级特性的两条出口合并成一次 Muse 结算：
    //   1. 旧歌是军神且身上有诗心 → 层数 = 诗心（官方词条 "at least one stack of Repertoire"）；
    //   2. 身上有 Army's Ethos → 层数 = Ethos 存下来的那份，并把 Ethos 用掉
    //      （"singing Mage's Ballad or the Wanderer's Minuet will grant Army's Muse"——一次换歌换一次 Muse）。
    // 两条同时成立时取层数多的那一份：真机上 Ethos 来自"军神已经自然到期"，那一刻诗心已归零，两者不会真的
    // 同时给出不同层数；取大是防御性写法，不会造出比任一来源更高的加速。
    private void GrantMuse(in BardGauge gauge)
    {
        var stacks = gauge.ActiveSong == BardSong.ArmysPaeon ? gauge.Repertoire : 0;
        if (_ethosRemainingMs > 0 && _ethosStacks > 0)
        {
            stacks = Math.Max(stacks, _ethosStacks);
            _ethosRemainingMs = 0;
            _ethosStacks = 0;
        }

        if (stacks <= 0)
            return;

        _museStacks = (byte)Math.Min(stacks, MuseMaxStacks);
        _museRemainingMs = MuseDurationMs;
    }

    // 尾声最多三种；已经在身上就不再加一条，否则填第一个空槽。三个槽都满了只可能是数据错了——
    // 保持原样（不抛）：量谱是内容，坏一个字段不该把整帧打断。
    private static BardGauge WithCoda(BardGauge gauge, BardCoda coda)
    {
        if (coda == BardCoda.None)
            return gauge;
        if (gauge.Coda1 == coda || gauge.Coda2 == coda || gauge.Coda3 == coda)
            return gauge;
        if (gauge.Coda1 == BardCoda.None)
            return gauge with { Coda1 = coda };
        if (gauge.Coda2 == BardCoda.None)
            return gauge with { Coda2 = coda };
        if (gauge.Coda3 == BardCoda.None)
            return gauge with { Coda3 = coda };
        return gauge;
    }

    // 尾声种类数（派生字段，不是载荷里的独立槽位）。
    private static int CodaCountOf(in BardGauge gauge)
    {
        var count = 0;
        if (gauge.Coda1 != BardCoda.None) count++;
        if (gauge.Coda2 != BardCoda.None) count++;
        if (gauge.Coda3 != BardCoda.None) count++;
        return count;
    }

    public override void AdvanceTime(long deltaMs, long nowMs, ulong procSeed, SimulatedProcScript? procScript)
    {
        // 「军神的加护」独立于当前在唱什么：它恰恰是在换掉军神之后才成立的，所以要在
        // "没在唱歌就提前 return" 之前推它。Army's Ethos 同理（它是"军神到期之后"才有的东西）。
        if (_museRemainingMs > 0)
        {
            _museRemainingMs = Math.Max(0, _museRemainingMs - deltaMs);
            if (_museRemainingMs == 0)
                _museStacks = 0;
        }

        if (_ethosRemainingMs > 0)
        {
            _ethosRemainingMs = Math.Max(0, _ethosRemainingMs - deltaMs);
            if (_ethosRemainingMs == 0)
                _ethosStacks = 0;
        }

        if (_gauge is not { } bard || bard.ActiveSong == BardSong.None)
            return;

        // 诗心判定按歌自己的 3 秒计时器走：起唱/换歌时 `_songElapsedMs` 归零，边界 3、6、…
        // 每个边界判一次；严格小于歌时长（45 s 的 15 个边界里，45.0 s 那次不判，剩 14 次）。
        var songEndElapsed = _songElapsedMs + bard.SongRemainingMs;
        var newElapsed = _songElapsedMs + deltaMs;
        var judgeUntil = Math.Min(newElapsed, songEndElapsed - 1);
        if (judgeUntil >= GlobalProcIntervalMs)
        {
            var firstBoundary = (_songElapsedMs / GlobalProcIntervalMs) + 1;
            var lastBoundary = judgeUntil / GlobalProcIntervalMs;
            for (var boundary = firstBoundary; boundary <= lastBoundary; boundary++)
            {
                // 判定的绝对时刻 = 这一段结束的世界时钟 − 这一段末尾到那个边界的距离。
                // 必须换算成绝对时刻：语义键靠它跨歌唯一（歌内序号两首歌会撞车），
                // 而"这一段切了几刀"绝不能影响键——否则同一场战斗会因为 `Advance` 的粒度不同
                // 拿到不同的运气，那是可复现性以外最坏的一种不确定性。
                var atMs = nowMs - (newElapsed - (boundary * GlobalProcIntervalMs));
                JudgeRepertoire(procScript, procSeed, atMs, (int)boundary);
            }
        }

        var remaining = bard.SongRemainingMs - deltaMs;
        // 到期必须结束歌（活动歌回 None、诗心归零），而不是把剩余钳到 0 却仍报那首歌：
        // 后者会让推演里这首歌永远在生效，换歌的规则（`OgcdSongRules.AdvanceSongCycle`）永远不触发。
        if (remaining <= 0)
        {
            var expired = _gauge ?? bard;
            // 军神自然到期（没有换歌）且身上还有诗心 → 存成 Army's Ethos（30 秒）。
            // 这是"把 Muse 推迟到团辅窗口"的唯一途径，官方词条见文件头上那段。
            if (expired.ActiveSong == BardSong.ArmysPaeon && expired.Repertoire > 0)
            {
                _ethosStacks = Math.Min(expired.Repertoire, MuseMaxStacks);
                _ethosRemainingMs = EthosDurationMs;
            }

            _gauge = expired with { ActiveSong = BardSong.None, SongRemainingMs = 0, Repertoire = 0 };
            _songElapsedMs = 0;
            return;
        }

        _songElapsedMs = newElapsed;
        // 判定可能刚改过诗心/灵魂之声：用当前量谱写剩余时间，不能拿判定前的 `bard` 快照覆盖。
        if (_gauge is { } current)
            _gauge = current with { SongRemainingMs = remaining };
    }

    /// <summary>歌的 3 秒计时器走过一个边界。数值在 <see cref="BardGaugeFacts"/>。</summary>
    private const long GlobalProcIntervalMs = BardGaugeFacts.SongProcIntervalMs;

    // 歌的 3 秒计时器判了一次。
    //
    // 没脚本就采样：`(seed, SongRepertoire, 绝对时刻, 歌内边界序号)` 决定这一次给不给。
    // 键落在绝对时刻上而不是调用序号上，于是"这一刀 Advance 切多细"、"前面多打了几发"
    // 都不会平移运气（错配陷阱）。
    // 判定结果是独立伯努利（80%），不是"每 5 次给前 4 次"的网格：
    // 后者均值对，但方差、连击长度与相邻相关全错，而这正是策略要应对的。
    // 有脚本：这一次给不给完全由 `RepertoirePerSong[第几首歌][这首歌的第几次判定]` 决定；越界 = 不给。
    // 放浪神/军神加层（各自钳位），贤者不加层而是把碎心箭那一组的复唱往前推 7500ms。
    private void JudgeRepertoire(SimulatedProcScript? procScript, ulong procSeed, long atMs, int boundary)
    {
        if (_gauge is not { } bard || bard.ActiveSong == BardSong.None)
            return;

        var tickInSong = _scriptTicksInSong++;
        _procTicks++;
        var granted = procScript is { RepertoirePerSong.Count: > 0 } script
            ? ScriptedGrant(script, tickInSong)
            : SimulatedProcSampler.Judge(
                procSeed,
                SimulatedProcSource.SongRepertoire,
                atMs,
                boundary,
                BardGaugeFacts.ProcPermille,
                SimulatedProcSampler.Permille);

        if (!granted)
            return;

        // 自然判定与九天连箭共用获得诗心的后果，不按来源分两套机制。
        _gauge = GrantRepertoire(bard, 1);
    }

    // 脚本里这一跳的判决。不分配：只读两个下标，不做子集/切片。
    // `_songOrdinal` 是 1-based（0 = 还没唱过）；越界（脚本没有这首歌/这一跳）按"不给"处理。
    private bool ScriptedGrant(SimulatedProcScript script, int tickInSong)
    {
        var songIndex = _songOrdinal - 1;
        var songs = script.RepertoirePerSong;
        if ((uint)songIndex >= (uint)songs.Count)
            return false;

        var ticks = songs[songIndex];
        return (uint)tickInSong < (uint)ticks.Count && ticks[tickInSong];
    }

    // 获得诗心是一次事件，不等于可见层数的增加：军神/放浪神满层仍给灵魂之声。
    // 贤者的同一事件即时减复唱而不存层数；自然判定与九天连箭都走这里。
    private BardGauge GrantRepertoire(in BardGauge gauge, int stacks)
    {
        if (stacks <= 0 || gauge.ActiveSong == BardSong.None)
            return gauge;
        if (gauge.ActiveSong == BardSong.MagesBallad)
        {
            _pendingRecastGroup = HeartbreakRecastGroup;
            _pendingRecastMs += BalladRecastReductionMs * stacks;
        }
        return gauge with
        {
            Repertoire = Clamp(gauge.Repertoire + stacks, MaxRepertoireFor(gauge.ActiveSong)),
            SoulVoice = Clamp(gauge.SoulVoice + (SoulVoicePerRepertoire * stacks), MaxSoulVoice)
        };
    }

    // 下一条诗心判定边界。歌内第 3、6、… 秒各判一次；正好落在歌结束那一刻的边界不判
    // （与 `AdvanceTime` 的 `judgeUntil = min(末尾, 歌结束−1)` 同口径），所以那种情况返回"没有"。
    public override long NextProcAtMs(long nowMs)
    {
        if (_gauge is not { } gauge || gauge.ActiveSong == BardSong.None)
            return long.MaxValue;

        var songEndElapsed = _songElapsedMs + gauge.SongRemainingMs;
        var next = ((_songElapsedMs / GlobalProcIntervalMs) + 1) * GlobalProcIntervalMs;
        if (next >= songEndElapsed)
            return long.MaxValue;
        return nowMs + (next - _songElapsedMs);
    }

    // 量谱自己的定时边界：歌结束、Army's Muse 到期、Army's Ethos 到期。三者都会改动作速度或资源读法，
    // 值得在事件时刻求值一次，而不是等下一次固定步进顺带看见。
    public override long NextTimerBoundaryAtMs(long nowMs)
    {
        var next = long.MaxValue;
        if (_museRemainingMs > 0)
            next = Math.Min(next, nowMs + _museRemainingMs);
        if (_ethosRemainingMs > 0)
            next = Math.Min(next, nowMs + _ethosRemainingMs);
        if (_gauge is { ActiveSong: not BardSong.None } gauge && gauge.SongRemainingMs > 0)
            next = Math.Min(next, nowMs + gauge.SongRemainingMs);
        return next;
    }

    public override bool TryTakeRecastAdvance(out ushort recastGroup, out long advanceMs)
    {
        if (_pendingRecastMs <= 0)
        {
            recastGroup = 0;
            advanceMs = 0;
            return false;
        }

        recastGroup = _pendingRecastGroup;
        advanceMs = _pendingRecastMs;
        _pendingRecastMs = 0;
        return true;
    }

    // 官方 Job Guide 与真机：只有军神的赞美歌给 4%/层的读条与复唱加速（最多 4 层）。
    // 放浪神的小步舞曲的诗心是 Pitch Perfect 的档数，贤者的叙事谣的诗心是即时减复唱——两首都不改 GCD 速度。
    //
    // 78 级之后还有第二条加速来源「军神的加护」（换歌时按诗心层数 1/2/4/12%）。两条不会同时生效
    // （加护只在离开军神之后），所以这里按"军神在唱 → 看层数；否则 → 看加护"取值。
    // Army's Ethos 不加进来：官方词条只给 Muse 写 potency，Ethos 是把层数存下来等下一次切歌用。
    public override float ActionSpeedMultiplier
    {
        get
        {
            if (_gauge is { ActiveSong: BardSong.ArmysPaeon, Repertoire: > 0 } paeon)
                return MathF.Max(0.84f, 1f - 0.04f * paeon.Repertoire);
            if (_museRemainingMs > 0 && _museStacks > 0)
                return MathF.Max(0.88f, 1f - MuseSpeedFor(_museStacks));
            return 1f;
        }
    }

    /// <summary>
    /// 读一个字段。两条路，顺序不能反：
    /// <list type="number">
    /// <item>先在 <see cref="TryReadFieldOf"/> 里查——那四个字段（活动歌／灵魂之声／诗心／歌剩余）
    /// 与尾声种类数都能从 <see cref="BardGauge"/> 载荷本身算出来，与模型有没有在跑无关；</item>
    /// <item>载荷里没有的（Army's Muse 与 Army's Ethos 的层数/剩余）读本模型的私有字段——
    /// 它们是世界侧状态，`BardGauge` 这个契约载荷里根本没有这两项。</item>
    /// </list>
    ///
    /// <para>
    /// 为什么第二条不能塞进静态版：静态版被 `SimulatedGaugeRegistry.TryReadField` 用来对着
    /// "这一发落下之前的那份载荷"判条件（例如"有诗心才能打完美音调"）。那种判定必须只认载荷，
    /// 否则"未来某一刻才成立的条件"会被当前模型的私有计时器污染。所以静态版对这四个新 id
    /// 一律返回 false（读不到 ≠ 等于 0），私有状态只在实例这条路上出来。
    /// </para>
    ///
    /// <para>
    /// 这两组读数只读：它们不参与 `Apply`/`AdvanceTime` 的任何判定，也没有任何写入口。
    /// 世界仍是 `Advance` 唯一演化，推演侧的 Muse/Ethos 不会因为有人读了一眼就变。
    /// </para>
    /// </summary>
    public override bool TryReadField(SimulatedGaugeFieldId field, out int value)
    {
        if (TryReadFieldOf(_gauge, field, out value))
            return true;

        switch (field)
        {
            case SimulatedGaugeFieldId.MuseStacks:
                value = _museStacks;
                return true;
            case SimulatedGaugeFieldId.MuseRemainingMs:
                value = (int)Math.Clamp(_museRemainingMs, 0, int.MaxValue);
                return true;
            case SimulatedGaugeFieldId.EthosStacks:
                value = _ethosStacks;
                return true;
            case SimulatedGaugeFieldId.EthosRemainingMs:
                value = (int)Math.Clamp(_ethosRemainingMs, 0, int.MaxValue);
                return true;
            default:
                value = 0;
                return false;
        }
    }

    /// <summary>
    /// 从一个指定的诗人槽位里读字段。静态版：条件判定要对着"这一发落下之前"那份载荷判，
    /// 它不该为此去改任何模型的当前状态——把载荷当参数收进来，就完全没有"谁改了谁"的问题
    ///（世界侧的读法见 `SimulatedGaugeRegistry.TryReadField`）。
    /// <para>
    /// 只回答载荷里有的字段。 Army's Muse / Army's Ethos 的层数与剩余不在 `BardGauge` 里，
    /// 这里对那四个 id 返回 false（走实例路径才有）；把私有计时器读进条件判定会让
    /// "这一发落下之前"这个语义失真。
    /// </para>
    /// </summary>
    public static bool TryReadFieldOf(BardGauge? gauge, SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        if (gauge is not { } bard)
            return false;

        switch (field)
        {
            case SimulatedGaugeFieldId.ActiveSong:
                value = (int)bard.ActiveSong;
                return true;
            case SimulatedGaugeFieldId.SoulVoice:
                value = bard.SoulVoice;
                return true;
            case SimulatedGaugeFieldId.Repertoire:
                value = bard.Repertoire;
                return true;
            case SimulatedGaugeFieldId.SongRemainingMs:
                value = (int)Math.Clamp(bard.SongRemainingMs, 0, int.MaxValue);
                return true;
            // 派生字段：三种尾声里有几种在身上。
            case SimulatedGaugeFieldId.CodaCount:
                value = CodaCountOf(bard);
                return true;
            default:
                return false;
        }
    }

    /// <summary>复制一份诗人量谱状态（含 DoT 判定的相位、脚本下标、待施加的复唱推进与军神的加护）。</summary>
    public override JobGaugeModel Clone() => new BardGaugeModel
    {
        _gauge = _gauge,
        _procTicks = _procTicks,
        _songElapsedMs = _songElapsedMs,
        _songOrdinal = _songOrdinal,
        _scriptTicksInSong = _scriptTicksInSong,
        _pendingRecastGroup = _pendingRecastGroup,
        _pendingRecastMs = _pendingRecastMs,
        _museRemainingMs = _museRemainingMs,
        _museStacks = _museStacks,
        _ethosRemainingMs = _ethosRemainingMs,
        _ethosStacks = _ethosStacks
    };

    // 先按有符号算，再夹回允许的范围——与 `ClampHp` 同一个形状。
    private static byte Clamp(int value, byte max) => (byte)Math.Clamp(value, 0, max);
}

// 诗人量谱效果的具名写法：内容那一侧（技能表、累积规则）用它们声明"这个技能怎么改诗人量谱"。
//
// 它们就是 `SimulatedGaugeEffect.Set` / `Add` 套上诗人字段的结果——留着是因为技能表与测试读起来更直白
//（`SetSong(WanderersMinuet, 45_000)` 比 `Set(ActiveSong, 3, 45_000)` 更像一句话）。加新职业时照这个
// 形状给那个职业写一组具名工厂即可；`SimulatedGaugeEffect` 本身不认识任何职业。
public static class BardGaugeEffects
{
    /// <summary>设置活动歌与其时长。诗心归零、歌计时起转——真机上换歌就是这个后果。</summary>
    public static SimulatedGaugeEffect SetSong(BardSong song, long durationMs) =>
        SimulatedGaugeEffect.Set(SimulatedGaugeField.ActiveSong, (int)song, durationMs);

    /// <summary>按增量改灵魂之声。施加时钳到已知内容上界。</summary>
    public static SimulatedGaugeEffect AddSoulVoice(int delta) =>
        SimulatedGaugeEffect.Add(SimulatedGaugeField.SoulVoice, delta);

    /// <summary>按增量改诗心。施加时钳到已知内容上界。</summary>
    public static SimulatedGaugeEffect AddRepertoire(int delta) =>
        SimulatedGaugeEffect.Add(SimulatedGaugeField.Repertoire, delta);

    /// <summary>消耗全部尾声（光明神的最终乐章）。伤害加成与返场余音的威力都按"消耗了几种"决定。</summary>
    public static SimulatedGaugeEffect ClearCodas() => SimulatedGaugeEffect.ClearCodas();
}
