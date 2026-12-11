using System.Text.Json;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>
/// 读取本地缓存的 FFLogs Top-20 诗人施法序列（<c>reference-sequences.jsonl</c>），
/// 提取战歌切点、爆发窗口对齐、能力技攒层与每分钟施法频率等对照基线。
/// </summary>
public static class FflogsBardReferenceLoader
{
    private const uint ActionRagingStrikes = 101;
    private const uint ActionBarrage = 107;
    private const uint ActionBloodletter = 110;
    private const uint ActionMagesBallad = 114;
    private const uint ActionArmysPaeon = 116;
    private const uint ActionRainOfDeath = 117;
    private const uint ActionBattleVoice = 118;
    private const uint ActionEmpyrealArrow = 3558;
    private const uint ActionWanderersMinuet = 3559;
    private const uint ActionIronJaws = 3560;
    private const uint ActionSidewinder = 3562;
    private const uint ActionPitchPerfect = 7404;
    private const uint ActionCausticBite = 7406;
    private const uint ActionStormbite = 7407;
    private const uint ActionRefulgentArrow = 7409;
    private const uint ActionShadowbite = 16494;
    private const uint ActionBurstShot = 16495;
    private const uint ActionApexArrow = 16496;
    private const uint ActionLadonsbite = 25783;
    private const uint ActionBlastArrow = 25784;
    private const uint ActionRadiantFinale = 25785;
    private const uint ActionHeartbreakShot = 36975;
    private const uint ActionResonantArrow = 36976;
    private const uint ActionRadiantEncore = 36977;

    private static readonly (string DatasetName, string EncounterKey, string RelativePath)[] KnownDatasets =
    [
        ("reference-lindwurm", "lindwurm", Path.Combine("reference", "reference-sequences.jsonl")),
        ("reference-m1s", "m1s", Path.Combine("reference-101", "reference-sequences.jsonl")),
        ("reference-m2s", "m2s", Path.Combine("reference-102", "reference-sequences.jsonl")),
        ("heldout-lindwurm", "lindwurm", Path.Combine("heldout-104", "reference-sequences.jsonl")),
        ("heldout-m1s", "m1s", Path.Combine("heldout-101", "reference-sequences.jsonl")),
        ("heldout-m2s", "m2s", Path.Combine("heldout-102", "reference-sequences.jsonl")),
    ];

    /// <summary>从指定 FFLogs 根目录加载所有可用数据集摘要；目录不存在时返回空列表。</summary>
    public static IReadOnlyList<FflogsReferenceSummary> LoadAll(string? fflogsDir)
    {
        if (string.IsNullOrWhiteSpace(fflogsDir) || !Directory.Exists(fflogsDir))
            return [];

        var results = new List<FflogsReferenceSummary>();
        foreach (var (datasetName, encounterKey, relPath) in KnownDatasets)
        {
            var fullPath = Path.Combine(fflogsDir, relPath);
            if (!File.Exists(fullPath))
                continue;

            var summary = LoadDataset(datasetName, encounterKey, fullPath);
            if (summary is not null)
                results.Add(summary);
        }

        return results;
    }

    private static FflogsReferenceSummary? LoadDataset(string datasetName, string encounterKey, string path)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length == 0)
            return null;

        var parseCount = 0;
        var totalDurationMs = 0d;
        var totalRdps = 0d;
        var rdpsCount = 0;

        var firstWm = new List<double>();
        var firstRs = new List<double>();
        var firstBv = new List<double>();
        var firstRf = new List<double>();
        var firstBar = new List<double>();
        var openerEaMinusRs = new List<double>();

        var wmDurations = new List<double>();
        var mbDurations = new List<double>();
        var apDurations = new List<double>();

        var rsWindowCount = 0;
        var hbInRs = 0;
        var hbTotal = 0;
        var swInRs = 0;
        var swTotal = 0;
        var apexInRs = 0;
        var apexTotal = 0;
        var blastInRs = 0;
        var blastTotal = 0;
        var encInRs = 0;
        var encTotal = 0;
        var resInRs = 0;
        var resTotal = 0;
        var ppInRs = 0;
        var ppTotal = 0;
        var ijInRs = 0;
        var ijTotal = 0;

        var actionCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                continue;

            using var doc = JsonDocument.Parse(rawLine);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                continue;

            parseCount++;
            var durationMs = root.TryGetProperty("durationMs", out var durEl) && durEl.TryGetInt64(out var dur) ? dur : 0L;
            totalDurationMs += durationMs;
            if (root.TryGetProperty("rDPS", out var rdpsEl) && rdpsEl.TryGetDouble(out var rdps) && rdps > 0)
            {
                totalRdps += rdps;
                rdpsCount++;
            }

            if (!root.TryGetProperty("actions", out var actsEl) || actsEl.ValueKind != JsonValueKind.Array)
                continue;

            var rsTimes = new List<long>();
            var songs = new List<(long T, uint Id)>();
            long? wm0 = null, rs0 = null, bv0 = null, rf0 = null, bar0 = null, ea0 = null;
            var parseActions = new List<(long T, uint Id)>();

            foreach (var act in actsEl.EnumerateArray())
            {
                var t = act.TryGetProperty("t", out var tEl) && tEl.TryGetInt64(out var tv) ? tv : 0L;
                var id = act.TryGetProperty("id", out var idEl) && idEl.TryGetUInt32(out var iv) ? iv : 0u;
                if (id == 0)
                    continue;

                parseActions.Add((t, id));
                IncrementActionCount(actionCounts, id);

                if (id == ActionRagingStrikes)
                {
                    rsTimes.Add(t);
                    rs0 ??= t;
                }
                else if (id == ActionWanderersMinuet)
                {
                    wm0 ??= t;
                    songs.Add((t, id));
                }
                else if (id is ActionMagesBallad or ActionArmysPaeon)
                {
                    songs.Add((t, id));
                }
                else if (id == ActionBattleVoice)
                    bv0 ??= t;
                else if (id == ActionRadiantFinale)
                    rf0 ??= t;
                else if (id == ActionBarrage)
                    bar0 ??= t;
                else if (id == ActionEmpyrealArrow)
                    ea0 ??= t;
            }

            if (wm0 is { } w0) firstWm.Add(w0);
            if (rs0 is { } r0) firstRs.Add(r0);
            if (bv0 is { } b0) firstBv.Add(b0);
            if (rf0 is { } f0) firstRf.Add(f0);
            if (bar0 is { } ba0) firstBar.Add(ba0);
            if (ea0 is { } e0 && rs0 is { } r0b) openerEaMinusRs.Add(e0 - r0b);

            for (var i = 0; i + 1 < songs.Count; i++)
            {
                var dt = songs[i + 1].T - songs[i].T;
                if (dt is < 15_000 or > 55_000)
                    continue;
                if (songs[i].Id == ActionWanderersMinuet) wmDurations.Add(dt);
                else if (songs[i].Id == ActionMagesBallad) mbDurations.Add(dt);
                else if (songs[i].Id == ActionArmysPaeon) apDurations.Add(dt);
            }

            rsWindowCount += rsTimes.Count;
            foreach (var (t, id) in parseActions)
            {
                var inRs = IsInAnyRsWindow(rsTimes, t);
                if (id is ActionHeartbreakShot or ActionBloodletter or ActionRainOfDeath)
                {
                    hbTotal++;
                    if (inRs) hbInRs++;
                }
                else if (id == ActionSidewinder)
                {
                    swTotal++;
                    if (inRs) swInRs++;
                }
                else if (id == ActionApexArrow)
                {
                    apexTotal++;
                    if (inRs) apexInRs++;
                }
                else if (id == ActionBlastArrow)
                {
                    blastTotal++;
                    if (inRs) blastInRs++;
                }
                else if (id == ActionRadiantEncore)
                {
                    encTotal++;
                    if (inRs) encInRs++;
                }
                else if (id == ActionResonantArrow)
                {
                    resTotal++;
                    if (inRs) resInRs++;
                }
                else if (id == ActionPitchPerfect)
                {
                    ppTotal++;
                    if (inRs) ppInRs++;
                }
                else if (id == ActionIronJaws)
                {
                    ijTotal++;
                    if (inRs) ijInRs++;
                }
            }
        }

        if (parseCount == 0)
            return null;

        var totalMinutes = Math.Max(1e-6, totalDurationMs / 60_000.0);
        var castsPerMin = actionCounts.ToDictionary(
            static kv => kv.Key,
            kv => Math.Round(kv.Value / totalMinutes, 3),
            StringComparer.Ordinal);

        return new FflogsReferenceSummary(
            DatasetName: datasetName,
            EncounterKey: encounterKey,
            ParseCount: parseCount,
            AvgDurationMs: Math.Round(totalDurationMs / parseCount, 1),
            AvgRdps: rdpsCount > 0 ? Math.Round(totalRdps / rdpsCount, 1) : 0,
            MedianFirstWmMs: Median(firstWm),
            MedianFirstRsMs: Median(firstRs),
            MedianFirstBvMs: Median(firstBv),
            MedianFirstRfMs: Median(firstRf),
            MedianFirstBarrageMs: Median(firstBar),
            MedianOpenerEaMinusRsMs: Median(openerEaMinusRs),
            HeartbreakPerRsWindow: rsWindowCount > 0 ? Math.Round((double)hbInRs / rsWindowCount, 3) : 0,
            HeartbreakInRsRatio: Ratio(hbInRs, hbTotal),
            SidewinderInRsRatio: Ratio(swInRs, swTotal),
            ApexInRsRatio: Ratio(apexInRs, apexTotal),
            BlastInRsRatio: Ratio(blastInRs, blastTotal),
            EncoreInRsRatio: Ratio(encInRs, encTotal),
            ResonantInRsRatio: Ratio(resInRs, resTotal),
            PitchPerfectInRsRatio: Ratio(ppInRs, ppTotal),
            IronJawsInRsRatio: Ratio(ijInRs, ijTotal),
            MedianWmDurationMs: Median(wmDurations),
            MedianMbDurationMs: Median(mbDurations),
            MedianApDurationMs: Median(apDurations),
            CastsPerMinByAction: castsPerMin);
    }

    private static bool IsInAnyRsWindow(List<long> rsTimes, long t)
    {
        for (var i = 0; i < rsTimes.Count; i++)
        {
            var rt = rsTimes[i];
            if (t >= rt && t <= rt + 20_500)
                return true;
        }

        return false;
    }

    private static void IncrementActionCount(Dictionary<string, int> counts, uint id)
    {
        var key = ActionName(id);
        if (key is null)
            return;
        counts[key] = counts.GetValueOrDefault(key) + 1;
    }

    private static string? ActionName(uint id) => id switch
    {
        ActionBurstShot => "burst-shot",
        ActionRefulgentArrow => "refulgent-arrow",
        ActionCausticBite => "caustic-bite",
        ActionStormbite => "stormbite",
        ActionIronJaws => "iron-jaws",
        ActionApexArrow => "apex-arrow",
        ActionBlastArrow => "blast-arrow",
        ActionResonantArrow => "resonant-arrow",
        ActionRadiantEncore => "radiant-encore",
        ActionLadonsbite => "ladonsbite",
        ActionShadowbite => "shadowbite",
        ActionRagingStrikes => "raging-strikes",
        ActionBattleVoice => "battle-voice",
        ActionRadiantFinale => "radiant-finale",
        ActionBarrage => "barrage",
        ActionEmpyrealArrow => "empyreal-arrow",
        ActionHeartbreakShot or ActionBloodletter => "heartbreak-shot",
        ActionRainOfDeath => "rain-of-death",
        ActionSidewinder => "sidewinder",
        ActionPitchPerfect => "pitch-perfect",
        ActionWanderersMinuet => "wanderers-minuet",
        ActionMagesBallad => "mages-ballad",
        ActionArmysPaeon => "armys-paeon",
        _ => null,
    };

    private static double Ratio(int num, int den) =>
        den > 0 ? Math.Round((double)num / den, 4) : 0;

    private static double Median(List<double> values)
    {
        if (values.Count == 0)
            return 0;
        values.Sort();
        return Math.Round(values[values.Count / 2], 1);
    }
}
