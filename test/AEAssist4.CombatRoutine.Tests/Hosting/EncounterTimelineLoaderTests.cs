using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴文件挑选测试：按场景目录与顶层 acrId 过滤候选，文件名不参与识别。
public sealed class EncounterTimelineLoaderTests
{
    [Fact]
    public void FindsTerritorySpecificCandidate()
    {
        using var dir = new TemporaryDirectory();
        Write(dir.Path, "1122", "bard.json", ValidJson("bard"));

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1122, "bard");

        var candidate = Assert.Single(candidates);
        Assert.Equal("bard", candidate.Name);
        Assert.Contains("1122", candidate.FilePath);
    }

    [Fact]
    public void FallsBackToDefaultWhenTerritoryFolderMissing()
    {
        using var dir = new TemporaryDirectory();
        Write(dir.Path, "default", "bard.json", ValidJson("bard"));

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 9999, "bard");

        var candidate = Assert.Single(candidates);
        Assert.Contains("default", candidate.FilePath);
    }

    // 文件名不参与识别——候选是扫目录 + 按 acrId 过滤找出来的。名字随便起，acrId 对上就能用；
    // 这也堵死了"没找到就静默"：结果必须报出来，而不是当作没有这份时间轴。
    [Fact]
    public void CandidateNameIsIrrelevantAsLongAsAcrIdMatches()
    {
        using var dir = new TemporaryDirectory();
        Write(dir.Path, "default", "anything-at-all.json", ValidJson("bard"));

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1122, "bard");

        Assert.Single(candidates);
    }

    [Fact]
    public void IgnoresTimelinesDeclaringAnotherAcr()
    {
        using var dir = new TemporaryDirectory();
        Write(dir.Path, "default", "other.json", ValidJson("some.other.acr"));

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1122, "bard");

        Assert.Empty(candidates);
    }

    [Fact]
    public void ReturnsEveryCandidateForTheSameScenarioAndAcr()
    {
        // 同一个场景、同一个 ACR 可以有多份（比如两套打法），挑哪一份由用户定。
        using var dir = new TemporaryDirectory();
        Write(dir.Path, "default", "b.json", ValidJson("bard"));
        Write(dir.Path, "default", "a.json", ValidJson("bard"));

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1122, "bard");

        Assert.Equal(["a", "b"], candidates.Select(candidate => candidate.Name));
    }

    [Fact]
    public void ReturnsNoCandidateWhenNothingExists()
    {
        using var dir = new TemporaryDirectory();
        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 9999, "bard"));
    }

    [Fact]
    public void LoadsACandidateFileAndParsesIt()
    {
        using var dir = new TemporaryDirectory();
        Write(dir.Path, "default", "bard.json", ValidJson("bard"));
        var candidate = Assert.Single(new EncounterTimelineLoader().FindCandidates(dir.Path, 1122, "bard"));

        var result = LoadFrom(dir.Path, candidate.FilePath);

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
        Assert.NotNull(result.Publication);
        Assert.IsType<TimelineSequenceNode>(result.Publication!.Root);
    }

    [Fact]
    public void RejectsInvalidJson()
    {
        using var dir = new TemporaryDirectory();
        Write(dir.Path, "default", "bard.json", "{ invalid json }");

        // 读不出顶层身份的文件连候选都进不去（列候选时只留一条按路径去重的 Warning），
        // 所以这里直接从路径加载，验证真去加载它时它会给出具体诊断。
        var result = LoadFrom(dir.Path, Path.Combine(dir.Path, "Timelines", "default", "bard.json"));

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
    }

    [Fact]
    public void RejectsTimelineWithUndeclaredMutation()
    {
        var json = TriggerJson("[{\"kind\":\"setting\",\"mutationKey\":\"undeclared.mutation\"}]");
        var result = LoadJson(json);

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidReference, result.Outcome);
        Assert.Contains("undeclared mutation", result.Diagnostic);
    }

    [Fact]
    public void RejectsTimelineWithUndeclaredHotkey()
    {
        var json = TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.unknown\"}]");
        var result = LoadJson(json);

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidReference, result.Outcome);
        Assert.Contains("undeclared hotkey", result.Diagnostic);
    }

    [Fact]
    public void RejectsTimelineThatNamesAPlan()
    {
        // 外部数据不得命名 plan：这个 action 形式已经不存在，加载期就以"未知 action 类型"被拒，
        // 而不是等到运行期静默不触发。外部想影响 plan 激活只能写偏好（setting）。
        var json = TriggerJson("[{\"kind\":\"plan\",\"name\":\"start.opener.3g100\"}]");
        var result = LoadJson(json);

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
        Assert.Contains("plan", result.Diagnostic);
    }

    // `action` 条件引用的也是 catalog 键，不在白名单里就写错不报错、运行期查不到当条件为假，
    // 表现为"这条 trigger 静默永不触发"。这条盯住它在加载期就被拒。
    [Fact]
    public void RejectsTimelineWithUndeclaredActionCondition()
    {
        var json = TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", "{\"kind\":\"action\",\"actionKey\":\"no-such-action\",\"fact\":\"Available\",\"op\":\"Equal\",\"value\":1}");
        var result = LoadJson(json);

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidReference, result.Outcome);
        Assert.Contains("undeclared action", result.Diagnostic);
    }

    [Fact]
    public void AcceptsDeclaredActionCondition()
    {
        var json = TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", "{\"kind\":\"action\",\"actionKey\":\"heavy-shot\",\"fact\":\"Available\",\"op\":\"Equal\",\"value\":1}");

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, LoadJson(json).Outcome);
    }

    [Fact]
    public void AcceptsValidTimelineWithAllActionTypes()
    {
        var json = TriggerJson("[{\"kind\":\"setting\",\"mutationKey\":\"burst.on\"},{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"},{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]");
        var result = LoadJson(json);

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
        var sequence = Assert.IsType<TimelineSequenceNode>(result.Publication!.Root);
        Assert.Equal(3, Assert.IsType<TimelineActionNode>(Assert.Single(sequence.Children)).Actions.Length);
    }

    // 变量条件读的是本场 run 的变量，名字必须在同一份文件的 variables 里声明过；
    // 缺了这一条，变量写得进去但任何一个条件都读不出来。
    [Fact]
    public void RejectsConditionReadingUndeclaredVariable()
    {
        var condition = "{\"kind\":\"variable\",\"name\":\"missing\",\"op\":\"Equal\",\"value\":true}";
        var result = LoadJson(TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", condition));

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidReference, result.Outcome);
        Assert.Contains("undeclared timeline variable", result.Diagnostic);
    }

    [Fact]
    public void AcceptsConditionReadingDeclaredVariable()
    {
        var condition = "{\"kind\":\"variable\",\"name\":\"ready\",\"op\":\"Equal\",\"value\":true,\"valueKind\":\"Bool\"}";
        var variables = "[{\"name\":\"ready\",\"kind\":\"Bool\",\"default\":false}]";
        var result = LoadJson(TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", condition, variables: variables));

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
    }

    // ACR 事实同理：名字必须命中 rotation 用 Rotation.Facts 声明的名单。
    [Fact]
    public void RejectsConditionReadingUndeclaredFact()
    {
        var condition = "{\"kind\":\"fact\",\"name\":\"no.such.fact\",\"op\":\"Equal\",\"value\":true}";
        var result = LoadJson(TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", condition));

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidReference, result.Outcome);
        Assert.Contains("undeclared rotation fact", result.Diagnostic);
    }

    [Fact]
    public void AcceptsConditionReadingDeclaredFact()
    {
        var condition = "{\"kind\":\"fact\",\"name\":\"burst.ready\",\"op\":\"Equal\",\"value\":true,\"valueKind\":\"Bool\"}";
        var result = LoadJson(TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", condition));

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
    }

    // 量谱条件扩展为 `jobGauge` + 不透明字段名（由职业定义 `IJobClient.TryReadTimelineField` 解释）；`bardGauge` 作为兼容字段保留。
    [Theory]
    [InlineData("jobGauge")]
    [InlineData("bardGauge")]
    public void AcceptsGaugeConditionsByKind(string kind)
    {
        var condition = "{\"kind\":\"" + kind + "\",\"fact\":\"SoulVoice\",\"op\":\"GreaterOrEqual\",\"value\":50}";

        var result = LoadJson(TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", condition));

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
        var sequence = Assert.IsType<TimelineSequenceNode>(result.Publication!.Root);
        var wait = Assert.IsType<TimelineWaitNode>(sequence.Children[0]);

        // `jobGauge` 与兼容字段 `bardGauge` 均统一映射为 `TimelineJobGaugeCondition`，求值交由职业定义处理。
        Assert.Equal("SoulVoice", Assert.IsType<TimelineJobGaugeCondition>(wait.Condition).Field);
    }

    [Fact]
    public void RejectsGaugeConditionWithoutComparisonOperator()
    {
        var condition = "{\"kind\":\"jobGauge\",\"fact\":\"SoulVoice\",\"value\":50}";

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, LoadJson(TriggerJson("[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", condition)).Outcome);
    }

    [Fact]
    public void RejectsTimelineWithoutAcrId()
    {
        var result = LoadJson("""{"schemaVersion":4,"variables":[],"root":{"kind":"action","actions":[{"kind":"plan","name":"start.opener.3g100"}]}}""");

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
        Assert.Contains("acrId", result.Diagnostic);
    }

    // schema 3 及更早版本直接拒——不做兼容层。
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RejectsLegacySchemaVersions(int version)
    {
        var result = LoadJson($$$"""{"schemaVersion":{{{version}}},"acrId":"bard","root":{"kind":"delay","durationMs":100}}""");

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
        Assert.Contains("schemaVersion", result.Diagnostic);
    }

    [Fact]
    public void RejectsUnknownNodeKind()
    {
        var result = LoadJson("""{"schemaVersion":4,"acrId":"bard","variables":[],"root":{"kind":"branch","children":[]}}""");

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
        Assert.Contains("Unknown node kind", result.Diagnostic);
    }

    // JSON 语法合法但字段校验失败时（如 ArgumentException / KeyNotFoundException），加载层需统一收口为 InvalidJson。
    [Theory]
    [InlineData("{\"schemaVersion\":4,\"acrId\":\"bard\",\"root\":{\"kind\":\"parallel\",\"mode\":\"Bogus\",\"children\":[{\"kind\":\"action\",\"actions\":[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]}]}}")]
    [InlineData("{\"schemaVersion\":4,\"acrId\":\"bard\",\"root\":{\"kind\":\"loop\",\"children\":[{\"kind\":\"action\",\"actions\":[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]}]}}")]
    [InlineData("{\"schemaVersion\":4,\"acrId\":\"bard\",\"root\":{\"kind\":\"delay\",\"durationMs\":\"soon\"}}")]
    [InlineData("{\"schemaVersion\":4,\"acrId\":\"bard\",\"root\":{\"kind\":\"wait\",\"condition\":{\"kind\":\"encounter\",\"fact\":\"Nope\",\"op\":\"Equal\",\"value\":1}}}")]
    public void RejectsStructurallyMalformedFieldsAsInvalidJson(string json)
    {
        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, LoadJson(json).Outcome);
    }

    // 候选扫描读身份字段时同理：schemaVersion 写成字符串不该让扫目录整个抛出去。
    [Fact]
    public void QuotedSchemaVersionDoesNotEscapeTheCandidateScan()
    {
        var dir = new TemporaryDirectory();
        try
        {
            Write(dir.Path, "default", "bard.json", "{\"schemaVersion\":\"4\",\"acrId\":\"bard\"}");
            Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1, "bard"));
        }
        finally { dir.Dispose(); }
    }

    [Fact]
    public void AcceptsScheduleOnlyDocument()
    {
        var result = LoadJson("""{"schemaVersion":4,"acrId":"bard","schedule":{"lengthMs":1000,"segments":[]}}""");

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
        Assert.NotNull(result.Publication);
        Assert.NotNull(result.Publication!.Schedule);
    }

    [Fact]
    public void LoadsTheResponseAxisBesideTheSchedule()
    {
        // 应对轴与副本轴同目录：窗口贴回快照，本体也随快照送达（包靠它拿排班）。
        var dir = new TemporaryDirectory();
        try
        {
            var hash = TimelineScheduleHash.Of(new TimelineSchedule(1_000, [], [], [], []));
            var response =
                $$"""{"schemaVersion":1,"fightId":"synthetic","scheduleHash":"{{hash}}","lengthMs":1000,"burstWindows":[{"startMs":100,"endMs":900}]}""";
            Write(dir.Path, "default", "bard.json", """{"schemaVersion":4,"acrId":"bard","schedule":{"lengthMs":1000,"segments":[]}}""");
            Write(dir.Path, Path.Combine("default", "responses"), "bard.json", response);

            var result = LoadFrom(dir.Path, Path.Combine(dir.Path, "Timelines", "default", "bard.json"));

            Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
            var schedule = Assert.IsType<TimelineSchedule>(result.Publication?.Schedule);
            Assert.Single(schedule.BurstWindows);
            Assert.Equal(100, schedule.BurstWindows[0].StartMs);
            Assert.NotNull(schedule.ResponsePayload);
            Assert.Equal(hash, schedule.ResponsePayload.ScheduleHash);
            Assert.Contains("\"fightId\":\"synthetic\"", schedule.ResponsePayload.RawJson, StringComparison.Ordinal);
        }
        finally { dir.Dispose(); }
    }

    [Fact]
    public void RejectsAResponseAxisSolvedForAnotherSchedule()
    {
        var dir = new TemporaryDirectory();
        try
        {
            Write(dir.Path, "default", "bard.json", """{"schemaVersion":4,"acrId":"bard","schedule":{"lengthMs":1000,"segments":[]}}""");
            Write(dir.Path, Path.Combine("default", "responses"), "bard.json",
                """{"schemaVersion":1,"fightId":"synthetic","scheduleHash":"0000000000000000","lengthMs":1000,"burstWindows":[]}""");

            var result = LoadFrom(dir.Path, Path.Combine(dir.Path, "Timelines", "default", "bard.json"));

            Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
            Assert.Contains("was solved for schedule", result.Diagnostic);
        }
        finally { dir.Dispose(); }
    }

    [Fact]
    public void JobPhaseBoundRequiresCompanionEncounterPhaseGraph()
    {
        using var dir = new TemporaryDirectory();
        var encDir = Path.Combine(dir.Path, "Timelines", "encounters", "default");
        Directory.CreateDirectory(encDir);
        var encPath = Path.Combine(encDir, "phase-bound.encounter.json");
        var jobDir = Path.Combine(dir.Path, "Timelines", "jobs", "1228", "bard");
        Directory.CreateDirectory(jobDir);
        var jobPath = Path.Combine(jobDir, "phase-bound.job.json");

        File.WriteAllText(encPath,
            """{"schemaVersion":4,"kind":"encounter","id":"phase-bound","schedule":{"lengthMs":60000,"segments":[]}}""");
        File.WriteAllText(jobPath, PhaseBoundJobJson(encPath, "phase-bound"));

        var rejected = LoadFrom(dir.Path, jobPath);
        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, rejected.Outcome);
        Assert.Contains("phaseBound", rejected.Diagnostic);

        // 配套副本轴补上 phaseGraph 后，同一份职业轴即可加载。
        File.WriteAllText(encPath,
            """{"schemaVersion":4,"kind":"encounter","id":"phase-bound","schedule":{"lengthMs":60000,"segments":[],"phaseGraph":{"initialPhaseId":"p1","phases":[{"id":"p1"}]}}}""");
        File.WriteAllText(jobPath, PhaseBoundJobJson(encPath, "phase-bound"));

        var loaded = LoadFrom(dir.Path, jobPath);
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, loaded.Outcome);

        // 没有配套副本轴的独立职业轴无法判定阶段图：保持 unknown，不因 phaseBound 误拒。
        var standalonePath = Path.Combine(jobDir, "phase-bound-standalone.job.json");
        File.WriteAllText(standalonePath,
            """{"schemaVersion":4,"kind":"job","acrId":"bard","root":{"kind":"scope","timeoutMs":4000,"phaseBound":true,"children":[{"kind":"wait","condition":{"kind":"phase","fact":"PhaseId","op":"Equal","value":"p1"}}]}}""");
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, LoadFrom(dir.Path, standalonePath).Outcome);
    }

    [Fact]
    public void LoadsDualFileEncounterAndJobTimelinesAndRejectsEncounterHashMismatch()
    {
        using var dir = new TemporaryDirectory();
        const string encounterJson = """
            {
              "schemaVersion": 4,
              "kind": "encounter",
              "id": "m2s",
              "schedule": {
                "lengthMs": 120000,
                "phaseGraph": {
                  "initialPhaseId": "p1",
                  "phases": [
                    {
                      "id": "p1",
                      "events": [
                        { "id": "rw-1", "offsetMs": 15000, "kind": "Raidwide", "severity": "High" }
                      ]
                    }
                  ]
                }
              }
            }
            """;

        var encDir = Path.Combine(dir.Path, "Timelines", "encounters", "default");
        Directory.CreateDirectory(encDir);
        var encPath = Path.Combine(encDir, "m2s.encounter.json");
        File.WriteAllText(encPath, encounterJson);

        using var encDoc = System.Text.Json.JsonDocument.Parse(encounterJson);
        var encSchedule = TimelineScheduleReader.Read(encDoc.RootElement.GetProperty("schedule"), encPath);
        var validHash = TimelineScheduleHash.Of(encSchedule);

        var jobDir = Path.Combine(dir.Path, "Timelines", "jobs", "1228", "bard");
        Directory.CreateDirectory(jobDir);
        var jobPath = Path.Combine(jobDir, "m2s.job.json");
        File.WriteAllText(jobPath, $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{validHash}}",
              "burstPlan": [
                { "startMs": 2000, "endMs": 22000, "mode": "allowed" }
              ],
              "mitigationPlan": [
                { "eventId": "rw-1", "leadMs": 3000, "command": "cmd" }
              ]
            }
            """);

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard");
        var candidate = Assert.Single(candidates);
        Assert.Equal(jobPath, candidate.FilePath);

        var loaded = LoadFrom(dir.Path, candidate.FilePath);
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, loaded.Outcome);
        Assert.NotNull(loaded.Publication?.Schedule);
        Assert.Single(loaded.Publication!.Schedule!.BurstWindows);

        // 篡改 encounterHash 后必须拒绝加载并给出诊断。
        File.WriteAllText(jobPath, """
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "deadbeef00000000",
              "burstPlan": []
            }
            """);
        var mismatched = LoadFrom(dir.Path, jobPath);
        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, mismatched.Outcome);
        Assert.Contains("Encounter hash mismatch", mismatched.Diagnostic);
    }

    private static EncounterTimelineLoadResult LoadJson(string json)
    {
        var dir = new TemporaryDirectory();
        try
        {
            Write(dir.Path, "default", "bard.json", json);
            var candidate = new EncounterTimelineLoader().FindCandidates(dir.Path, 1, "bard").SingleOrDefault();
            // acrId 缺失这类错误会让文件连候选都进不去，所以这里允许直接从路径加载。
            return new EncounterTimelineLoader().Load(candidate?.FilePath ?? Path.Combine(dir.Path, "Timelines", "default", "bard.json"),
                PackageSessionKey.Create("bard"), MutKeys, CmdNames, HkKeys, ActionKeys, FactNames);
        }
        finally { dir.Dispose(); }
    }

    private static EncounterTimelineLoadResult LoadFrom(string root, string filePath) =>
        new EncounterTimelineLoader().Load(filePath, PackageSessionKey.Create("bard"), MutKeys, CmdNames, HkKeys, ActionKeys, FactNames);

    private static string ValidJson(string acrId) => TriggerJson("[{\"kind\":\"setting\",\"mutationKey\":\"burst.on\"},{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]", acrId: acrId);

    // 拼一份 v2 的统一文档：root 是一个序列，可选地先等一个条件，最后跟一个动作节点。
    // 其余字段（变量、节点形状）本文件只在需要时显式传。
    private static string TriggerJson(string actions, string? condition = null, string acrId = "bard", string variables = "[]")
    {
        var wait = condition is null ? string.Empty : "{\"kind\":\"wait\",\"condition\":" + condition + "},";
        return "{\"schemaVersion\":4,\"acrId\":\"" + acrId + "\",\"variables\":" + variables
            + ",\"root\":{\"kind\":\"sequence\",\"children\":[" + wait
            + "{\"kind\":\"action\",\"actions\":" + actions + "}]}}";
    }

    private static readonly IReadOnlySet<string> MutKeys = new HashSet<string>(["burst.on", "songs.on"], StringComparer.Ordinal);
    private static readonly IReadOnlySet<string> CmdNames = new HashSet<string>(["cmd"], StringComparer.Ordinal);
    private static readonly IReadOnlySet<string> HkKeys = new HashSet<string>(["hotkey.opener"], StringComparer.Ordinal);
    private static readonly IReadOnlySet<string> ActionKeys = new HashSet<string>(["heavy-shot"], StringComparer.Ordinal);
    private static readonly IReadOnlySet<string> FactNames = new HashSet<string>(["burst.ready"], StringComparer.Ordinal);

    private static void Write(string root, string scenario, string file, string content)
    {
        Directory.CreateDirectory(Path.Combine(root, "Timelines", scenario));
        File.WriteAllText(Path.Combine(root, "Timelines", scenario, file), content);
    }

    // 只要 scope 带 phaseBound，它的可满足性就取决于配套副本轴是否真有阶段图。
    private static string PhaseBoundJobJson(string encounterPath, string encounterId)
    {
        using var encDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(encounterPath));
        var hash = TimelineScheduleHash.Of(
            TimelineScheduleReader.Read(encDoc.RootElement.GetProperty("schedule"), encounterPath));
        return $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "{{encounterId}}",
              "encounterHash": "{{hash}}",
              "root": { "kind": "scope", "timeoutMs": 4000, "phaseBound": true,
                "children": [ { "kind": "wait", "condition": { "kind": "phase", "fact": "PhaseId", "op": "Equal", "value": "p1" } } ] }
            }
            """;
    }

}
