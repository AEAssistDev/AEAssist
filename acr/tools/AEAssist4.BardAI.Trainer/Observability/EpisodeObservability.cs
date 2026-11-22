using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 逐帧装配九项读数。**只读**：每个字段都从世界/策略已有的只读面取，不写任何状态。
///
/// <para>
/// 采样口径：读数在 `Evaluate`（调度器执行之后、同一毫秒）上取，`dt` 用相邻两次求值的时刻差，
/// 所以累积量（DoT 存活、buff 交叠）的单位是"求值覆盖的毫秒"，不是墙钟。
/// </para>
/// </summary>
internal sealed class EpisodeObservability
{
    // 状态快照的栈外缓冲（每帧复用；世界报"放不下"时整帧跳过，不猜）。
    private const int StatusCapacity = 512;

    // 单帧 dt 的上限：事件驱动的栅格里偶发长间隔（窗口/死亡）不该把累积量撑大。
    private const long MaxStepMs = 1_000;

    private readonly StatusSnapshot[] _statuses = new StatusSnapshot[StatusCapacity];

    private readonly List<SongCutReading> _cuts = new(16);
    private readonly List<ActionLockReading> _locks = new(8);
    private readonly Dictionary<BardSong, long> _lastSongCastMs = new();
    private readonly Dictionary<string, long> _lapseByPair = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, (int Count, float PeakMs, long SpanMs)> _lockByAction = new();
    private readonly DotSnapshotHistogram _dotHistogram = new();

    private long? _lastAtMs;
    private BardSong? _song;
    private long _songStartMs = -1;
    private long _songLapseMs;
    private int _songLapseCount;

    // 死亡窗（世界时刻，左闭右开）。死亡期间世界会清掉自身状态、歌也交不出去，那段"无歌"
    // 不是策略失误；统计断档时从 `[上一首到期, 下一首落地)` 里剔掉它。复活后真没续上的空档照记。
    private readonly List<(long StartMs, long EndMs)> _deathWindows = [];
    private long _deadSinceMs = -1;

    private int _ppStacks1;
    private int _ppStacks2;
    private int _ppStacks3;
    private int _rfCodas1;
    private int _rfCodas2;
    private int _rfCodas3;
    private int _encoreTier1;
    private int _encoreTier2;
    private int _encoreTier3;

    private long _ragingOverlapMs;
    private long _voiceOverlapMs;
    private long _finaleOverlapMs;
    private long _potionOverlapMs;

    // 死亡恢复矩阵的主读数（`dotDowntimeMs`）：活着、目标可选中、但两条 DoT 没有同时挂着。
    // 口径与折帧逻辑在 `DeathRecoveryDotDowntime`，这里只负责逐帧喂事实。
    private long _dotDowntimeMs;

    private bool _hasPolicyState;
    private long _gapMs;
    private int _skippedFrames;

    private bool _lockActive;
    private long _lockStartMs;
    private float _lockPeakMs;
    private uint _lastSubmittedActionId;
    private uint _lockActionId;

    // 提交那一帧的读数是在动作落地之后取的（世界已扣层/扣尾声），所以层数要用**上一帧**的值：
    // 那才是这一发施放前的量谱。PP 会消耗全部诗心、返场余音会消耗全部尾声，只看事后值就恒为 0。
    private int _prevRepertoire;
    private int _prevCodas;

    // 返场余音的档位来自光明神施加的 3863 层数（尾声在光明神那一发就被清空，事后读 Coda 恒为 0）。
    // 同样用上一帧的值：这一发落地时状态已经被吃掉了。
    private int _prevEncoreTier;
    private int _encoreTierThisFrame;

    // 每发伶牙俐齿锁进去的那份倍率（两条 DoT 各一个）。判据换成快照差价之后，"这一发锁的是 1.00
    // 还是 1.15"必须能从读数里直接看见——直方图只说明平均，不说明哪一发在什么倍率下放行。
    // 提交当帧的状态快照还是**施放前**的（世界下一帧才把新 DoT 写进目标），所以先挂一笔待取，
    // 下一帧读到新快照再落账。
    private readonly List<IronJawsSnapshotReading> _ironJaws = new(8);
    private long _pendingIronJawsAtMs = -1;
    private ulong _pendingIronJawsTarget;
    private bool _pendingIronJawsSeen;

    // 歌的切点余量（策略容差；本场取策略当时的那一份，缺省 = 出厂值）。
    private long _weaveLeadMs = BardPolicyParameters.Default.SongCutWeaveLeadMs;

    // 歌轴切点提前量（按 `BardSong` 下标；null = 没有排班表，退回 `BardSongCycle` 的默认值）。
    // 读排班表而不是默认值：歌轴余量一改，军神的提前量就从 11 000 变 8 500，
    // 读数若还按默认值算，`margin` 会凭空好看（或难看）2.5 秒，而报告里同时印着排班表的
    // `song 116 8500` 行——两处必须同源。
    private long[]? _songLeadMs;

    /// <summary>开跑时钉一次容差：排班表可能在场上被换掉，读数要跟当时生效的那份走。</summary>
    /// <param name="weaveLeadMs">切点容差（`BardPolicyParameters.SongCutWeaveLeadMs`）。</param>
    /// <param name="songAxis">生效的歌轴排班（null/空 = 用 <see cref="BardSongCycle"/> 的默认提前量）。</param>
    public void Begin(long weaveLeadMs, IReadOnlyList<SongAxisStep>? songAxis = null)
    {
        _weaveLeadMs = weaveLeadMs;
        _songLeadMs = PinSongLeads(songAxis);
    }

    // 把排班表的"动作 id → 提前量"落到按歌下标查的数组上。
    private static long[]? PinSongLeads(IReadOnlyList<SongAxisStep>? songAxis)
    {
        if (songAxis is null || songAxis.Count == 0)
            return null;

        var leads = new long[Enum.GetValues<BardSong>().Length];
        foreach (var step in songAxis)
        {
            if (!BardActions.TryFindByCanonicalId(step.ActionId, out var action))
                continue;
            if (SongOf(action) is not { } song)
                continue;
            leads[(int)song] = step.CutLeadMs;
        }

        return leads;
    }

    // 三首团辅歌自己的动作 → 量谱里的歌枚举（排班表只可能排这三首）。
    private static BardSong? SongOf(BardAction action) => action switch
    {
        BardAction.WanderersMinuet => BardSong.WanderersMinuet,
        BardAction.MagesBallad => BardSong.MagesBallad,
        BardAction.ArmysPaeon => BardSong.ArmysPaeon,
        _ => null
    };

    // 这首的切点提前量：排班表有就用排班表，没有就退回默认周期。
    private long LeadFor(BardSong song)
    {
        var index = (int)song;
        return _songLeadMs is { } leads && index >= 0 && index < leads.Length && leads[index] > 0
            ? leads[index]
            : BardSongCycle.CutLeadMs(song);
    }

    /// <summary>逐帧入口：`hasState` 为 false 时（没有策略）只记世界侧读数，`coda` 报 n/a。</summary>
    public void Observe(
        long atMs,
        SimulatedCombatWorld world,
        in PlannerState state,
        bool hasState,
        uint? submittedActionId)
    {
        var rawDt = _lastAtMs is { } last ? atMs - last : 0;
        var dt = Math.Clamp(rawDt, 0, MaxStepMs);
        if (rawDt > MaxStepMs)
            _gapMs += rawDt - MaxStepMs;
        _lastAtMs = atMs;
        TrackDeathWindow(atMs, world.IsPlayerDead);
        _encoreTierThisFrame = 0;
        _hasPolicyState |= hasState;

        var statusesOk = ObserveStatuses(dt, atMs, world);
        if (!statusesOk)
        {
            // 快照取不到的那一帧，DoT/buff 的存活时长就丢了：把它记进 gap，读数不静默变小。
            _skippedFrames++;
            _gapMs += dt;
        }

        if (submittedActionId is { } actionId)
        {
            _lastSubmittedActionId = actionId;
            if (BardActions.TryFindByCanonicalId(actionId, out var action))
                ObserveSubmission(atMs, world, action, hasState);
        }

        ObserveLock(atMs, world, submittedActionId);

        // 记下这一帧结束时的量谱，供下一发（下一帧提交）读"施放前"的层数。
        _prevRepertoire = world.Repertoire;
        _prevCodas = hasState ? ReadCodas(in state) : 0;
        _prevEncoreTier = _encoreTierThisFrame;
    }

    // 状态面的两件事：DoT 快照直方图（按存活毫秒）与爆发 buff × 团辅支援窗的交叠。
    // 返回 false = 这一帧的状态快照没取到。
    private bool ObserveStatuses(long dt, long atMs, SimulatedCombatWorld world)
    {
        if (!world.TryCopyStatuses(_statuses, out var count))
            return false;
        var playerId = world.Player.ObjectId;
        var support = world.PartySupportActive;

        // `dotDowntimeMs` 只看"当前目标"：活着、它可选中、但两条 DoT 没同时挂着。
        // 目标读不到（没有当前目标 / 已消失）就不算停摆——那是没得打，不是漏刷新。
        var targetId = world.CurrentTargetObjectId;
        var targetSelectable = false;
        if (!world.IsPlayerDead
            && targetId is { } objectId
            && world.TryReadLiveEntity(objectId, out var target))
            targetSelectable = target.IsTargetable == true && target.IsDead == false;
        var causticUp = false;
        var stormUp = false;

        var raging = false;
        var voice = false;
        var finale = false;
        var potion = false;
        for (var index = 0; index < count; index++)
        {
            var status = _statuses[index];
            if (targetId is { } currentTarget
                && status.TargetObjectId == currentTarget
                && (status.RemainingMs ?? 0) > 0)
            {
                if (status.StatusId == BardStatusIds.CausticBite)
                    causticUp = true;
                else if (status.StatusId == BardStatusIds.Stormbite)
                    stormUp = true;
            }

            if (status.TargetObjectId == playerId)
            {
                switch (status.StatusId)
                {
                    case BardStatusIds.RagingStrikes:
                        raging = true;
                        break;
                    case BardStatusIds.BattleVoice:
                        voice = true;
                        break;
                    case BardStatusIds.RadiantFinale:
                        finale = true;
                        break;
                    case BardStatusIds.RadiantEncoreReady:
                        _encoreTierThisFrame = status.Stacks ?? 0;
                        break;
                    case BardStatusIds.Potion:
                        potion = true;
                        break;
                }

                continue;
            }

            if (status.StatusId is not (BardStatusIds.CausticBite or BardStatusIds.Stormbite))
                continue;
            if ((status.RemainingMs ?? 0) <= 0)
                continue;
            if (dt <= 0)
                continue;

            var multiplier = 1.0;
            if (world.TryGetStatusSnapshotMultiplier(status.StatusId, (uint)status.TargetObjectId, out var snapshot))
                multiplier = snapshot;
            _dotHistogram.Add(dt, multiplier);
        }

        ResolveIronJawsSnapshot(world, count);

        _dotDowntimeMs = DeathRecoveryDotDowntime.Accumulate(
            _dotDowntimeMs,
            new DotDowntimeFrame(dt, !world.IsPlayerDead, targetSelectable, causticUp, stormUp));

        if (!support || dt <= 0)
            return true;
        if (raging)
            _ragingOverlapMs += dt;
        if (voice)
            _voiceOverlapMs += dt;
        if (finale)
            _finaleOverlapMs += dt;
        if (potion)
            _potionOverlapMs += dt;
        return true;
    }

    // 一发成功的提交：歌切点 / PP 层数 / 终章尾声数 / 返场余音档位。
    private void ObserveSubmission(long atMs, SimulatedCombatWorld world, BardAction action, bool hasState)
    {
        if ((BardActions.Of(action).Tags & BardActionTag.Song) != 0)
        {
            ObserveSongCast(atMs, ToSong(action));
            return;
        }

        switch (action)
        {
            case BardAction.PitchPerfect:
                switch (_prevRepertoire)
                {
                    case <= 1:
                        _ppStacks1++;
                        break;
                    case 2:
                        _ppStacks2++;
                        break;
                    default:
                        _ppStacks3++;
                        break;
                }

                break;
            case BardAction.RadiantFinale when hasState:
                switch (_prevCodas)
                {
                    case <= 1:
                        _rfCodas1++;
                        break;
                    case 2:
                        _rfCodas2++;
                        break;
                    default:
                        _rfCodas3++;
                        break;
                }

                break;
            // 返场余音的档位读的是世界身上的 3863 层数（不是策略状态），所以没有策略的场次也照常记。
            case BardAction.RadiantEncore:
                switch (_prevEncoreTier)
                {
                    case <= 1:
                        _encoreTier1++;
                        break;
                    case 2:
                        _encoreTier2++;
                        break;
                    default:
                        _encoreTier3++;
                        break;
                }

                break;
            // 这一发锁了什么倍率，只有世界那边的快照知道；当帧还没写进去，挂到下一帧取。
            case BardAction.IronJaws:
                _pendingIronJawsAtMs = atMs;
                if (world.CurrentTargetObjectId is { } targetObjectId)
                    _pendingIronJawsTarget = targetObjectId;
                _pendingIronJawsSeen = false;
                break;
        }
    }

    private static int ReadGauge(in PlannerState state, PlanGaugeField field) =>
        BardMechanics.GaugeOf(in state, field);    // 尾声三格各一位，CodaCount 由它们派生（不另读一个可能对不上的总数）。
    private static int ReadCodas(in PlannerState state)
    {
        var count = 0;
        if (ReadGauge(in state, PlanGaugeField.CodaMage) > 0)
            count++;
        if (ReadGauge(in state, PlanGaugeField.CodaArmy) > 0)
            count++;
        if (ReadGauge(in state, PlanGaugeField.CodaWanderer) > 0)
            count++;
        return count;
    }

    // 上一发伶牙俐齿到底锁了多少：在它**落地之后**的那一帧，从世界读两条 DoT 的快照倍率。
    // 只认那一发自己的目标（`_pendingIronJawsTarget`），两条 DoT 各记一个；读不到的那条留 -1。
    private void ResolveIronJawsSnapshot(SimulatedCombatWorld world, int count)
    {
        if (_pendingIronJawsAtMs < 0)
            return;

        var caustic = -1.0;
        var storm = -1.0;
        for (var index = 0; index < count; index++)
        {
            var status = _statuses[index];
            if (status.TargetObjectId != _pendingIronJawsTarget || (status.RemainingMs ?? 0) <= 0)
                continue;
            if (status.StatusId is not (BardStatusIds.CausticBite or BardStatusIds.Stormbite))
                continue;
            if (!world.TryGetStatusSnapshotMultiplier(status.StatusId, (uint)status.TargetObjectId, out var snapshot))
                continue;

            if (status.StatusId == BardStatusIds.CausticBite)
                caustic = snapshot;
            else
                storm = snapshot;
        }

        // 两条都没读到：要么这一发没落地（被打断 / 目标没了），要么这一帧世界还没写进去。
        // 等下一帧；超过一个 GCD 槽就不再等——否则这笔账会挂到后面某一发身上，读数会张冠李戴。
        if (caustic < 0 && storm < 0)
        {
            // 只再等一帧：下一帧还没读到，就认作"这一发没落地"，不把读数挂到后面某一发身上。
            if (_pendingIronJawsSeen)
                _pendingIronJawsAtMs = -1;
            else
                _pendingIronJawsSeen = true;
            return;
        }

        _ironJaws.Add(new IronJawsSnapshotReading(_pendingIronJawsAtMs, caustic, storm));
        _pendingIronJawsAtMs = -1;
        _pendingIronJawsSeen = false;
    }


    // 一次切歌：断档 = 上一首到期之后才落地，且**只算活着的那段**；复唱余量 = 切点 due − 该歌上次施放 + 120 秒。
    private void ObserveSongCast(long atMs, BardSong song)
    {
        // 第一首没有"上一首"，也没有切点可言：只记起唱，不出读数。
        if (_songStartMs < 0)
        {
            _lastSongCastMs[song] = atMs;
            _song = song;
            _songStartMs = atMs;
            return;
        }

        var pair = PairName(_song!.Value, song);
        var expiry = _songStartMs + BardSongCycle.SongDurationMs;
        // 断档只记"活着却没歌"的毫秒：死亡窗口里唱不了歌（世界清状态、也交不出歌），
        // 那一段不是策略失误。剩下的才是真的空档，照实计入，不归零。
        var lapse = Math.Max(0, atMs - expiry) - DeadOverlapMs(expiry, atMs);
        if (lapse > 0)
        {
            _songLapseMs += lapse;
            _songLapseCount++;
            _lapseByPair[pair] = _lapseByPair.GetValueOrDefault(pair) + lapse;
        }

        // 切点 due 用上一首的截止提前量推出（取排班表那一份，见 <see cref="Begin"/>）；
        // ready 是**这首**的复唱就绪时刻，两者之差就是"这一刀是不是抢在复唱之前"
        // （负数会被 BardScheduler 判非法并整条歌轴搁置 5 秒，成因见 `BardSongCycle.DefaultCycleSlackMs`）。
        var dueMs = expiry - LeadFor(_song.Value) - _weaveLeadMs;
        long? margin = null;
        var readyMs = -1L;
        if (_lastSongCastMs.TryGetValue(song, out var lastCast))
        {
            readyMs = lastCast + BardSongCycle.CycleMs;
            margin = dueMs - readyMs;
        }

        _cuts.Add(new SongCutReading(atMs, pair, dueMs, readyMs, margin, lapse));
        _lastSongCastMs[song] = atMs;
        _song = song;
        _songStartMs = atMs;
    }

    // 记死亡窗：进入时记起点，离开时闭合。观测层只在帧上看到翻转（帧落在世界里的事件点之后），
    // 所以边界取"第一次看到 dead 的那一帧"——最多差一帧，且只影响被迫空档的归属，不改门的判据。
    private void TrackDeathWindow(long atMs, bool dead)
    {
        if (dead)
        {
            if (_deadSinceMs < 0)
            {
                _deadSinceMs = atMs;
            }
            return;
        }

        if (_deadSinceMs < 0)
            return;
        _deathWindows.Add((_deadSinceMs, atMs));
        _deadSinceMs = -1;
    }

    // `[fromMs, toMs)` 落在已闭合死亡窗里的毫秒数。
    private long DeadOverlapMs(long fromMs, long toMs)
    {
        var overlap = 0L;
        foreach (var window in _deathWindows)
        {
            var lo = Math.Max(fromMs, window.StartMs);
            var hi = Math.Min(toMs, window.EndMs);
            if (hi > lo)
                overlap += hi - lo;
        }

        return overlap;
    }

    // 动画锁：锁从 0 变正的那一刻归到当帧下发的动作上，闭合时记下峰值与持续时间。
    //
    // 世界只持一段"剩余锁"（`AnimationLock`），相邻动作的锁会叠在同一个数上；所以在每次新动作
    // 落地的时刻把上一段切掉，否则"GCD 后紧跟 oGCD"会被并成一段超长锁、峰值也会归错动作。
    private void ObserveLock(long atMs, SimulatedCombatWorld world, uint? submittedActionId)
    {
        var lockMs = world.AnimationLock;
        if (_lockActive && submittedActionId is not null)
            CloseLock(atMs);
        if (lockMs <= 0f)
        {
            if (_lockActive)
                CloseLock(atMs);
            return;
        }

        if (!_lockActive)
        {
            _lockActive = true;
            _lockStartMs = atMs;
            _lockActionId = submittedActionId ?? _lastSubmittedActionId;
            _lockPeakMs = lockMs;
            return;
        }

        if (lockMs > _lockPeakMs)
            _lockPeakMs = lockMs;
    }

    private void CloseLock(long atMs)
    {
        _lockActive = false;
        var span = atMs - _lockStartMs;
        var existing = _lockByAction.GetValueOrDefault(_lockActionId);
        _lockByAction[_lockActionId] = (
            existing.Count + 1,
            Math.Max(existing.PeakMs, _lockPeakMs),
            Math.Max(existing.SpanMs, span));
    }

    /// <summary>
    /// 本场结束：装配成只读读数（搁置/容量门用调用方给的本场增量）。
    /// `noteSkippedSong`/`noteSkippedBurst` 是 `NoteSkipped` 的**调用次数**（含 5 秒 grace 内的重试），
    /// 不是搁置窗口的个数。
    /// </summary>
    public ObservabilityReadings Build(int weaveDenied, int noteSkippedSong, int noteSkippedBurst)
    {
        _locks.Clear();
        foreach (var (actionId, value) in _lockByAction)
            _locks.Add(new ActionLockReading(EpisodeResult.ActionName(actionId), value.Count, value.PeakMs, value.SpanMs));

        return new ObservabilityReadings
        {
            HasPolicyState = _hasPolicyState,
            SongLapseMs = _songLapseMs,
            SongLapseCount = _songLapseCount,
            SongLapseByPair = DescribeLapseByPair(),
            Cuts = _cuts,
            DotAliveMs = _dotHistogram.TotalMs,
            DotDowntimeMs = _dotDowntimeMs,
            DotBuckets = _dotHistogram.Buckets(),
            IronJawsSnapshots = _ironJaws,
            PpStacks1 = _ppStacks1,
            PpStacks2 = _ppStacks2,
            PpStacks3 = _ppStacks3,
            RadiantFinaleCodas1 = _rfCodas1,
            RadiantFinaleCodas2 = _rfCodas2,
            RadiantFinaleCodas3 = _rfCodas3,
            EncoreTier1 = _encoreTier1,
            EncoreTier2 = _encoreTier2,
            EncoreTier3 = _encoreTier3,
            RagingOverlapMs = _ragingOverlapMs,
            BattleVoiceOverlapMs = _voiceOverlapMs,
            RadiantFinaleOverlapMs = _finaleOverlapMs,
            PotionOverlapMs = _potionOverlapMs,
            Locks = _locks,
            WeaveDenied = weaveDenied,
            NoteSkippedSong = noteSkippedSong,
            NoteSkippedBurst = noteSkippedBurst,
            GapMs = _gapMs,
            SkippedFrames = _skippedFrames,
        };
    }

    /// <summary>切点对的短名（报告与 summary 共用；`WM`/`MB`/`AP`）。</summary>
    public static string PairName(BardSong from, BardSong to) => $"{ShortName(from)}>{ShortName(to)}";

    /// <summary>每段断档的合计毫秒（按切点对分组；没有断档的对不出现）。</summary>
    public string DescribeLapseByPair()
    {
        if (_lapseByPair.Count == 0)
            return "none";
        var keys = new[] { "WM>MB", "MB>AP", "AP>WM" };
        return string.Join(" ", keys.Select(key => $"{key}:{_lapseByPair.GetValueOrDefault(key)}ms"));
    }

    private static string ShortName(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => "WM",
        BardSong.MagesBallad => "MB",
        BardSong.ArmysPaeon => "AP",
        _ => "-",
    };

    private static BardSong ToSong(BardAction action) => action switch
    {
        BardAction.MagesBallad => BardSong.MagesBallad,
        BardAction.ArmysPaeon => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };
}
