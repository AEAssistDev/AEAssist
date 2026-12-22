namespace AEAssist4.TrustReplay.Data;

/// <summary>
/// 6 大绝境战（UCOB/UWU/TEA/DSR/TOP/FRU）及通用高难 FFLogs 缺失客户端信号反推合成器：
/// 从 FFLogs 的可观测“果”（读条/血量阈值/受击顺序/状态 ID）确定性反推缺失的客户端专有事件
/// （<c>EventObj</c>、<c>NpcYell</c>、<c>Headmarker</c>、<c>MapEffect</c>），并诚实输出 <see cref="FidelityReport"/>。
/// </summary>
public static class EncounterSignalSynthesizer
{
    private const uint NeurolinkEventObjDataId = 0x1E88FFu;

    /// <summary>对输入时间线执行副本专属信号反推补齐并返回增强后的时间线与忠实度报告。</summary>
    public static (ReplayFightTimeline Timeline, FidelityReport Fidelity) Synthesize(
        ReplayFightTimeline timeline,
        string? encounterKey)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        if (timeline.SourceKind == ReplayInputSourceKind.CombatLogV1)
        {
            return (timeline, new FidelityReport
            {
                Tier = ReplayFidelityTier.L1CombatLogFull,
                SynthesizedEventCount = 0,
                ActiveModuleComponents = ["full-combat-log-events", "entities", "statuses", "casts"],
                UnsatisfiedClientOnlyComponents = [],
            });
        }

        var key = (encounterKey ?? timeline.ModuleKeyHint ?? string.Empty).Trim().ToLowerInvariant();
        var addedEvents = new List<ReplayTimelineEvent>();
        var addedActors = new List<ReplayActorTrack>();
        var breakdown = new Dictionary<string, int>(StringComparer.Ordinal);
        var active = new List<string> { "casts", "effects", "statuses", "actor-trajectories" };
        var unsatisfied = new List<string>();
        var nextSeq = timeline.Events.Count > 0 ? timeline.Events[^1].Sequence + 1 : 1;

        void Count(string category, int delta = 1)
        {
            breakdown[category] = breakdown.GetValueOrDefault(category) + delta;
        }

        switch (key)
        {
            case "ucob":
                SynthesizeUcob(timeline, addedActors, addedEvents, ref nextSeq, Count);
                active.Add("ucob-neurolink-synth");
                active.Add("ucob-nael-quote-synth");
                unsatisfied.Add("map-effect-visuals");
                break;

            case "uwu":
                SynthesizeUwu(timeline, addedEvents, ref nextSeq, Count);
                active.Add("uwu-awakening-buff-tracking");
                unsatisfied.Add("gaol-headmarker-visual");
                break;

            case "tea":
                SynthesizeTea(timeline, addedEvents, ref nextSeq, Count);
                active.Add("tea-limit-cut-synth");
                active.Add("tea-motion-stillness-synth");
                unsatisfied.Add("ordained-visual-cue");
                break;

            case "dsr":
            case "dsw1":
            case "dsw2":
                SynthesizeDsr(timeline, addedEvents, ref nextSeq, Count);
                active.Add("dsr-knight-dive-and-tether-synth");
                unsatisfied.Add("map-effect-arena-tiles");
                break;

            case "top":
                SynthesizeTop(timeline, addedEvents, ref nextSeq, Count);
                active.Add("top-tether-and-helloworld-debuffs");
                unsatisfied.Add("program-loop-headmarker-visual");
                break;

            case "fru":
                SynthesizeFru(timeline, addedEvents, ref nextSeq, Count);
                active.Add("fru-spell-in-waiting-timers");
                unsatisfied.Add("mirror-map-effect-visual");
                break;

            default:
                unsatisfied.Add("client-only-event-obj");
                unsatisfied.Add("client-only-map-effect");
                break;
        }

        var tier = addedEvents.Count > 0 || addedActors.Count > 0
            ? ReplayFidelityTier.L2FflogsSynthesized
            : ReplayFidelityTier.L3FflogsCore;

        if (addedEvents.Count == 0 && addedActors.Count == 0)
        {
            return (timeline, new FidelityReport
            {
                Tier = tier,
                SynthesizedEventCount = 0,
                SynthesizedBreakdown = breakdown,
                ActiveModuleComponents = active,
                UnsatisfiedClientOnlyComponents = unsatisfied,
            });
        }

        var mergedActors = new List<ReplayActorTrack>(timeline.Actors.Count + addedActors.Count);
        mergedActors.AddRange(timeline.Actors);
        mergedActors.AddRange(addedActors);

        var mergedEvents = new List<ReplayTimelineEvent>(timeline.Events.Count + addedEvents.Count);
        mergedEvents.AddRange(timeline.Events);
        mergedEvents.AddRange(addedEvents);
        mergedEvents.Sort(static (a, b) =>
        {
            var cmp = a.AtMs.CompareTo(b.AtMs);
            return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
        });

        var enhanced = new ReplayFightTimeline
        {
            SourceKind = timeline.SourceKind,
            FightKey = timeline.FightKey,
            ReportCode = timeline.ReportCode,
            FightId = timeline.FightId,
            EncounterId = timeline.EncounterId,
            TerritoryId = timeline.TerritoryId,
            ModuleKeyHint = timeline.ModuleKeyHint,
            DutyName = timeline.DutyName,
            DurationMs = timeline.DurationMs,
            InitialWeatherId = timeline.InitialWeatherId,
            Actors = mergedActors,
            Events = mergedEvents,
            HitRules = timeline.HitRules,
        };

        return (enhanced, new FidelityReport
        {
            Tier = tier,
            SynthesizedEventCount = addedEvents.Count + addedActors.Count,
            SynthesizedBreakdown = breakdown,
            ActiveModuleComponents = active,
            UnsatisfiedClientOnlyComponents = unsatisfied,
        });
    }

    private static void SynthesizeUcob(
        ReplayFightTimeline timeline,
        List<ReplayActorTrack> addedActors,
        List<ReplayTimelineEvent> addedEvents,
        ref int nextSeq,
        Action<string, int> count)
    {
        // 1. P1 拘束器（EventObj.Neurolink 0x1E88FF）合成：按双塔 75% / 45% 血量时刻 Boss 坐标落点。
        var hasExistingNeurolink = timeline.Actors.Any(static a => a.DataId == NeurolinkEventObjDataId);
        if (!hasExistingNeurolink)
        {
            var boss = timeline.Actors.FirstOrDefault(static a => a.Kind == ReplayEntityKind.Boss);
            if (boss is not null && boss.Waypoints.Count >= 2)
            {
                float maxHp = boss.Waypoints.Max(static w => w.CurrentHp ?? 0L);
                if (maxHp <= 0f)
                    maxHp = boss.MaxHp;

                var thresholds = new[] { 0.75f, 0.45f };
                for (var tIdx = 0; tIdx < thresholds.Length; tIdx++)
                {
                    var targetHp = maxHp * thresholds[tIdx];
                    var wp = boss.Waypoints.FirstOrDefault(w => w.CurrentHp is > 0 && w.CurrentHp.Value <= targetHp);
                    if (wp == default)
                        continue;

                    var synthId = 900_100L + tIdx;
                    addedActors.Add(new ReplayActorTrack
                    {
                        ActorId = synthId,
                        ObjectId = (ulong)(0x4000_1000L + tIdx),
                        DataId = NeurolinkEventObjDataId,
                        Name = $"SynthNeurolink_{tIdx + 1}",
                        Kind = ReplayEntityKind.EventObj,
                        HitboxRadiusYalms = 1.5f,
                        MaxHp = 0u,
                        InitialTargetable = false,
                        SpawnAtMs = wp.AtMs,
                        Waypoints = [new ReplayActorWaypoint(wp.AtMs, wp.X, wp.Z, 0f, false)],
                    });
                    addedEvents.Add(new ReplayTimelineEvent
                    {
                        Sequence = nextSeq++,
                        AtMs = wp.AtMs,
                        Kind = ReplayTimelineEventKind.EventObjSpawn,
                        SourceActorId = synthId,
                        SourceDataId = NeurolinkEventObjDataId,
                        X = wp.X,
                        Z = wp.Z,
                        Label = "synth:neurolink",
                    });
                    count("neurolink-eventobj", 1);
                }
            }
        }

        // 2. P2 奈尔台词倒推：识别 Iron Chariot (9910) / Lunar Dynamo (9911) / Thermionic Beam (9915) / Raven Dive (9916) 并提前 4.5s 合成 NpcYell。
        var naelComboActions = new HashSet<uint> { 9910u, 9911u, 9915u, 9916u };
        long lastYellMs = -20_000L;
        foreach (var ev in timeline.Events)
        {
            if (ev.Kind is ReplayTimelineEventKind.CastStarted or ReplayTimelineEventKind.ActionEffect
                && naelComboActions.Contains(ev.ActionId)
                && ev.AtMs - lastYellMs >= 8_000L)
            {
                lastYellMs = ev.AtMs;
                addedEvents.Add(new ReplayTimelineEvent
                {
                    Sequence = nextSeq++,
                    AtMs = Math.Max(0L, ev.AtMs - 4_500L),
                    Kind = ReplayTimelineEventKind.NpcYell,
                    SourceActorId = ev.SourceActorId,
                    SourceDataId = ev.SourceDataId,
                    ActionId = ev.ActionId,
                    Label = $"synth:nael-quote-{ev.ActionId}",
                });
                count("nael-npcyell", 1);
            }
        }
    }

    private static void SynthesizeUwu(
        ReplayFightTimeline timeline,
        List<ReplayTimelineEvent> addedEvents,
        ref int nextSeq,
        Action<string, int> count)
    {
        // 从连续点名/地火受击事件补充缺失 Headmarker。
        var gaolHits = new HashSet<long>();
        foreach (var ev in timeline.Events)
        {
            if (ev.Kind == ReplayTimelineEventKind.StatusApplied && ev.ActionId == 1545u && ev.TargetActorId.HasValue)
            {
                if (gaolHits.Add(ev.TargetActorId.Value))
                {
                    addedEvents.Add(new ReplayTimelineEvent
                    {
                        Sequence = nextSeq++,
                        AtMs = Math.Max(0L, ev.AtMs - 3_000L),
                        Kind = ReplayTimelineEventKind.Headmarker,
                        SourceActorId = ev.SourceActorId,
                        TargetActorId = ev.TargetActorId,
                        ActionId = 0x0087u,
                        Label = "synth:uwu-titan-gaol",
                    });
                    count("uwu-gaol-marker", 1);
                }
            }
        }
    }

    private static void SynthesizeTea(
        ReplayFightTimeline timeline,
        List<ReplayTimelineEvent> addedEvents,
        ref int nextSeq,
        Action<string, int> count)
    {
        // P3 麻将（18532 Hawkeye/Alpha Sword 顺次结算）反推 1..8 头标。
        var limitCutOrder = 0;
        var marked = new HashSet<long>();
        foreach (var ev in timeline.Events)
        {
            if (ev.Kind == ReplayTimelineEventKind.ActionEffect
                && ev.ActionId is 18532u or 18533u or 18534u
                && ev.TargetActorId.HasValue
                && marked.Add(ev.TargetActorId.Value)
                && limitCutOrder < 8)
            {
                limitCutOrder++;
                addedEvents.Add(new ReplayTimelineEvent
                {
                    Sequence = nextSeq++,
                    AtMs = Math.Max(0L, ev.AtMs - 10_000L),
                    Kind = ReplayTimelineEventKind.Headmarker,
                    SourceActorId = ev.SourceActorId,
                    TargetActorId = ev.TargetActorId,
                    ActionId = (uint)(0x004Fu + limitCutOrder - 1),
                    AuxValue = (uint)limitCutOrder,
                    Label = $"synth:tea-limitcut-{limitCutOrder}",
                });
                count("tea-limitcut-marker", 1);
            }
            else if (ev.Kind == ReplayTimelineEventKind.CastStarted
                && ev.ActionId is 18560u or 18561u)
            {
                addedEvents.Add(new ReplayTimelineEvent
                {
                    Sequence = nextSeq++,
                    AtMs = ev.AtMs,
                    Kind = ReplayTimelineEventKind.NpcYell,
                    SourceActorId = ev.SourceActorId,
                    ActionId = ev.ActionId,
                    Label = ev.ActionId == 18560u ? "synth:tea-motion" : "synth:tea-stillness",
                });
                count("tea-ordained-cue", 1);
            }
        }
    }

    private static void SynthesizeDsr(
        ReplayFightTimeline timeline,
        List<ReplayTimelineEvent> addedEvents,
        ref int nextSeq,
        Action<string, int> count)
    {
        // P2/P3/P5 骑士读条坐标 + 冰火/锁链 Debuff 合成连线事件。
        foreach (var ev in timeline.Events)
        {
            if (ev.Kind == ReplayTimelineEventKind.StatusApplied
                && ev.TargetActorId.HasValue
                && ev.ActionId is 2750u or 2751u or 2752u or 2886u or 2887u)
            {
                addedEvents.Add(new ReplayTimelineEvent
                {
                    Sequence = nextSeq++,
                    AtMs = ev.AtMs,
                    Kind = ReplayTimelineEventKind.Tether,
                    SourceActorId = ev.SourceActorId,
                    TargetActorId = ev.TargetActorId,
                    ActionId = ev.ActionId,
                    Label = $"synth:dsr-tether-{ev.ActionId}",
                });
                count("dsr-tether", 1);
            }
        }
    }

    private static void SynthesizeTop(
        ReplayFightTimeline timeline,
        List<ReplayTimelineEvent> addedEvents,
        ref int nextSeq,
        Action<string, int> count)
    {
        // 从 Program Loop / Hello World 状态编号合成显式头标提示。
        foreach (var ev in timeline.Events)
        {
            if (ev.Kind == ReplayTimelineEventKind.StatusApplied
                && ev.TargetActorId.HasValue
                && ev.ActionId is 3004u or 3005u or 3006u or 3425u or 3426u or 3427u or 3428u)
            {
                addedEvents.Add(new ReplayTimelineEvent
                {
                    Sequence = nextSeq++,
                    AtMs = ev.AtMs,
                    Kind = ReplayTimelineEventKind.Headmarker,
                    SourceActorId = ev.SourceActorId,
                    TargetActorId = ev.TargetActorId,
                    ActionId = ev.ActionId,
                    Label = $"synth:top-marker-{ev.ActionId}",
                });
                count("top-marker", 1);
            }
        }
    }

    private static void SynthesizeFru(
        ReplayFightTimeline timeline,
        List<ReplayTimelineEvent> addedEvents,
        ref int nextSeq,
        Action<string, int> count)
    {
        // 从时间压缩倒计时状态合成提前预警头标。
        foreach (var ev in timeline.Events)
        {
            if (ev.Kind == ReplayTimelineEventKind.StatusApplied
                && ev.TargetActorId.HasValue
                && ev.ActionId is 2460u or 2461u or 2462u or 2454u or 2455u)
            {
                addedEvents.Add(new ReplayTimelineEvent
                {
                    Sequence = nextSeq++,
                    AtMs = ev.AtMs,
                    Kind = ReplayTimelineEventKind.Headmarker,
                    SourceActorId = ev.SourceActorId,
                    TargetActorId = ev.TargetActorId,
                    ActionId = ev.ActionId,
                    Label = $"synth:fru-siw-{ev.ActionId}",
                });
                count("fru-spell-in-waiting", 1);
            }
        }
    }
}
