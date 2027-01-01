using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatReplay;

/// <summary>
/// 回放输入解析层：
/// 1. 100% 兼容加载标准 <see cref="FflogsCachedFightBundle"/> JSON 及可选 <c>.replay-augment.json</c> 增补文件；
/// 2. 直接导入标准 <c>combat-log-v1</c> <c>.jsonl</c> 战斗日志并转为统一 <see cref="ReplayFightTimeline"/>，
///    实现 FFLogs 与本地真机日志双输入通路闭环。
/// </summary>
public static partial class ReplayInputLoader
{
    /// <summary>默认 FFLogs JSON 最大允许输入字节数（128 MiB）。</summary>
    public const long DefaultMaxFflogsFileBytes = 128L * 1024 * 1024;

    /// <summary>默认 combat-log-v1 JSONL 最大允许输入字节数（256 MiB）。</summary>
    public const long DefaultMaxCombatLogFileBytes = 256L * 1024 * 1024;

    private const int SupportedCombatLogSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>从磁盘读取 FFLogs 缓存 JSON 与可选增补 JSON 并构建统一时间线。</summary>
    public static ReplayFightTimeline LoadFromFflogsFiles(
        string fflogsPath,
        string? augmentPath = null,
        long maxBytes = DefaultMaxFflogsFileBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fflogsPath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        var fflogsInfo = new FileInfo(fflogsPath);
        if (fflogsInfo.Exists && fflogsInfo.Length > maxBytes)
            throw new InvalidDataException($"FFLogs bundle file '{fflogsPath}' exceeds max allowed size ({fflogsInfo.Length} > {maxBytes} bytes).");

        FflogsCachedFightBundle bundle;
        using (var stream = new FileStream(fflogsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            bundle = JsonSerializer.Deserialize<FflogsCachedFightBundle>(stream, JsonOptions)
                ?? throw new FormatException("Failed to deserialize FflogsCachedFightBundle JSON.");
        }

        ReplayAugmentDocument? augment = null;
        if (!string.IsNullOrWhiteSpace(augmentPath) && File.Exists(augmentPath))
        {
            var augmentInfo = new FileInfo(augmentPath);
            if (augmentInfo.Length > maxBytes)
                throw new InvalidDataException($"Replay augment file '{augmentPath}' exceeds max allowed size ({augmentInfo.Length} > {maxBytes} bytes).");

            using var augStream = new FileStream(augmentPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            augment = JsonSerializer.Deserialize<ReplayAugmentDocument>(augStream, JsonOptions)
                ?? throw new FormatException("Failed to deserialize ReplayAugmentDocument JSON.");
        }

        return BuildFromFflogs(bundle, augment);
    }

    /// <summary>从内存 FFLogs 缓存 JSON 字符串与可选增补 JSON 构建统一时间线。</summary>
    public static ReplayFightTimeline LoadFromFflogsJson(string fflogsJson, string? augmentJson = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fflogsJson);
        var strippedFflogs = StripBom(fflogsJson);
        var bundle = JsonSerializer.Deserialize<FflogsCachedFightBundle>(strippedFflogs, JsonOptions)
            ?? throw new FormatException("Failed to deserialize FflogsCachedFightBundle JSON.");

        ReplayAugmentDocument? augment = null;
        if (!string.IsNullOrWhiteSpace(augmentJson))
        {
            var strippedAugment = StripBom(augmentJson);
            augment = JsonSerializer.Deserialize<ReplayAugmentDocument>(strippedAugment, JsonOptions)
                ?? throw new FormatException("Failed to deserialize ReplayAugmentDocument JSON.");
        }

        return BuildFromFflogs(bundle, augment);
    }

    /// <summary>从反序列化后的 <see cref="FflogsCachedFightBundle"/> 与可选增补文档构建统一时间线。</summary>
    public static ReplayFightTimeline BuildFromFflogs(FflogsCachedFightBundle bundle, ReplayAugmentDocument? augment = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        if (bundle.CacheSchemaVersion < 0 || bundle.CacheSchemaVersion > FflogsCachedFightBundle.CurrentCacheSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported FFLogs cache schema version {bundle.CacheSchemaVersion} (supported: 0..{FflogsCachedFightBundle.CurrentCacheSchemaVersion}).");
        }

        return new FflogsReader(bundle, augment).Read();
    }

    /// <summary>从磁盘读取标准 <c>combat-log-v1</c> <c>.jsonl</c> 文件或打包的 <c>.zip</c> 归档并转为统一时间线（流式读取）。</summary>
    public static ReplayFightTimeline LoadFromCombatLogFile(string jsonlPath, long maxBytes = DefaultMaxCombatLogFileBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonlPath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        var fileInfo = new FileInfo(jsonlPath);
        if (fileInfo.Exists && fileInfo.Length > maxBytes)
            throw new InvalidDataException($"Combat log file '{jsonlPath}' exceeds max allowed size ({fileInfo.Length} > {maxBytes} bytes).");

        using var stream = new FileStream(jsonlPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (Path.GetExtension(jsonlPath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            ZipArchiveEntry? jsonlEntry = null;
            for (var i = 0; i < archive.Entries.Count; i++)
            {
                var candidate = archive.Entries[i];
                if (!string.IsNullOrEmpty(candidate.Name)
                    && candidate.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                {
                    jsonlEntry = candidate;
                    break;
                }
            }

            if (jsonlEntry is null)
                throw new InvalidDataException($"Zip archive '{jsonlPath}' does not contain any .jsonl entry.");

            if (jsonlEntry.Length > maxBytes)
                throw new InvalidDataException($"Combat log entry '{jsonlEntry.FullName}' in '{jsonlPath}' exceeds max allowed size ({jsonlEntry.Length} > {maxBytes} bytes).");

            var entryKey = Path.GetFileNameWithoutExtension(jsonlEntry.Name);
            var fallbackKey = string.IsNullOrWhiteSpace(entryKey)
                ? Path.GetFileNameWithoutExtension(jsonlPath)
                : entryKey;

            using var entryStream = jsonlEntry.Open();
            using var zipReader = new StreamReader(entryStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return LoadFromCombatLogReader(zipReader, fallbackKey);
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return LoadFromCombatLogReader(reader, Path.GetFileNameWithoutExtension(jsonlPath));
    }

    /// <summary>从标准 <c>combat-log-v1</c> <c>.jsonl</c> 文本流解析并构建统一时间线。</summary>
    public static ReplayFightTimeline LoadFromCombatLogJsonl(string jsonlContent, string? fallbackFightKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonlContent);
        using var reader = new StringReader(StripBom(jsonlContent));
        return LoadFromCombatLogReader(reader, fallbackFightKey);
    }

    private static ReplayFightTimeline LoadFromCombatLogReader(TextReader reader, string? fallbackFightKey) =>
        new CombatLogReader(fallbackFightKey).Read(reader);

    /// <summary>按小队站位提供默认代表职业 ID。</summary>
    public static JobId DefaultJobForPosition(PartyPosition pos) => pos switch
    {
        PartyPosition.MT => JobId.Paladin,
        PartyPosition.ST => JobId.Warrior,
        PartyPosition.H1 => JobId.WhiteMage,
        PartyPosition.H2 => JobId.Scholar,
        PartyPosition.D1 => JobId.Dragoon,
        PartyPosition.D2 => JobId.Ninja,
        PartyPosition.D3 => JobId.Bard,
        PartyPosition.D4 => JobId.BlackMage,
        _ => JobId.Dragoon,
    };

    /// <summary>由职业 ID 推导标准战斗职能。</summary>
    public static JobRole ResolveJobRole(JobId jobId) => jobId switch
    {
        JobId.Paladin or JobId.Warrior or JobId.DarkKnight or JobId.Gunbreaker
            or JobId.Gladiator or JobId.Marauder => JobRole.Tank,
        JobId.WhiteMage or JobId.Scholar or JobId.Astrologian or JobId.Sage
            or JobId.Conjurer => JobRole.Healer,
        JobId.Monk or JobId.Dragoon or JobId.Ninja or JobId.Samurai or JobId.Reaper or JobId.Viper
            or JobId.Beastmaster or JobId.Pugilist or JobId.Lancer or JobId.Rogue => JobRole.MeleeDps,
        JobId.Bard or JobId.Machinist or JobId.Dancer or JobId.Archer => JobRole.RangedDps,
        JobId.BlackMage or JobId.Summoner or JobId.RedMage or JobId.Pictomancer or JobId.BlueMage
            or JobId.Thaumaturge or JobId.Arcanist => JobRole.MagicDps,
        _ => JobRole.None,
    };

    /// <summary>将职业代码/枚举名（如 <c>Paladin</c>、<c>DRG</c>、<c>BlackMage</c>、<c>BST</c>）解析为 <see cref="JobId"/>。</summary>
    public static JobId ParseJobId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return default;

        var trimmed = raw.AsSpan().Trim();
        if (Enum.TryParse<JobId>(trimmed, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            return parsed;

        if (EqualsIgnoreCase(trimmed, "PLD")) return JobId.Paladin;
        if (EqualsIgnoreCase(trimmed, "WAR")) return JobId.Warrior;
        if (EqualsIgnoreCase(trimmed, "DRK")) return JobId.DarkKnight;
        if (EqualsIgnoreCase(trimmed, "GNB")) return JobId.Gunbreaker;
        if (EqualsIgnoreCase(trimmed, "WHM")) return JobId.WhiteMage;
        if (EqualsIgnoreCase(trimmed, "SCH")) return JobId.Scholar;
        if (EqualsIgnoreCase(trimmed, "AST")) return JobId.Astrologian;
        if (EqualsIgnoreCase(trimmed, "SGE")) return JobId.Sage;
        if (EqualsIgnoreCase(trimmed, "MNK")) return JobId.Monk;
        if (EqualsIgnoreCase(trimmed, "DRG")) return JobId.Dragoon;
        if (EqualsIgnoreCase(trimmed, "NIN")) return JobId.Ninja;
        if (EqualsIgnoreCase(trimmed, "SAM")) return JobId.Samurai;
        if (EqualsIgnoreCase(trimmed, "RPR")) return JobId.Reaper;
        if (EqualsIgnoreCase(trimmed, "VPR")) return JobId.Viper;
        if (EqualsIgnoreCase(trimmed, "BRD")) return JobId.Bard;
        if (EqualsIgnoreCase(trimmed, "MCH")) return JobId.Machinist;
        if (EqualsIgnoreCase(trimmed, "DNC")) return JobId.Dancer;
        if (EqualsIgnoreCase(trimmed, "BLM")) return JobId.BlackMage;
        if (EqualsIgnoreCase(trimmed, "SMN")) return JobId.Summoner;
        if (EqualsIgnoreCase(trimmed, "RDM")) return JobId.RedMage;
        if (EqualsIgnoreCase(trimmed, "PCT")) return JobId.Pictomancer;
        if (EqualsIgnoreCase(trimmed, "BLU")) return JobId.BlueMage;
        if (EqualsIgnoreCase(trimmed, "BST")) return JobId.Beastmaster;
        return default;
    }

    /// <summary>解析标准小队位置字符串（MT..D4）。</summary>
    public static PartyPosition ParsePartyPosition(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return PartyPosition.None;

        return Enum.TryParse<PartyPosition>(raw.Trim(), ignoreCase: true, out var parsed)
            ? parsed
            : PartyPosition.None;
    }

    private static float ResolveCoordinateScale(IReadOnlyList<FflogsEncounterEvent> windowEvents, ReplayAugmentDocument? augment)
    {
        if (augment?.CoordinateScale is { } explicitScale && float.IsFinite(explicitScale) && explicitScale > 0f)
            return explicitScale;

        for (var i = 0; i < windowEvents.Count; i++)
        {
            var e = windowEvents[i];
            if (e.ResolvedX is { } x && float.IsFinite(x) && MathF.Abs(x) > 500f)
                return 0.01f;
            if (e.ResolvedPlaneZ is { } z && float.IsFinite(z) && MathF.Abs(z) > 500f)
                return 0.01f;
            if (e.TargetResources?.X is { } tx && float.IsFinite(tx) && MathF.Abs(tx) > 500f)
                return 0.01f;
            if (e.TargetResources?.Y is { } ty && float.IsFinite(ty) && MathF.Abs(ty) > 500f)
                return 0.01f;
        }

        return 1.0f;
    }

    private static float? SanitizeFinite(float? raw)
        => raw is { } v && float.IsFinite(v) ? v : null;

    private static float? SanitizeFiniteScaled(float? raw, float scale)
    {
        if (raw is not { } v || !float.IsFinite(v) || !float.IsFinite(scale))
            return null;
        var scaled = v * scale;
        return float.IsFinite(scaled) ? scaled : null;
    }

    private static float SanitizeFiniteValue(float raw, float fallback = 0f)
        => float.IsFinite(raw) ? raw : fallback;

    private static long SaturatingSubtract(long a, long b)
    {
        if (b < 0 && a > long.MaxValue + b)
            return long.MaxValue;
        if (b > 0 && a < long.MinValue + b)
            return long.MinValue;
        return a - b;
    }

    private static string StripBom(string text)
        => text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

    private static bool EqualsIgnoreCase(ReadOnlySpan<char> span, ReadOnlySpan<char> literal)
        => span.Equals(literal, StringComparison.OrdinalIgnoreCase);

    private static float DetectFacingScale(IReadOnlyList<FflogsEncounterEvent> events)
    {
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e.ResolvedFacing is { } f && float.IsFinite(f) && MathF.Abs(f) > MathF.Tau)
                return 0.01f;
            if (e.TargetResources?.Facing is { } tf && float.IsFinite(tf) && MathF.Abs(tf) > MathF.Tau)
                return 0.01f;
        }

        return 1.0f;
    }

    /// <summary>归一化 FFLogs 状态 ID（去除 <c>+1,000,000</c> 偏移）。</summary>
    internal static uint NormalizeFflogsStatusId(uint rawId) => rawId >= 1_000_000u ? rawId - 1_000_000u : rawId;

    private static float WrapSignedPi(float rad)
    {
        var wrapped = MathF.IEEERemainder(rad, MathF.Tau);
        return float.IsFinite(wrapped) ? wrapped : 0f;
    }

    private static float? NormalizeFacing(float? raw, float facingScale)
    {
        if (!raw.HasValue || !float.IsFinite(raw.Value))
            return null;

        return WrapSignedPi(MathF.PI * 0.5f - (raw.Value * facingScale));
    }

    /// <summary>
    /// 24 人团队副本（如 <c>ch01</c>）切分本地玩家所在的单支 8 人联盟小队：
    /// 1. 优先保留显式标注站位的玩家；无显式标注时以首位 0 死亡活跃玩家为锚点；
    /// 2. 按队伍内 <c>heal</c> / <c>applybuff</c> 交互权重贪心吸纳同小队成员至 8 人；
    /// 3. 交互稀疏时按标准 2T/2H/2M/1R/1C 职能配额补齐 8 人，避免跨队溢流与站位错配。
    /// </summary>
    private static List<FflogsEncounterActor> SelectAlliancePartySlice(
        List<FflogsEncounterActor> players,
        List<FflogsEncounterEvent> sortedEvents,
        Dictionary<long, string>? explicitMap,
        out HashSet<long> excludedPlayerIds)
    {
        const int TargetPartySize = 8;
        var playerIdSet = new HashSet<long>(players.Count);
        for (var i = 0; i < players.Count; i++)
            playerIdSet.Add(players[i].Id);

        var deathCounts = new Dictionary<long, int>(players.Count);
        var pairWeights = new Dictionary<(long A, long B), int>();
        for (var i = 0; i < sortedEvents.Count; i++)
        {
            var ev = sortedEvents[i];
            var typeSpan = (ev.Type ?? string.Empty).AsSpan().Trim();
            if (EqualsIgnoreCase(typeSpan, "death"))
            {
                if (ev.TargetId is { } deadId && playerIdSet.Contains(deadId))
                    deathCounts[deadId] = deathCounts.GetValueOrDefault(deadId) + 1;
                continue;
            }

            if ((EqualsIgnoreCase(typeSpan, "heal")
                    || EqualsIgnoreCase(typeSpan, "applybuff")
                    || EqualsIgnoreCase(typeSpan, "applybuffstack"))
                && ev.SourceId is { } sId
                && ev.TargetId is { } tId
                && sId != tId
                && playerIdSet.Contains(sId)
                && playerIdSet.Contains(tId))
            {
                var key = sId < tId ? (sId, tId) : (tId, sId);
                pairWeights[key] = pairWeights.GetValueOrDefault(key) + 1;
            }
        }

        var selectedIds = new HashSet<long>(TargetPartySize);
        for (var i = 0; i < players.Count && selectedIds.Count < TargetPartySize; i++)
        {
            var p = players[i];
            var hint = explicitMap is not null && explicitMap.TryGetValue(p.Id, out var m)
                ? m
                : p.PartyPositionHint;
            if (ParsePartyPosition(hint) != PartyPosition.None)
                selectedIds.Add(p.Id);
        }

        if (selectedIds.Count == 0 && players.Count > 0)
        {
            long anchorId = players[0].Id;
            for (var i = 0; i < players.Count; i++)
            {
                if (deathCounts.GetValueOrDefault(players[i].Id) == 0)
                {
                    anchorId = players[i].Id;
                    break;
                }
            }
            selectedIds.Add(anchorId);
        }

        // 1. 按同队治疗/增益亲和度贪心吸纳真实联盟小队队友。
        while (selectedIds.Count < TargetPartySize)
        {
            long bestId = 0L;
            var bestWeight = 0;
            for (var i = 0; i < players.Count; i++)
            {
                var candId = players[i].Id;
                if (selectedIds.Contains(candId))
                    continue;

                var weight = 0;
                foreach (var selId in selectedIds)
                {
                    var key = candId < selId ? (candId, selId) : (selId, candId);
                    if (pairWeights.TryGetValue(key, out var w))
                        weight += w;
                }

                if (weight > bestWeight)
                {
                    bestWeight = weight;
                    bestId = candId;
                }
            }

            if (bestWeight <= 0)
                break;

            selectedIds.Add(bestId);
        }

        // 2. 亲和事件不足时按标准 2T/2H/2M/1R/1C 职能配额补齐 8 人小队。
        if (selectedIds.Count < TargetPartySize)
        {
            var tanks = 0;
            var healers = 0;
            var melees = 0;
            var rangeds = 0;
            var magics = 0;
            for (var i = 0; i < players.Count; i++)
            {
                if (!selectedIds.Contains(players[i].Id))
                    continue;
                switch (ResolveJobRole(ParseJobId(players[i].SubType)))
                {
                    case JobRole.Tank: tanks++; break;
                    case JobRole.Healer: healers++; break;
                    case JobRole.MeleeDps: melees++; break;
                    case JobRole.RangedDps: rangeds++; break;
                    case JobRole.MagicDps: magics++; break;
                }
            }

            for (var i = 0; i < players.Count && selectedIds.Count < TargetPartySize; i++)
            {
                var p = players[i];
                if (selectedIds.Contains(p.Id))
                    continue;
                var role = ResolveJobRole(ParseJobId(p.SubType));
                var fits = role switch
                {
                    JobRole.Tank => tanks < 2,
                    JobRole.Healer => healers < 2,
                    JobRole.MeleeDps => melees < 2,
                    JobRole.RangedDps => rangeds < 1,
                    JobRole.MagicDps => magics < 1,
                    _ => false,
                };
                if (!fits)
                    continue;
                selectedIds.Add(p.Id);
                switch (role)
                {
                    case JobRole.Tank: tanks++; break;
                    case JobRole.Healer: healers++; break;
                    case JobRole.MeleeDps: melees++; break;
                    case JobRole.RangedDps: rangeds++; break;
                    case JobRole.MagicDps: magics++; break;
                }
            }

            // 仍不足 8 人时优先补剩余 DPS（最多 4 名 DPS），再按顺序兜底补满。
            var dpsCount = melees + rangeds + magics;
            for (var i = 0; i < players.Count && selectedIds.Count < TargetPartySize && dpsCount < 4; i++)
            {
                var p = players[i];
                if (selectedIds.Contains(p.Id))
                    continue;
                var role = ResolveJobRole(ParseJobId(p.SubType));
                if (role is JobRole.MeleeDps or JobRole.RangedDps or JobRole.MagicDps)
                {
                    selectedIds.Add(p.Id);
                    dpsCount++;
                }
            }

            for (var i = 0; i < players.Count && selectedIds.Count < TargetPartySize; i++)
                selectedIds.Add(players[i].Id);
        }

        var sliced = new List<FflogsEncounterActor>(selectedIds.Count);
        excludedPlayerIds = new HashSet<long>(Math.Max(0, players.Count - selectedIds.Count));
        for (var i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (selectedIds.Contains(p.Id))
                sliced.Add(p);
            else
                excludedPlayerIds.Add(p.Id);
        }

        return sliced;
    }

    private static Dictionary<long, PartyPosition> AssignPartyPositions(
        List<FflogsEncounterActor> players,
        Dictionary<long, string>? explicitMap)
    {
        var result = new Dictionary<long, PartyPosition>();
        var used = new HashSet<PartyPosition>();

        // 1. 优先应用增补文件与 Actor 自身显式标注。
        for (var i = 0; i < players.Count; i++)
        {
            var p = players[i];
            var hint = explicitMap is not null && explicitMap.TryGetValue(p.Id, out var m)
                ? m
                : p.PartyPositionHint;
            var pos = ParsePartyPosition(hint);
            if (pos != PartyPosition.None && used.Add(pos))
                result[p.Id] = pos;
        }

        // 2. 两阶段确定性分配剩余小队站位：
        //    Pass 1 仅做精确职能匹配，禁止提前溢流进 MT/ST/H1/H2；
        //    Pass 2 先让多余 DPS 在 D1..D4 内跨子职能补位，最后仍有空槽才回退 allOrder。
        PartyPosition[] tankOrder = [PartyPosition.MT, PartyPosition.ST];
        PartyPosition[] healerOrder = [PartyPosition.H1, PartyPosition.H2];
        PartyPosition[] meleeOrder = [PartyPosition.D1, PartyPosition.D2];
        PartyPosition[] rangedOrder = [PartyPosition.D3, PartyPosition.D4];
        PartyPosition[] magicOrder = [PartyPosition.D4, PartyPosition.D3];
        PartyPosition[] dpsOrder = [PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4];
        PartyPosition[] allOrder =
        [
            PartyPosition.MT, PartyPosition.ST,
            PartyPosition.H1, PartyPosition.H2,
            PartyPosition.D1, PartyPosition.D2,
            PartyPosition.D3, PartyPosition.D4,
        ];

        // Pass 1：精确职能匹配。
        for (var i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (result.ContainsKey(p.Id))
                continue;

            var role = ResolveJobRole(ParseJobId(p.SubType));
            var preferred = role switch
            {
                JobRole.Tank => tankOrder,
                JobRole.Healer => healerOrder,
                JobRole.MeleeDps => meleeOrder,
                JobRole.RangedDps => rangedOrder,
                JobRole.MagicDps => magicOrder,
                _ => null,
            };
            if (preferred is null)
                continue;

            var assigned = TryPickFirstFree(preferred, used);
            if (assigned != PartyPosition.None)
                result[p.Id] = assigned;
        }

        // Pass 2a：未分配 DPS 优先补空余 D1..D4 槽位（不侵占坦克/治疗槽）。
        if (used.Count < allOrder.Length)
        {
            for (var i = 0; i < players.Count && used.Count < allOrder.Length; i++)
            {
                var p = players[i];
                if (result.ContainsKey(p.Id))
                    continue;

                var role = ResolveJobRole(ParseJobId(p.SubType));
                if (role is not (JobRole.MeleeDps or JobRole.RangedDps or JobRole.MagicDps))
                    continue;

                var assigned = TryPickFirstFree(dpsOrder, used);
                if (assigned != PartyPosition.None)
                    result[p.Id] = assigned;
            }
        }

        // Pass 2b：仅当仍有未满站位（如非常规 1T5D 阵容或 4 人本）时回退全槽兜底。
        if (used.Count < allOrder.Length)
        {
            for (var i = 0; i < players.Count && used.Count < allOrder.Length; i++)
            {
                var p = players[i];
                if (result.ContainsKey(p.Id))
                    continue;

                var assigned = TryPickFirstFree(allOrder, used);
                if (assigned != PartyPosition.None)
                    result[p.Id] = assigned;
            }
        }

        return result;
    }

    private static PartyPosition TryPickFirstFree(PartyPosition[] order, HashSet<PartyPosition> used)
    {
        for (var i = 0; i < order.Length; i++)
        {
            if (used.Add(order[i]))
                return order[i];
        }

        return PartyPosition.None;
    }

    private sealed class ObjectIdAllocator
    {
        private uint _playerSeq;
        private uint _bossSeq;
        private uint _helperSeq;
        private uint _eventObjSeq;
        private uint _otherSeq;

        public ulong Next(ReplayEntityKind kind) => kind switch
        {
            ReplayEntityKind.Player => 0x1000_0000UL + (++_playerSeq),
            ReplayEntityKind.Boss => 0x4000_0000UL + (++_bossSeq),
            ReplayEntityKind.Helper => 0x4100_0000UL + (++_helperSeq),
            ReplayEntityKind.EventObj => 0x5000_0000UL + (++_eventObjSeq),
            _ => 0x6000_0000UL + (++_otherSeq),
        };
    }

    private static uint ResolveTerritoryFromEncounterId(int encounterId) => encounterId switch
    {
        // Ultimates (verified via cn.fflogs.com worldData.zones & gameZone.id)
        1039 or 1047 or 1060 or 1073 or 280 => 733u, // UCOB
        1042 or 1048 or 1061 or 1074 => 777u,         // UWU
        1050 or 1062 or 1075 => 887u,                 // TEA
        1065 or 1076 => 968u,                         // DSR / DSW2
        1068 or 1077 => 1122u,                        // TOP
        1079 => 1238u,                                // FRU
        1085 => 1363u,                                // DMAD

        // 7.x Savage (m1s-m12s)
        93 => 1226u,  // m1s
        94 => 1228u,  // m2s
        95 => 1230u,  // m3s
        96 => 1232u,  // m4s
        97 => 1257u,  // m5s
        98 => 1259u,  // m6s
        99 => 1261u,  // m7s
        100 => 1263u, // m8s
        101 => 1321u, // m9s
        102 => 1323u, // m10s
        103 => 1325u, // m11s
        104 or 105 => 1327u, // m12s P1 / P2

        // 7.x Extreme
        1071 => 1196u, // ex70a
        1072 => 1201u, // ex70b
        1078 => 1243u, // ex71
        1080 => 1271u, // ex72
        1081 => 1296u, // ex73
        1082 => 1306u, // ex_mh
        1083 => 1308u, // ex74
        1084 => 1362u, // ex75

        // Other 7.x high-end
        2061 => 1241u, // ch01 Chaotic
        4548 => 1311u, // q1 Eminent Grief
        3013 => 1372u, // un5 Unreal Shinryu
        _ => 0u,
    };

    /// <summary>Normalize actor kinds shared by local logs and replay fixtures.</summary>
    public static ReplayEntityKind? TryParseEntityKind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var span = raw.AsSpan().Trim();
        if (EqualsIgnoreCase(span, "player")) return ReplayEntityKind.Player;
        if (EqualsIgnoreCase(span, "boss")) return ReplayEntityKind.Boss;
        if (EqualsIgnoreCase(span, "helper")
            || EqualsIgnoreCase(span, "npc")
            || EqualsIgnoreCase(span, "battlenpc")
            || EqualsIgnoreCase(span, "mechanic"))
        {
            return ReplayEntityKind.Helper;
        }
        if (EqualsIgnoreCase(span, "eventobj")) return ReplayEntityKind.EventObj;
        return null;
    }

    private static ReplayTimelineEventKind? TryParseTimelineEventKind(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
            return null;

        if (EqualsIgnoreCase(span, "caststarted") || EqualsIgnoreCase(span, "begincast")) return ReplayTimelineEventKind.CastStarted;
        if (EqualsIgnoreCase(span, "actioneffect") || EqualsIgnoreCase(span, "cast")) return ReplayTimelineEventKind.ActionEffect;
        if (EqualsIgnoreCase(span, "statusapplied") || EqualsIgnoreCase(span, "applybuff") || EqualsIgnoreCase(span, "applydebuff"))
            return ReplayTimelineEventKind.StatusApplied;
        if (EqualsIgnoreCase(span, "statusremoved") || EqualsIgnoreCase(span, "removebuff") || EqualsIgnoreCase(span, "removedebuff"))
            return ReplayTimelineEventKind.StatusRemoved;
        if (EqualsIgnoreCase(span, "headmarker") || EqualsIgnoreCase(span, "icon")) return ReplayTimelineEventKind.Headmarker;
        if (EqualsIgnoreCase(span, "tether")) return ReplayTimelineEventKind.Tether;
        if (EqualsIgnoreCase(span, "tetherbroken") || EqualsIgnoreCase(span, "untether") || EqualsIgnoreCase(span, "untethered"))
            return ReplayTimelineEventKind.TetherBroken;
        if (EqualsIgnoreCase(span, "castfinished")) return ReplayTimelineEventKind.CastFinished;
        if (EqualsIgnoreCase(span, "castcancelled") || EqualsIgnoreCase(span, "castcanceled")) return ReplayTimelineEventKind.CastCancelled;
        if (EqualsIgnoreCase(span, "eventobjectstate") || EqualsIgnoreCase(span, "estate")) return ReplayTimelineEventKind.EventObjectState;
        if (EqualsIgnoreCase(span, "eventobjectanimation") || EqualsIgnoreCase(span, "eanim")) return ReplayTimelineEventKind.EventObjectAnimation;
        if (EqualsIgnoreCase(span, "eventvfx") || EqualsIgnoreCase(span, "vfx")) return ReplayTimelineEventKind.EventVfx;
        if (EqualsIgnoreCase(span, "directorupdate")) return ReplayTimelineEventKind.DirectorUpdate;
        if (EqualsIgnoreCase(span, "legacymapeffect")) return ReplayTimelineEventKind.LegacyMapEffect;
        if (EqualsIgnoreCase(span, "npcyell") || EqualsIgnoreCase(span, "yell")) return ReplayTimelineEventKind.NpcYell;
        if (EqualsIgnoreCase(span, "mapeffect")) return ReplayTimelineEventKind.MapEffect;
        if (EqualsIgnoreCase(span, "eventobjspawn") || EqualsIgnoreCase(span, "actorcreated")) return ReplayTimelineEventKind.EventObjSpawn;
        if (EqualsIgnoreCase(span, "eventobjdespawn") || EqualsIgnoreCase(span, "actordestroyed")) return ReplayTimelineEventKind.EventObjDespawn;
        if (EqualsIgnoreCase(span, "playactiontimeline")) return ReplayTimelineEventKind.PlayActionTimeline;
        if (EqualsIgnoreCase(span, "weatherchanged") || EqualsIgnoreCase(span, "weather")) return ReplayTimelineEventKind.WeatherChanged;
        if (EqualsIgnoreCase(span, "targetabilitychanged") || EqualsIgnoreCase(span, "targetabilityupdate"))
            return ReplayTimelineEventKind.TargetabilityChanged;
        if (EqualsIgnoreCase(span, "damage")) return ReplayTimelineEventKind.Damage;
        if (EqualsIgnoreCase(span, "death")) return ReplayTimelineEventKind.Death;
        return null;
    }

    private static string? GetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    /// <summary>Read signed, unsigned or decimal-string actor IDs without losing high bits.</summary>
    public static long GetActorId(JsonElement obj, string prop, long fallback)
    {
        if (!obj.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
            return fallback;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetInt64(out var v))
                return v;
            if (el.TryGetUInt64(out var uv))
                return unchecked((long)uv);
            return fallback;
        }
        if (el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString();
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
                return sv;
            if (ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var suv))
                return unchecked((long)suv);
        }
        return fallback;
    }

    private static long? GetNullableActorId(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetInt64(out var v))
                return v;
            if (el.TryGetUInt64(out var uv))
                return unchecked((long)uv);
            return null;
        }
        if (el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString();
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
                return sv;
            if (ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var suv))
                return unchecked((long)suv);
        }
        return null;
    }

    private static long GetInt64(JsonElement obj, string prop, long fallback)
    {
        if (!obj.TryGetProperty(prop, out var el))
            return fallback;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var v))
            return v;
        if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
            return sv;
        return fallback;
    }

    private static long? GetNullableInt64(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var v))
            return v;
        if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
            return sv;
        return null;
    }

    private static int? GetNullableInt32(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetInt32(out var v))
                return v;
            if (el.TryGetInt64(out var lv))
                return (int)Math.Clamp(lv, int.MinValue, int.MaxValue);
            return null;
        }
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
            return sv;
        return null;
    }

    private static uint? GetNullableUInt32(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetUInt32(out var v))
                return v;
            if (el.TryGetInt64(out var lv) && lv >= 0)
                return (uint)Math.Min(uint.MaxValue, lv);
            return null;
        }
        if (el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString();
            if (uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
                return sv;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var slv) && slv >= 0)
                return (uint)Math.Min(uint.MaxValue, slv);
        }
        return null;
    }

    private static uint GetUInt32(JsonElement obj, string prop, uint fallback)
    {
        if (!obj.TryGetProperty(prop, out var el))
            return fallback;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetUInt32(out var v))
                return v;
            if (el.TryGetInt64(out var lv) && lv >= 0)
                return (uint)Math.Min(uint.MaxValue, lv);
            return fallback;
        }
        if (el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString();
            if (uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
                return sv;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var slv) && slv >= 0)
                return (uint)Math.Min(uint.MaxValue, slv);
        }
        return fallback;
    }

    private static ulong GetUInt64(JsonElement obj, string prop, ulong fallback)
    {
        if (!obj.TryGetProperty(prop, out var el))
            return fallback;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetUInt64(out var v))
            return v;
        if (el.ValueKind == JsonValueKind.String && ulong.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
            return sv;
        return fallback;
    }

    private static float GetFloat(JsonElement obj, string prop, float fallback)
    {
        if (!obj.TryGetProperty(prop, out var el))
            return fallback;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetSingle(out var v) && float.IsFinite(v))
            return v;
        if (el.ValueKind == JsonValueKind.String
            && float.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sv)
            && float.IsFinite(sv))
            return sv;
        return fallback;
    }

    private static float? GetNullableFloat(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetSingle(out var v) && float.IsFinite(v))
            return v;
        if (el.ValueKind == JsonValueKind.String
            && float.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sv)
            && float.IsFinite(sv))
            return sv;
        return null;
    }

    private static bool GetBool(JsonElement obj, string prop, bool fallback)
    {
        if (!obj.TryGetProperty(prop, out var el))
            return fallback;
        if (el.ValueKind == JsonValueKind.True)
            return true;
        if (el.ValueKind == JsonValueKind.False)
            return false;
        return fallback;
    }

    private sealed class ActorTrackBuilder
    {
        public long ActorId { get; init; }
        public ulong ObjectId { get; init; }
        public uint DataId { get; set; }
        public uint RenderFlags { get; set; }
        public uint BattleNpcNameId { get; set; }
        public string Name { get; set; } = string.Empty;
        public ReplayEntityKind Kind { get; set; }
        public bool IsLazyStub { get; set; }
        public JobId JobId { get; set; }
        public JobRole Role { get; set; }
        public PartyPosition PartyPosition { get; set; }
        public float HitboxRadiusYalms { get; set; }
        public uint MaxHp { get; set; }
        public uint? RecordedMaxHp { get; set; }
        public bool InitialTargetable { get; set; }
        public bool IsFriendlyNpc { get; set; }
        public bool TookPlayerDamage { get; set; }
        public bool DealtDamageToPlayer { get; set; }
        public bool CastHostileAtPlayer { get; set; }
        public bool ReceivedPlayerHealOrBuff { get; set; }
        public bool TookNpcDamage { get; set; }
        public bool HasExplicitAugmentTargetability { get; set; }
        public long SpawnAtMs { get; set; }
        public bool PresentAtStart { get; set; }
        public long? DespawnAtMs { get; set; }
        public long? DeathAtMs { get; set; }
        public long? FirstTargetabilityUpdateMs { get; private set; }
        public bool FirstTargetabilityUpdateValue { get; private set; }
        public long? FirstCombatActionMs { get; private set; }
        public long? FirstObservedMs { get; private set; }
        public long? LastObservedMs { get; private set; }
        private bool? _lastTargetable;
        private long _lastWaypointAtMs = long.MinValue;
        public float LastFacing { get; private set; }
        public bool LastTargetable { get => _lastTargetable ?? InitialTargetable; set => _lastTargetable = value; }
        public List<ReplayActorWaypoint> Waypoints { get; } = [];

        public void RecordObserved(long atMs)
        {
            if (!FirstObservedMs.HasValue || atMs < FirstObservedMs.Value)
                FirstObservedMs = atMs;
            if (!LastObservedMs.HasValue || atMs > LastObservedMs.Value)
                LastObservedMs = atMs;
        }

        public void RecordTargetabilityUpdate(long atMs, bool isTargetable)
        {
            RecordObserved(atMs);
            if (FirstTargetabilityUpdateMs.HasValue)
                return;
            FirstTargetabilityUpdateMs = atMs;
            FirstTargetabilityUpdateValue = isTargetable;
        }

        public void RecordCombatAction(long atMs)
        {
            RecordObserved(atMs);
            if (!FirstCombatActionMs.HasValue || atMs < FirstCombatActionMs.Value)
                FirstCombatActionMs = atMs;
        }

        /// <summary>
        /// 对于未标记为开场存在的 Helper/EventObj，若首次观测时间晚于 2s，
        /// 则将 SpawnAtMs 推迟到首次观测前 1s，避免未生成实体在 t=0 停留在 (0,0)。
        /// </summary>
        public void ApplyDeferredSpawn()
        {
            if (Kind is not (ReplayEntityKind.Helper or ReplayEntityKind.EventObj)
                || PresentAtStart
                || HasExplicitAugmentTargetability
                || SpawnAtMs > 0L
                || FirstObservedMs is not { } firstObsMs
                || firstObsMs <= 2_000L)
            {
                return;
            }

            SpawnAtMs = Math.Max(0L, firstObsMs - 1_000L);
        }

        public bool TryGetLatestWaypointAtOrBefore(long atMs, out ReplayActorWaypoint result)
        {
            var found = false;
            var bestAtMs = long.MinValue;
            result = default;
            for (var i = 0; i < Waypoints.Count; i++)
            {
                var wp = Waypoints[i];
                if (wp.AtMs <= atMs && (!found || wp.AtMs >= bestAtMs))
                {
                    found = true;
                    bestAtMs = wp.AtMs;
                    result = wp;
                }
            }
            return found;
        }

        /// <summary>
        /// 若非玩家 Boss/Helper 首次 targetabilityupdate 为可选中且晚于 5s，且此前无 begincast/cast/damage 事件，
        /// 则将其初始状态及该时刻之前的轨迹点修正为不可选中（避免 P2–P5 Boss 在 P1 被误选）。
        /// </summary>
        public void ApplyDeferredTargetability()
        {
            if (Kind is not (ReplayEntityKind.Boss or ReplayEntityKind.Helper)
                || HasExplicitAugmentTargetability
                || FirstTargetabilityUpdateMs is not { } firstTuMs
                || firstTuMs <= 5_000L
                || !FirstTargetabilityUpdateValue)
            {
                return;
            }

            if (FirstCombatActionMs is { } firstActMs && firstActMs < firstTuMs)
                return;

            InitialTargetable = false;
            Waypoints.Sort(static (a, b) => a.AtMs.CompareTo(b.AtMs));
            for (var i = 0; i < Waypoints.Count; i++)
            {
                if (Waypoints[i].AtMs < firstTuMs)
                    Waypoints[i] = Waypoints[i] with { IsTargetable = false };
            }

            if (Waypoints.Count > 0 && Waypoints[0].AtMs >= firstTuMs)
            {
                var earliest = Waypoints[0];
                Waypoints.Insert(0, new ReplayActorWaypoint(
                    Math.Max(0L, firstTuMs - 1L),
                    earliest.X,
                    earliest.Z,
                    earliest.FacingRad,
                    IsTargetable: false));
            }
        }

        public void AddWaypoint(ReplayActorWaypoint wp)
        {
            RecordObserved(wp.AtMs);
            if (wp.AtMs >= _lastWaypointAtMs)
            {
                _lastWaypointAtMs = wp.AtMs;
                LastFacing = wp.FacingRad;
                LastTargetable = wp.IsTargetable;
            }

            if (Waypoints.Count > 0 && Waypoints[^1].AtMs == wp.AtMs)
                Waypoints[^1] = MergeWaypoint(Waypoints[^1], wp);
            else
                Waypoints.Add(wp);
        }

        private static ReplayActorWaypoint MergeWaypoint(ReplayActorWaypoint existing, ReplayActorWaypoint incoming)
            => incoming with
            {
                CurrentHp = incoming.CurrentHp ?? existing.CurrentHp,
                RenderFlags = incoming.RenderFlags != 0u ? incoming.RenderFlags : existing.RenderFlags,
                BattleNpcNameId = incoming.BattleNpcNameId != 0u ? incoming.BattleNpcNameId : existing.BattleNpcNameId,
            };

        public ReplayActorTrack Build()
        {
            Waypoints.Sort(static (a, b) => a.AtMs.CompareTo(b.AtMs));

            ReplayActorWaypoint[] merged;
            if (Waypoints.Count <= 1)
            {
                merged = Waypoints.ToArray();
            }
            else
            {
                var compact = new List<ReplayActorWaypoint>(Waypoints.Count) { Waypoints[0] };
                for (var i = 1; i < Waypoints.Count; i++)
                {
                    var wp = Waypoints[i];
                    if (compact[^1].AtMs == wp.AtMs)
                        compact[^1] = MergeWaypoint(compact[^1], wp);
                    else
                        compact.Add(wp);
                }
                merged = compact.ToArray();
            }

            return new ReplayActorTrack
            {
                ActorId = ActorId,
                ObjectId = ObjectId,
                DataId = DataId,
                RenderFlags = RenderFlags,
                BattleNpcNameId = BattleNpcNameId,
                Name = Name,
                Kind = Kind,
                JobId = JobId,
                Role = Role,
                PartyPosition = PartyPosition,
                HitboxRadiusYalms = HitboxRadiusYalms,
                MaxHp = MaxHp,
                RecordedMaxHp = RecordedMaxHp,
                InitialTargetable = InitialTargetable,
                IsFriendlyNpc = IsFriendlyNpc,
                SpawnAtMs = SpawnAtMs,
                PresentAtStart = PresentAtStart,
                DespawnAtMs = DespawnAtMs,
                DeathAtMs = DeathAtMs,
                Waypoints = merged,
            };
        }
    }

    /// <summary>Interprets only shapes with enough recorded dimensions to draw them.</summary>
    public static ReplayCastGeometry? ReadCastGeometry(JsonElement data, long actor, uint action, long atMs)
    {
        var type = GetUInt32(data, "castType", 0u);
        var shape = type switch
        {
            2 or 5 or 7 => "circle",
            4 or 12 => "rect",
            11 => "cross",
            3 or 13 when GetFloat(data, "coneHalfAngleRad", 0f) > 0f => "cone",
            10 when GetFloat(data, "innerRadius", 0f) > 0f => "donut",
            _ => null,
        };
        var range = GetFloat(data, "effectRange", 0f);
        var duration = GetInt64(data, "castRemMs", 0L);
        if (duration <= 0L)
            duration = GetInt64(data, "castTotalMs", GetInt64(data, "castDurationMs", 0L));
        if (shape is null || range is <= 0f or > 200f || duration is <= 0L or > 120_000L || atMs > long.MaxValue - duration)
            return null;

        var ground = GetBool(data, "targetArea", false);
        var x = GetNullableFloat(data, ground ? "castX" : "actorX");
        var z = GetNullableFloat(data, ground ? "castZ" : "actorZ");
        if (x is null || z is null)
            return null;

        var width = shape switch
        {
            "rect" or "cross" => GetFloat(data, "xAxis", 0f) / 2f,
            "cone" => GetFloat(data, "coneHalfAngleRad", 0f),
            "donut" => GetFloat(data, "innerRadius", 0f),
            _ => 0f,
        };
        if (shape is "rect" or "cross" && width <= 0f)
            return null;
        var facing = GetFloat(data, "castRot", GetFloat(data, "actorRot", 0f));
        return new ReplayCastGeometry(action, shape, x.Value, z.Value, range, width, facing, atMs + duration, actor);
    }

    private static void BackfillCastStartedGeometryFromActionEffects(
        List<ReplayTimelineEvent> events,
        Dictionary<long, ActorTrackBuilder> actorBuilders,
        Dictionary<long, long> baseActorIdByEffectiveId,
        ObjectIdAllocator objectIds,
        ref long nextInstanceActorId,
        ref int seq)
    {
        const float SamePositionDistSqThreshold = 0.25f;
        const long SiblingImpactWindowMs = 250L;

        static bool IsSamePosition(float x1, float z1, float x2, float z2)
        {
            var dx = x1 - x2;
            var dz = z1 - z2;
            return (dx * dx) + (dz * dz) <= SamePositionDistSqThreshold;
        }

        static void ComputeCastWindow(ReplayTimelineEvent ev, out long expectedEndMs, out long minAtMs, out long maxAtMs)
        {
            var dur = Math.Max(500L, ev.CastDurationMs ?? 3_000L);
            expectedEndMs = ev.AtMs + dur;
            minAtMs = ev.CastDurationMs.HasValue
                ? ev.AtMs + Math.Max(200L, (long)(dur * 0.55))
                : ev.AtMs;
            maxAtMs = expectedEndMs + 1_500L;
        }

        static bool HasWaypointAt(ActorTrackBuilder builder, long atMs)
        {
            for (var wi = 0; wi < builder.Waypoints.Count; wi++)
            {
                if (builder.Waypoints[wi].AtMs == atMs)
                    return true;
            }
            return false;
        }

        long GetBaseActorId(long actorId) =>
            baseActorIdByEffectiveId.TryGetValue(actorId, out var baseId) ? baseId : actorId;

        var originalCount = events.Count;
        var matchedEffects = new bool[originalCount];
        var matchedImpactAtMs = new long?[originalCount];

        // Pass 1：精确同源（SourceActorId）回填读条坐标，仅消费同一坐标簇的并发 ActionEffect。
        for (var i = 0; i < originalCount; i++)
        {
            var ev = events[i];
            if (ev.Kind != ReplayTimelineEventKind.CastStarted || ev.ActionId == 0u)
                continue;

            ComputeCastWindow(ev, out var expectedEndMs, out var minAtMs, out var maxAtMs);

            var bestPrimaryIdx = -1;
            var bestPrimaryDiff = long.MaxValue;
            var bestPrimaryTargetMatch = false;
            var bestPrimaryPosMatch = false;

            var bestFallbackIdx = -1;
            var bestFallbackDiff = long.MaxValue;
            var bestFallbackTargetMatch = false;
            var bestFallbackPosMatch = false;

            var evHasPos = ev.X.HasValue && ev.Z.HasValue;

            for (var j = i + 1; j < originalCount; j++)
            {
                var cand = events[j];
                if (cand.AtMs > maxAtMs)
                    break;
                if (matchedEffects[j]
                    || cand.Kind != ReplayTimelineEventKind.ActionEffect
                    || cand.SourceActorId != ev.SourceActorId
                    || cand.ActionId != ev.ActionId
                    || !cand.X.HasValue
                    || !cand.Z.HasValue)
                {
                    continue;
                }

                var diff = Math.Abs(cand.AtMs - expectedEndMs);
                var targetMatch = !ev.TargetActorId.HasValue || cand.TargetActorId == ev.TargetActorId;
                var posMatch = evHasPos && IsSamePosition(ev.X!.Value, ev.Z!.Value, cand.X.Value, cand.Z.Value);

                if (cand.AtMs >= minAtMs)
                {
                    var better = bestPrimaryIdx < 0
                        || (posMatch && !bestPrimaryPosMatch)
                        || (posMatch == bestPrimaryPosMatch && (
                            (diff + 200L < bestPrimaryDiff)
                            || (Math.Abs(diff - bestPrimaryDiff) <= 200L && targetMatch && !bestPrimaryTargetMatch)
                            || (targetMatch == bestPrimaryTargetMatch && diff < bestPrimaryDiff)));
                    if (better)
                    {
                        bestPrimaryIdx = j;
                        bestPrimaryDiff = diff;
                        bestPrimaryTargetMatch = targetMatch;
                        bestPrimaryPosMatch = posMatch;
                    }
                }
                else
                {
                    var better = bestFallbackIdx < 0
                        || (posMatch && !bestFallbackPosMatch)
                        || (posMatch == bestFallbackPosMatch && (
                            (diff + 200L < bestFallbackDiff)
                            || (Math.Abs(diff - bestFallbackDiff) <= 200L && targetMatch && !bestFallbackTargetMatch)
                            || (targetMatch == bestFallbackTargetMatch && diff < bestFallbackDiff)));
                    if (better)
                    {
                        bestFallbackIdx = j;
                        bestFallbackDiff = diff;
                        bestFallbackTargetMatch = targetMatch;
                        bestFallbackPosMatch = posMatch;
                    }
                }
            }

            var bestIdx = bestPrimaryIdx >= 0 ? bestPrimaryIdx : bestFallbackIdx;
            if (bestIdx >= 0)
            {
                var matched = events[bestIdx];
                matchedImpactAtMs[i] = matched.AtMs;
                if (!(ev.X.HasValue && ev.Z.HasValue && ev.FacingRad.HasValue))
                {
                    var updated = ev with
                    {
                        X = ev.X ?? matched.X,
                        Z = ev.Z ?? matched.Z,
                        FacingRad = ev.FacingRad ?? matched.FacingRad,
                    };
                    events[i] = updated;
                    if (updated.X.HasValue
                        && updated.Z.HasValue
                        && actorBuilders.TryGetValue(updated.SourceActorId, out var evBuilder)
                        && evBuilder.Kind == ReplayEntityKind.Helper
                        && !HasWaypointAt(evBuilder, updated.AtMs))
                    {
                        evBuilder.AddWaypoint(new ReplayActorWaypoint(
                            updated.AtMs,
                            updated.X.Value,
                            updated.Z.Value,
                            updated.FacingRad ?? evBuilder.LastFacing,
                            evBuilder.LastTargetable));
                    }
                }

                // 仅将同一时刻、同源、同技能且同一坐标（<=0.5y）的多目标 ActionEffect 归为同一次判定，
                // 保留同波次不同坐标的多塔判定供 Pass 2 展开为独立合成读条。
                for (var k = bestIdx; k < originalCount && events[k].AtMs == matched.AtMs; k++)
                {
                    var peer = events[k];
                    if (peer.Kind == ReplayTimelineEventKind.ActionEffect
                        && peer.SourceActorId == matched.SourceActorId
                        && peer.ActionId == matched.ActionId
                        && (!peer.X.HasValue || !peer.Z.HasValue
                            || IsSamePosition(peer.X.Value, peer.Z.Value, matched.X!.Value, matched.Z!.Value)))
                    {
                        matchedEffects[k] = true;
                    }
                }
                for (var k = bestIdx - 1; k >= 0 && events[k].AtMs == matched.AtMs; k--)
                {
                    var peer = events[k];
                    if (peer.Kind == ReplayTimelineEventKind.ActionEffect
                        && peer.SourceActorId == matched.SourceActorId
                        && peer.ActionId == matched.ActionId
                        && (!peer.X.HasValue || !peer.Z.HasValue
                            || IsSamePosition(peer.X.Value, peer.Z.Value, matched.X!.Value, matched.Z!.Value)))
                    {
                        matchedEffects[k] = true;
                    }
                }
            }
        }

        // Pass 2：展开 FFLogs 去重的并发匿名 Helper begincast（同一基础 Helper 在读条结束窗内
        // 结算 K 个互异 (X,Z) 落点时，克隆 K-1 条独立合成 CastStarted 并保证各自拥有唯一 Helper SourceActorId）。
        List<ReplayTimelineEvent>? addedCastStarted = null;
        var synthCounter = 0;

        for (var i = 0; i < originalCount; i++)
        {
            var ev = events[i];
            if (ev.Kind != ReplayTimelineEventKind.CastStarted || ev.ActionId == 0u)
                continue;
            if (!actorBuilders.TryGetValue(ev.SourceActorId, out var srcBuilder)
                || srcBuilder.Kind != ReplayEntityKind.Helper)
            {
                continue;
            }

            ComputeCastWindow(ev, out var expectedEndMs, out var minAtMs, out var maxAtMs);
            var baseActorId = GetBaseActorId(ev.SourceActorId);

            long anchorMs;
            if (matchedImpactAtMs[i].HasValue)
            {
                anchorMs = matchedImpactAtMs[i]!.Value;
            }
            else
            {
                var foundFallback = false;
                var bestDiff = long.MaxValue;
                anchorMs = 0L;
                for (var j = i + 1; j < originalCount; j++)
                {
                    var cand = events[j];
                    if (cand.AtMs > maxAtMs)
                        break;
                    if (cand.AtMs < minAtMs
                        || matchedEffects[j]
                        || cand.Kind != ReplayTimelineEventKind.ActionEffect
                        || cand.ActionId != ev.ActionId
                        || !cand.X.HasValue
                        || !cand.Z.HasValue
                        || GetBaseActorId(cand.SourceActorId) != baseActorId)
                    {
                        continue;
                    }

                    var diff = Math.Abs(cand.AtMs - expectedEndMs);
                    if (!foundFallback || diff < bestDiff)
                    {
                        foundFallback = true;
                        bestDiff = diff;
                        anchorMs = cand.AtMs;
                    }
                }

                if (!foundFallback)
                    continue;
            }

            var windowStartMs = Math.Max(minAtMs, anchorMs - SiblingImpactWindowMs);
            var windowEndMs = Math.Min(maxAtMs, anchorMs + SiblingImpactWindowMs);

            var clusters = new List<(float X, float Z, float? FacingRad, long OriginalSourceActorId, long ImpactAtMs, List<int> EventIndices)>();
            for (var j = i + 1; j < originalCount; j++)
            {
                var cand = events[j];
                if (cand.AtMs > windowEndMs)
                    break;
                if (cand.AtMs < windowStartMs
                    || matchedEffects[j]
                    || cand.Kind != ReplayTimelineEventKind.ActionEffect
                    || cand.ActionId != ev.ActionId
                    || !cand.X.HasValue
                    || !cand.Z.HasValue
                    || GetBaseActorId(cand.SourceActorId) != baseActorId)
                {
                    continue;
                }

                var cx = cand.X.Value;
                var cz = cand.Z.Value;
                if (ev.X.HasValue && ev.Z.HasValue && IsSamePosition(cx, cz, ev.X.Value, ev.Z.Value))
                {
                    matchedEffects[j] = true;
                    continue;
                }

                var mergedIntoExisting = false;
                for (var ci = 0; ci < clusters.Count; ci++)
                {
                    if (IsSamePosition(cx, cz, clusters[ci].X, clusters[ci].Z))
                    {
                        clusters[ci].EventIndices.Add(j);
                        matchedEffects[j] = true;
                        mergedIntoExisting = true;
                        break;
                    }
                }

                if (!mergedIntoExisting)
                {
                    clusters.Add((cx, cz, cand.FacingRad, cand.SourceActorId, cand.AtMs, [j]));
                    matchedEffects[j] = true;
                }
            }

            if (clusters.Count == 0)
                continue;

            var claimedSourceIds = new HashSet<long>();
            var startClusterIdx = 0;
            if (!ev.X.HasValue || !ev.Z.HasValue)
            {
                var c0 = clusters[0];
                ev = ev with
                {
                    X = c0.X,
                    Z = c0.Z,
                    FacingRad = ev.FacingRad ?? c0.FacingRad,
                };
                events[i] = ev;
                if (!HasWaypointAt(srcBuilder, ev.AtMs))
                {
                    srcBuilder.AddWaypoint(new ReplayActorWaypoint(
                        ev.AtMs,
                        c0.X,
                        c0.Z,
                        ev.FacingRad ?? srcBuilder.LastFacing,
                        srcBuilder.LastTargetable));
                }
                claimedSourceIds.Add(ev.SourceActorId);
                startClusterIdx = 1;
            }
            else
            {
                claimedSourceIds.Add(ev.SourceActorId);
            }

            for (var ci = startClusterIdx; ci < clusters.Count; ci++)
            {
                var c = clusters[ci];
                long synthSourceId;
                if (!claimedSourceIds.Contains(c.OriginalSourceActorId)
                    && actorBuilders.TryGetValue(c.OriginalSourceActorId, out var existingSibling)
                    && existingSibling.Kind == ReplayEntityKind.Helper)
                {
                    synthSourceId = c.OriginalSourceActorId;
                    claimedSourceIds.Add(synthSourceId);
                    existingSibling.RecordCombatAction(ev.AtMs);
                    if (!HasWaypointAt(existingSibling, ev.AtMs))
                    {
                        existingSibling.AddWaypoint(new ReplayActorWaypoint(
                            ev.AtMs,
                            c.X,
                            c.Z,
                            c.FacingRad ?? existingSibling.LastFacing,
                            existingSibling.LastTargetable));
                    }
                }
                else
                {
                    while (actorBuilders.ContainsKey(nextInstanceActorId) && nextInstanceActorId > long.MinValue)
                        nextInstanceActorId--;
                    synthSourceId = nextInstanceActorId;
                    if (nextInstanceActorId > long.MinValue)
                        nextInstanceActorId--;

                    var synthBuilder = new ActorTrackBuilder
                    {
                        ActorId = synthSourceId,
                        ObjectId = objectIds.Next(ReplayEntityKind.Helper),
                        DataId = srcBuilder.DataId != 0u ? srcBuilder.DataId : ev.SourceDataId,
                        Name = $"{srcBuilder.Name} #synth{++synthCounter}",
                        Kind = ReplayEntityKind.Helper,
                        HitboxRadiusYalms = srcBuilder.HitboxRadiusYalms,
                        MaxHp = srcBuilder.MaxHp,
                        InitialTargetable = false,
                        SpawnAtMs = Math.Max(0L, ev.AtMs - 100L),
                        DespawnAtMs = c.ImpactAtMs + 500L,
                    };
                    synthBuilder.RecordCombatAction(ev.AtMs);
                    synthBuilder.RecordCombatAction(c.ImpactAtMs);
                    synthBuilder.AddWaypoint(new ReplayActorWaypoint(ev.AtMs, c.X, c.Z, c.FacingRad ?? 0f, false));
                    synthBuilder.AddWaypoint(new ReplayActorWaypoint(c.ImpactAtMs, c.X, c.Z, c.FacingRad ?? 0f, false));
                    actorBuilders[synthSourceId] = synthBuilder;
                    baseActorIdByEffectiveId[synthSourceId] = baseActorId;
                    claimedSourceIds.Add(synthSourceId);

                    for (var ei = 0; ei < c.EventIndices.Count; ei++)
                    {
                        var idx = c.EventIndices[ei];
                        events[idx] = events[idx] with { SourceActorId = synthSourceId };
                    }
                }

                addedCastStarted ??= [];
                addedCastStarted.Add(ev with
                {
                    Sequence = ++seq,
                    SourceActorId = synthSourceId,
                    TargetActorId = ev.TargetActorId == ev.SourceActorId ? synthSourceId : ev.TargetActorId,
                    X = c.X,
                    Z = c.Z,
                    FacingRad = c.FacingRad ?? ev.FacingRad,
                });
            }
        }

        if (addedCastStarted is { Count: > 0 })
        {
            events.AddRange(addedCastStarted);
            events.Sort(static (a, b) =>
            {
                var cmp = a.AtMs.CompareTo(b.AtMs);
                return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
            });
        }
    }

    private static ReplayTimelineEvent WithHp(ReplayTimelineEvent timelineEvent, FflogsEncounterEvent source)
    {
        if (source.ResolvedSourceHp is null
            && source.ResolvedSourceMaxHp is null
            && source.ResolvedTargetHp is null
            && source.ResolvedTargetMaxHp is null)
            return timelineEvent;

        return timelineEvent with
        {
            SourceHp = source.ResolvedSourceHp,
            SourceMaxHp = source.ResolvedSourceMaxHp,
            TargetHp = source.ResolvedTargetHp,
            TargetMaxHp = source.ResolvedTargetMaxHp,
        };
    }

}
