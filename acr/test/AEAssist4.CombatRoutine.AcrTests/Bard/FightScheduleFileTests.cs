using System.Text.Json.Nodes;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// boss 轴文件（`test/AEAssist4.Simulation/Schedules/*.json`）的契约测试：解析矩阵、注册表语义、
/// shipped 目录一致性。与机制 profile 同一套立场——坏文件当场抛，不返回半份；
/// 格式契约见 `docs/contracts/fight-schedule.md`。
/// </summary>
public class FightScheduleFileTests
{
    // 一份最小合法文件：两段窗口（含组合 window token），证据一条，unresolved 空。
    // schema 3 起副本轴不带 `burstWindows`——爆发时段住在应对轴里（见下方的贴回测试）。
    private const string MinimalJson = """
        {
          "id": "test-boss",
          "schemaVersion": 3,
          "schedule": {
            "lengthMs": 300000,
            "segments": [
              { "startMs": 60000, "endMs": 66000, "window": "untargetable" },
              { "startMs": 180000, "endMs": 186000, "window": "action-locked+invulnerable" }
            ],
            "dotBlacklist": [],
            "targets": []
          },
          "evidence": [
            { "kind": "fflogs", "reference": "artifacts/x.json", "claim": "window observed in 20/20 parses" }
          ],
          "unresolved": []
        }
        """;

    [Fact]
    public void TheParserBuildsTheScheduleFromAValidFile()
    {
        var file = FightScheduleFile.Parse(MinimalJson);

        Assert.Equal("test-boss", file.Id);
        Assert.Null(file.Title);
        Assert.Null(file.Encounter);
        Assert.Equal(300_000, file.LengthMs);
        Assert.Equal(300_000, file.Schedule.LengthMs);

        Assert.Equal(2, file.Schedule.Segments.Count);
        Assert.Equal(FightWindow.Untargetable, file.Schedule.Segments[0].Window);
        // 组合 token：`+` 连接 → 标志按位或。
        Assert.Equal(FightWindow.ActionLocked | FightWindow.Invulnerable, file.Schedule.Segments[1].Window);

        var evidence = Assert.Single(file.Evidence);
        Assert.Equal("fflogs", evidence.Kind);
        Assert.Empty(file.Unresolved);
    }

    [Fact]
    public void TheParserReadsPlayerDeadTargetsBlacklistAndTheResponseAxisWindows()
    {
        const string json = """
            {
              "id": "target-test",
              "schemaVersion": 3,
              "schedule": {
                "lengthMs": 300000,
                "segments": [ { "startMs": 1000, "endMs": 2000, "window": "player-dead" } ],
                "dotBlacklist": [ { "dataId": 123, "name": "immune add" } ],
                "targets": [
                  { "id": "boss", "dataId": 1, "role": "focus", "spawnMs": 0, "despawnMs": 300000,
                    "targetable": [[0, 300000]] },
                  { "id": "add", "dataId": 2, "role": "focus", "spawnMs": 10000, "despawnMs": 20000,
                    "targetable": [[10000, 20000]] }
                ]
              },
              "evidence": [ { "kind": "fflogs", "reference": "v2", "claim": "target data" } ],
              "unresolved": []
            }
            """;

        // 副本轴先读一遍：它只有事实，没有爆发时段。
        var factOnly = FightScheduleFile.Parse(json);
        Assert.Empty(factOnly.Schedule.Timeline.BurstWindows);

        // 应对轴按这份轴的指纹认领它，然后由加载方贴回快照。
        var responseJson = ResponseJson("target-test", BardResponseHash.Of(factOnly.Schedule.Timeline), 0, 20000);
        var file = FightScheduleFile.Parse(json, "<inline>", responseJson, "<response>");
        var timeline = file.Schedule.Timeline;
        Assert.Equal(TimelineWindowFlags.PlayerDead, timeline.Segments[0].Window);
        Assert.Equal(123u, Assert.Single(timeline.DotBlacklist).DataId);
        Assert.Equal(2, timeline.Targets.Count);
        Assert.Equal(TimelineTargetRole.Focus, timeline.Targets[1].Role);
        Assert.Equal(20_000, timeline.Targets[1].DespawnMs);
        Assert.Equal(TimelineBurstMode.Allowed, Assert.Single(timeline.BurstWindows).Mode);

        // 换了轴就必须重解：指纹对不上整份拒，不按错的窗开爆发。
        var stale = ResponseJson("target-test", "0000000000000000", 0, 20000);
        var mismatch = Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(json, "<inline>", stale, "<response>"));
        Assert.Contains("re-run `solve response`", mismatch.ToString(), StringComparison.OrdinalIgnoreCase);

        // 3 个 focus 同时存活：解析拒绝。
        var tooManyFocus = JsonNode.Parse(json)!.AsObject();
        tooManyFocus["schedule"]!["targets"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "add2", ["dataId"] = 3, ["role"] = "focus",
            ["spawnMs"] = 11000, ["despawnMs"] = 20000,
            ["targetable"] = new JsonArray(new JsonArray(11000, 20000)),
        });
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(tooManyFocus.ToJsonString()));

        // targetable 不得伸到存活期之外。
        var outside = JsonNode.Parse(json)!.AsObject();
        outside["schedule"]!["targets"]!.AsArray()[1]!["targetable"] = new JsonArray(new JsonArray(9_000, 20_000));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(outside.ToJsonString()));
    }

    [Fact]
    public void TheParserRejectsBrokenFiles()
    {
        // 根形状与 JSON 本身
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse("{"));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse("[1]"));

        // 未知字段：顶层/evidence/unresolved 都拒，拼写错误不能静默忽略。
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["typo"] = 1)));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json =>
            json["evidence"]!.AsArray()[0]!.AsObject()["claimm"] = "typo")));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json =>
            json["unresolved"] = new JsonArray(new JsonObject
            {
                ["id"] = "x", ["question"] = "q", ["currentDefault"] = "d", ["probe"] = "p", ["typo"] = 1,
            }))));

        // id：必填、kebab-case（大小写、下划线、首尾/双连字符都拒）
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json.Remove("id"))));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["id"] = "Test-Boss")));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["id"] = "test_boss")));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["id"] = "-test")));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["id"] = "test--boss")));

        // schemaVersion 必须逐字相等（2 是带 burstWindows 的旧版本，4 还没定义）
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["schemaVersion"] = 1)));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["schemaVersion"] = 2)));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["schemaVersion"] = 4)));

        // 副本轴不再接受 burstWindows：它是角色行为，得搬去应对轴。
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json =>
            json["schedule"]!["burstWindows"] = new JsonArray(new JsonObject
            {
                ["startMs"] = 0, ["endMs"] = 20000, ["mode"] = "allowed",
            }))));

        // schedule 必填；lengthMs 必填、>0、且盖住最后一段（后者由 FightSchedule 构造器复核）
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json.Remove("schedule"))));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(
            Mutated(json => json["schedule"]!.AsObject().Remove("lengthMs"))));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(
            Mutated(json => json["schedule"]!["lengthMs"] = 0)));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(
            Mutated(json => json["schedule"]!["lengthMs"] = 100_000)));

        // segments：可空数组、窗口 token 受限、段不许倒挂
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => Segment(json, 0)["window"] = "sleeping")));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => Segment(json, 0)["window"] = "none")));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => Segment(json, 0)["window"] = "")));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => Segment(json, 0)["endMs"] = 60_000)));

        // 目标表：黑名单 dataId 必须非零、target 角色受限
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json =>
            json["schedule"]!["dotBlacklist"] = new JsonArray(new JsonObject { ["dataId"] = 0 }))));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json =>
            json["schedule"]!["targets"] = new JsonArray(new JsonObject
            {
                ["id"] = "add", ["dataId"] = 123, ["role"] = "main", ["spawnMs"] = 0, ["targetable"] = new JsonArray(),
            }))));

        // evidence：必填、至少一条、kind 受限
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json.Remove("evidence"))));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["evidence"] = new JsonArray())));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(
            Mutated(json => json["evidence"] = new JsonArray(EvidenceNode("rumor", "x", "y")))));

        // unresolved：必填（可空）、id 不许重复
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json.Remove("unresolved"))));
        Assert.Throws<InvalidDataException>(() => FightScheduleFile.Parse(Mutated(json => json["unresolved"] = new JsonArray(
            UnresolvedNode("a"), UnresolvedNode("a")))));
    }

    [Fact]
    public void TheRegistryIsIdempotentAndRejectsConflicts()
    {
        var root = Path.Combine(Path.GetTempPath(), "fight-schedule-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "test-boss-a.json"), MinimalJson.Replace("\"test-boss\"", "\"test-boss-a\""));

            // 幂等：同目录两次、同内容不同目录都 no-op；Resolve 大小写不敏感且返回同一实例。
            FightSchedules.LoadDirectory(root);
            var first = FightSchedules.Resolve("test-boss-a");
            FightSchedules.LoadDirectory(root);
            Assert.Same(first, FightSchedules.Resolve("test-boss-a"));
            Assert.Same(first, FightSchedules.Resolve("TEST-BOSS-A"));
            Assert.Contains("test-boss-a", FightSchedules.LoadedIds);

            // 同 id 不同内容：当场抛（两个 checkout 的轴串进同一进程 = 读数没有意义）。
            var conflict = Path.Combine(root, "conflict");
            Directory.CreateDirectory(conflict);
            File.WriteAllText(Path.Combine(conflict, "test-boss-a.json"), MinimalJson.Replace("\"test-boss\"", "\"test-boss-a\"").Replace("300000", "310000"));
            var exception = Assert.Throws<ArgumentException>(() => FightSchedules.LoadDirectory(conflict));
            Assert.Contains("test-boss-a", exception.Message);

            // id 撞内置预设名：当场抛（`demo` 是演示场的名字，不许被数据文件顶掉）。
            var builtin = Path.Combine(root, "builtin");
            Directory.CreateDirectory(builtin);
            File.WriteAllText(Path.Combine(builtin, "demo.json"), MinimalJson.Replace("\"test-boss\"", "\"demo\""));
            Assert.Throws<ArgumentException>(() => FightSchedules.LoadDirectory(builtin));

            // 目录必须存在：缺了说明 checkout 坏了，不静默当空目录。
            Assert.Throws<DirectoryNotFoundException>(() => FightSchedules.LoadDirectory(Path.Combine(root, "missing")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TheShippedSchedulesDirectoryConforms()
    {
        var directory = TrainingWorld.SchedulesDirectory;
        var paths = Directory.GetFiles(directory, "*.json");
        Assert.NotEmpty(paths);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths.OrderBy(path => path, StringComparer.Ordinal))
        {
            var file = FightScheduleFile.Load(path);

            // 文件名即 id：目录里"看到的"与"解析到的"必须是同一份轴。
            Assert.Equal(Path.GetFileNameWithoutExtension(path), file.Id);
            Assert.True(ids.Add(file.Id), $"duplicate schedule id '{file.Id}' in {directory}");
            Assert.NotEmpty(file.Evidence);
            Assert.True(file.Schedule.LengthMs > 0);
            // 世界吃得下这份轴（SetSchedule 会按世界规则归一，但不该抛）。
            new SimulatedCombatWorld().SetSchedule(file.Schedule);
        }

        // 第一份 shipped 轴的标定数值：改它 = 改证据面（另见 SimulatedCombatWorldTests 的世界侧钉住）。
        var lindwurm = FightScheduleFile.Load(Path.Combine(directory, "lindwurm.json"));
        Assert.Equal(104, lindwurm.Encounter);
        Assert.Equal(1327, lindwurm.Zone);
        Assert.Equal("7.5", lindwurm.Patch);
        Assert.Equal(390_000, lindwurm.LengthMs);
        var segment = Assert.Single(lindwurm.Schedule.Segments);
        Assert.Equal(209_900, segment.StartMs);
        Assert.Equal(221_500, segment.EndMs);
        Assert.Equal(FightWindow.Untargetable, segment.Window);
        Assert.Contains(lindwurm.Unresolved, entry => entry.Id == "invulnerable-vs-untargetable");
    }

    private static string Mutated(Action<JsonObject> mutate)
    {
        var json = JsonNode.Parse(MinimalJson)!.AsObject();
        mutate(json);
        return json.ToJsonString();
    }

    private static JsonObject Segment(JsonObject json, int index) =>
        json["schedule"]!["segments"]!.AsArray()[index]!.AsObject();

    private static JsonObject EvidenceNode(string kind, string reference, string claim) => new()
    {
        ["kind"] = kind,
        ["reference"] = reference,
        ["claim"] = claim,
    };

    private static JsonObject UnresolvedNode(string id) => new()
    {
        ["id"] = id,
        ["question"] = "q",
        ["currentDefault"] = "d",
        ["probe"] = "p",
    };

    /// <summary>一份最小应对轴：只声明一段爆发时段与出厂排班，指纹由调用方给。</summary>
    private static string ResponseJson(string fightId, string scheduleHash, long startMs, long endMs) => $$"""
        {
          "schemaVersion": 1,
          "fightId": "{{fightId}}",
          "scheduleHash": "{{scheduleHash}}",
          "lengthMs": 300000,
          "burstWindows": [ { "startMs": {{startMs}}, "endMs": {{endMs}} } ],
          "songAxis": [],
          "burstHead": [],
          "apexHold": { "ragingRemainingAtLeastMs": 8000, "ragingCooldownBelowMs": 12000 },
          "burstHeadHold": [],
          "dotPhaseBlacklist": [],
          "parameters": { "songCutWeaveLeadMs": 800, "burstStepSkipGraceMs": 5000 },
          "solver": {
            "name": "test", "generatedOn": "2026-11-20", "budget": 0,
            "fitSet": "test", "selectSet": "test", "verifySet": "test"
          }
        }
        """;
}
