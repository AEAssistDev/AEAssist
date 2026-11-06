using System.Text.Json;
using AEAssist4.BardAI.Data.Facts;
using AEAssist4.BardAI.Data.Reference;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// `data ingest` 与 `data reference` 这两条命令的正文：**归一**（v2 缓存 → 一行序列）与
/// **冻结**（序列 → manifest）。
///
/// <para>
/// 这两个命令以前是桩（打印 "lands with B2/B5" 并退出 2），所以版更流水线第 1 步
/// 一直"没有 ingest 正文"。这一组测试钉的是**可复算的那几件事**：
/// 分类只查表不猜、诗人身份按参考集走、行是单行且字段名与 Trainer 侧逐字一致、
/// 清单的六项计数与逐 guid 直方图能从序列独立复算出来。
/// </para>
/// <para>
/// 不读真实 artifacts：所有缓存与序列都在临时目录里现造。真实语料的读数由 `data reference` / `eval kpi` 在运行时产出。
/// </para>
/// </summary>
public sealed class ReferencePipelineTests
{
    private const string Report = "AbCdEf1234";
    private static readonly int Fight = (int)JobIds.Current.Actor("referenceSequence", "fight");
    private static readonly int Bard = (int)JobIds.Current.Actor("referenceSequence", "bard");
    private static readonly int OtherBard = (int)JobIds.Current.Actor("referenceSequence", "otherBard");
    private static readonly int Boss = (int)JobIds.Current.Actor("referenceSequence", "boss");
    private static readonly int SecondBoss = (int)JobIds.Current.Actor("referenceSequence", "secondBoss");
    private static readonly uint CausticBite = JobIds.Current.Actions.CausticBite;
    private static readonly uint HeavyShot = JobIds.Current.Actions.Burst;
    private static readonly uint RagingStrikes = JobIds.Current.Actions.RagingStrikes;
    private static readonly uint AutoAttack = JobIds.Current.Actions.AutoAttack;
    private static readonly uint Potion = JobIds.Current.Items.Potion;

    /// <summary>
    /// 归一后的动作分类**只认动作表**：表内按 kind、表外按 `ItemGuidFloor` 分 `item`/`unknown`，
    /// 自动攻击（guid 8）整条剔除。这三条合起来才是"这一行能被复算"的前提。
    /// </summary>
    [Fact]
    public void ActionsAreClassifiedByTheFactsTableAndNeverGuessed()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFacts(root);
            WriteCache(root, "v2", [
                Cast(1_000, Bard, Boss, CausticBite, "烈毒咬箭"),
                Cast(2_000, Bard, Boss, HeavyShot, "爆发射击"),
                Cast(3_000, OtherBard, Boss, HeavyShot, "爆发射击"),
                Cast(4_000, Bard, Boss, AutoAttack, "攻击"),
                Cast(5_000, Bard, Boss, Potion, "Grade 4 Gemdraught"),
                Cast(6_000, Bard, Boss, 999_999, "Mystery"),
                Cast(7_000, Bard, SecondBoss, HeavyShot, "爆发射击"),
            ]);

            var table = FactsActionTable.Load(Path.Combine(root, "facts.json"));
            var row = ReferenceSequenceNormalizer.Normalize(
                Path.Combine(root, "v2", Report, "f" + Fight.ToString()), table);

            // 自动攻击与"别人的施法"都不进这一行：前者不是技能，后者不是这份 parse 的诗人。
            Assert.Equal(5, row.Actions.Count);
            Assert.Equal(["gcd", "gcd", "item", "unknown", "gcd"], row.Actions.Select(a => a.Kind).ToArray());
            Assert.Equal([true, true, false, false, true], row.Actions.Select(a => a.Mapped).ToArray());

            // 表外的 item 靠 guid 下限判出来，不靠名字；表外的小数字是 unknown。
            Assert.Equal(Potion, row.Actions[2].Id);
            Assert.False(row.Actions[2].Mapped);
            Assert.Equal(999_999u, row.Actions[3].Id);
            Assert.Equal("unknown", row.Actions[3].Kind);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    /// <summary>
    /// 目标分档与 Trainer 侧逐条同源：第二个 boss 只认 `actors.json` 的 `subType`，
    /// 负 targetID（FFLogs 的 Environment 哨兵）归 `party` 而不是 `none`。
    ///
    /// <para>
    /// 后一条是 2026-11-02 的规则（`FflogsSequenceImporter.ClassifyTarget` 的注释），
    /// 早于它的 `artifacts/fflogs/reference/` 里那些 `-1` 还写着 `none`。两条规则在重放上
    /// 落到同一个格子（`HostileTargetFor` 对 `none` 与 `party` 都送主目标），所以这里钉语义、
    /// 不钉"和旧文件一样"。
    /// </para>
    /// </summary>
    [Fact]
    public void TargetsSplitTheSecondBossAndSendEnvironmentCastsToTheParty()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFacts(root);
            WriteCache(root, "v2", [
                Cast(1_000, Bard, Boss, HeavyShot, "爆发射击"),
                Cast(2_000, Bard, SecondBoss, HeavyShot, "爆发射击"),
                Cast(3_000, Bard, Bard, RagingStrikes, "猛者强击"),
                Cast(4_000, Bard, -1, HeavyShot, "爆发射击"),
                Cast(5_000, Bard, Boss, HeavyShot, "爆发射击"),
            ]);

            var table = FactsActionTable.Load(Path.Combine(root, "facts.json"));
            var row = ReferenceSequenceNormalizer.Normalize(
                Path.Combine(root, "v2", Report, "f" + Fight.ToString()), table);

            Assert.Equal(
                ["boss", "boss2", "self", "party", "boss"],
                row.Actions.Select(action => action.Target).ToArray());

            // 原始 targetID 逐条留在 actorTarget 里：归一不丢事实，只加一个分类。
            Assert.Equal(-1, row.Actions[3].ActorTarget);

            // 众数 boss 是出现最多的非自施 target ⇒ 5 号那发把 Boss 顶上，SecondBoss 落在 boss2。
            Assert.Equal(Boss, row.BossActorId);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    /// <summary>
    /// 缓存自己记的 `bardActorId` 会与参考集不一致（下载那次挑的人 ≠ 榜上那个人），
    /// 所以 `actorOverride` 必须真的改判、并在没有 cast 时报出**这份缓存里有谁**。
    /// </summary>
    [Fact]
    public void TheBardActorCanBeOverriddenAndTheErrorNamesTheCandidates()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFacts(root);
            // meta 写 9（这个 actor 一发都没打），真正的诗人是 21。
            WriteCache(root, "v2", [
                Cast(1_000, Bard, Boss, HeavyShot, "爆发射击"),
            ], metaBardActorId: 9);
            var directory = Path.Combine(root, "v2", Report, "f" + Fight.ToString());
            var table = FactsActionTable.Load(Path.Combine(root, "facts.json"));

            var failure = Assert.Throws<InvalidDataException>(() =>
                ReferenceSequenceNormalizer.Normalize(directory, table));
            Assert.Contains("has no cast events for actor 9", failure.Message, StringComparison.Ordinal);
            Assert.Contains("21(Probe Bard", failure.Message, StringComparison.Ordinal);
            Assert.Contains("pass --actor=<id>", failure.Message, StringComparison.Ordinal);

            var row = ReferenceSequenceNormalizer.Normalize(directory, table, Bard);
            Assert.Equal(Bard, row.BardActorId);
            Assert.Equal("Probe Bard", row.Player);
            Assert.Single(row.Actions);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    /// <summary>
    /// 序列文件是**逐行 JSON**：一行一份 parse、行尾 `\n`、无 BOM、字段名与 Trainer 侧
    /// `FflogsReferenceSequence` 逐字一致（`aDPS`/`rDPS` 是那两个怪名字）。
    /// 单行是硬要求——下游按行读，多打一次缩进就整份读不回来。
    /// </summary>
    [Fact]
    public void TheSequenceFileStaysOneParsePerLineWithTheTrainerFieldNames()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFacts(root);
            WriteCache(root, "v2", [Cast(1_000, Bard, Boss, HeavyShot, "爆发射击")]);
            var table = FactsActionTable.Load(Path.Combine(root, "facts.json"));
            var row = ReferenceSequenceNormalizer.Normalize(
                Path.Combine(root, "v2", Report, "f" + Fight.ToString()), table);

            var path = Path.Combine(root, "reference-sequences.jsonl");
            ReferenceSequenceWriter.Write(path, [row, row with { Rank = 2 }, row with { Rank = 3 }]);

            var bytes = File.ReadAllBytes(path);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

            var text = File.ReadAllText(path);
            Assert.Equal(3, text.Count(c => c == '\n'));
            Assert.DoesNotContain("\r", text, StringComparison.Ordinal);

            var first = text.Split('\n')[0];
            Assert.DoesNotContain("\n", first, StringComparison.Ordinal);
            using var document = JsonDocument.Parse(first);
            var rootElement = document.RootElement;
            Assert.Equal(Bard, rootElement.GetProperty("bardActorId").GetInt32());
            Assert.Equal(Boss, rootElement.GetProperty("bossActorId").GetInt32());
            // 两个怪名字的大小写是外部契约，改了就与历史参考集对不上。
            Assert.True(rootElement.TryGetProperty("aDPS", out _));
            Assert.True(rootElement.TryGetProperty("rDPS", out _));

            var action = rootElement.GetProperty("actions")[0];
            foreach (var field in new[] { "t", "id", "name", "kind", "mapped", "target", "actorTarget" })
                Assert.True(action.TryGetProperty(field, out _), $"action row lost '{field}'");

            // 读回来必须与写出去的那一行等值（除我们刻意没填的排名字段）。
            var restored = ReferenceSequenceReader.Read(path);
            Assert.Equal(3, restored.Count);
            Assert.Equal(row.Actions.Count, restored[0].Actions.Count);
            Assert.Equal(row.Actions[0].Target, restored[0].Actions[0].Target);
            Assert.Equal(row.Actions[0].ActorTarget, restored[0].Actions[0].ActorTarget);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    /// <summary>
    /// 清单的每一栏都必须能从序列文件**独立复算**出来——否则它就又变成一份对不上的化石。
    ///
    /// <para>
    /// 六项计数（actions / gcd / ogcd / item / unknown / mapped）、死亡数、
    /// 逐 guid 直方图（含 count 降序、同 count 按 id 升序）与逐 parse 规模，全部在这里重数一遍。
    /// </para>
    /// </summary>
    [Fact]
    public void TheManifestIsRecomputableFromTheSequenceFileAlone()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFacts(root);
            WriteCache(root, "v2", [
                Cast(1_000, Bard, Boss, CausticBite, "烈毒咬箭"),
                Cast(2_000, Bard, Boss, HeavyShot, "爆发射击"),
                Cast(3_000, Bard, Boss, Potion, "Grade 4 Gemdraught"),
                Cast(4_000, Bard, Boss, HeavyShot, "爆发射击"),
                Death(5_000, Bard),
            ]);
            var table = FactsActionTable.Load(Path.Combine(root, "facts.json"));
            var row = ReferenceSequenceNormalizer.Normalize(
                Path.Combine(root, "v2", Report, "f" + Fight.ToString()), table);
            var sequencesPath = Path.Combine(root, "reference-sequences.jsonl");
            ReferenceSequenceWriter.Write(sequencesPath, [row, row with { Rank = 2 }]);
            var manifestPath = Path.Combine(root, "manifest.json");

            var exitCode = ReferenceManifestCommand.Run([
                "--corpus=" + root,
                "--set=" + Path.GetFileNameWithoutExtension(sequencesPath),
                "--facts=" + Path.Combine(root, "facts.json"),
                "--sequences=" + sequencesPath,
                "--out=" + manifestPath,
            ]);
            Assert.Equal(0, exitCode);

            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var manifest = document.RootElement;
            Assert.Equal(ReferenceManifest.SchemaName, manifest.GetProperty("schema").GetString());
            Assert.Equal(ReferenceManifest.SchemaVersion, manifest.GetProperty("version").GetInt32());
            Assert.Equal(2, manifest.GetProperty("parses").GetInt32());
            Assert.Equal(2 * row.Actions.Count, manifest.GetProperty("actions").GetInt32());
            Assert.Equal(2, manifest.GetProperty("deaths").GetInt32());
            Assert.Equal(table.Count, manifest.GetProperty("actionsInTable").GetInt32());
            Assert.Equal(table.FactsHash, manifest.GetProperty("factsHash").GetString());

            // 六项计数从序列重数一遍，逐项对齐。
            var counted = new Dictionary<string, int>(StringComparer.Ordinal);
            var mapped = 0;
            foreach (var each in new[] { row, row })
            {
                foreach (var action in each.Actions)
                {
                    counted[action.Kind] = counted.GetValueOrDefault(action.Kind) + 1;
                    if (action.Mapped)
                        mapped++;
                }
            }

            Assert.Equal(counted.GetValueOrDefault("gcd"), manifest.GetProperty("gcdActions").GetInt32());
            Assert.Equal(counted.GetValueOrDefault("ogcd"), manifest.GetProperty("ogcdActions").GetInt32());
            Assert.Equal(counted.GetValueOrDefault("item"), manifest.GetProperty("itemActions").GetInt32());
            Assert.Equal(counted.GetValueOrDefault("unknown"), manifest.GetProperty("unknownActions").GetInt32());
            Assert.Equal(mapped, manifest.GetProperty("mappedActions").GetInt32());

            // 直方图逐 guid 复算：count 降序、同 count 按 id 升序。
            var expected = row.Actions
                .GroupBy(action => action.Id)
                .Select(group => (Id: group.Key, Count: group.Count() * 2, Name: group.First().Name, group.First().Kind))
                .OrderByDescending(entry => entry.Count)
                .ThenBy(entry => entry.Id)
                .ToArray();
            var histogram = manifest.GetProperty("guidHistogram").EnumerateArray().ToArray();
            Assert.Equal(expected.Length, histogram.Length);
            for (var index = 0; index < expected.Length; index++)
            {
                Assert.Equal(expected[index].Id, histogram[index].GetProperty("id").GetInt64());
                Assert.Equal(expected[index].Count, histogram[index].GetProperty("count").GetInt32());
                Assert.Equal(expected[index].Kind, histogram[index].GetProperty("kind").GetString());
            }

            // 逐 parse 行：身份与规模，不含动作本身。
            var perParse = manifest.GetProperty("perParse").EnumerateArray().ToArray();
            Assert.Equal(2, perParse.Length);
            Assert.Equal(Report, perParse[0].GetProperty("reportId").GetString());
            Assert.Equal(Fight, perParse[0].GetProperty("fightId").GetInt32());
            Assert.Equal(row.Actions.Count, perParse[0].GetProperty("actions").GetInt32());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    /// <summary>
    /// `data ingest` 批量路径：身份从**序列文件**取（每份 parse 的诗人各不相同），
    /// 因此缓存 meta 写错人也能归一对——这正是不该按"缓存自报"走的原因。
    /// </summary>
    [Fact]
    public void BatchIngestTakesTheBardIdentityFromTheExistingSequenceFile()
    {
        var root = NewTempDirectory();
        try
        {
            WriteFacts(root);
            WriteCache(root, "v2", [Cast(1_000, Bard, Boss, HeavyShot, "爆发射击")], metaBardActorId: 9);

            // 先造一份"已经归一好"的序列文件，声明这一场的诗人是 21。
            var table = FactsActionTable.Load(Path.Combine(root, "facts.json"));
            var good = ReferenceSequenceNormalizer.Normalize(
                Path.Combine(root, "v2", Report, "f" + Fight.ToString()), table, Bard);
            var setDirectory = Path.Combine(root, "reference");
            Directory.CreateDirectory(setDirectory);
            ReferenceSequenceWriter.Write(
                Path.Combine(setDirectory, "reference-sequences.jsonl"),
                [good with { Rank = 1 }]);

            var outPath = Path.Combine(root, "out.jsonl");
            var exitCode = IngestCommand.Run([
                "--corpus=" + root,
                "--set=reference",
                "--facts=" + Path.Combine(root, "facts.json"),
                "--out=" + outPath,
            ]);

            Assert.Equal(0, exitCode);
            var rows = ReferenceSequenceReader.Read(outPath);
            var only = Assert.Single(rows);
            Assert.Equal(Bard, only.BardActorId);
            Assert.Equal(good.Actions.Count, only.Actions.Count);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    // ---- 夹具 ----------------------------------------------------------------

    /// <summary>
    /// 一份最小的 facts.json：只放本组测试用到的四个动作。
    /// 真实文件有 40 条（17 gcd / 23 ogcd），这里刻意小——钉的是"查表"这件事，不是表有多大。
    /// </summary>
    private static void WriteFacts(string root)
    {
        var actions = new object[]
        {
            new { id = CausticBite, kind = "gcd", key = "caustic-bite" },
            new { id = HeavyShot, kind = "gcd", key = "heavy-shot" },
            new { id = RagingStrikes, kind = "ogcd", key = "raging-strikes" },
            new { id = 1_200, kind = "ogcd", key = "test-ogcd" },
        };
        File.WriteAllText(
            Path.Combine(root, "facts.json"),
            JsonSerializer.Serialize(new
            {
                schema = "brd-facts-v1",
                version = 1,
                gameVersion = "7.5",
                factsHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                actions,
                statuses = Array.Empty<object>(),
                gauge = new { },
                evidence = Array.Empty<object>(),
            }));
    }

    /// <summary>
    /// 铺一份 v2 缓存。<paramref name="metaBardActorId"/> 用来模拟"下载那次挑的人不是榜上那位"。
    /// </summary>
    private static void WriteCache(
        string root,
        string folder,
        string[] events,
        int? metaBardActorId = null)
    {
        var directory = Path.Combine(root, folder, Report, "f" + Fight.ToString());
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "meta.json"),
            JsonSerializer.Serialize(new
            {
                reportCode = Report,
                fightId = Fight,
                realm = "cn",
                fightName = "probe",
                startTime = 0L,
                endTime = 600_000L,
                durationMs = 600_000L,
                bardActorId = metaBardActorId ?? Bard,
            }));
        File.WriteAllText(
            Path.Combine(directory, "actors.json"),
            JsonSerializer.Serialize(new object[]
            {
                new { gameID = 1_000_000 + Bard, id = Bard, name = "Probe Bard", subType = "Bard" },
                new { gameID = 1_000_000 + OtherBard, id = OtherBard, name = "Other Bard", subType = "Bard" },
                new { gameID = 1_000_000 + Boss, id = Boss, name = "Probe Boss", subType = "Boss" },
                new { gameID = 1_000_000 + SecondBoss, id = SecondBoss, name = "Probe Boss 2", subType = "Boss" },
                new { gameID = -1, id = -1, name = "Environment", subType = "NPC" },
            }));
        File.WriteAllLines(Path.Combine(directory, "events.jsonl"), events);
    }

    private static string Cast(long timestamp, int source, long target, uint ability, string name) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type = "cast",
            sourceID = source,
            targetID = target,
            ability = new { guid = ability, name },
        });

    private static string Death(long timestamp, int actor) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type = "death",
            sourceID = actor,
            targetID = actor,
            ability = new { guid = 0, name = "death" },
        });

    private static string NewTempDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "AEAssist4.ReferencePipeline", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
