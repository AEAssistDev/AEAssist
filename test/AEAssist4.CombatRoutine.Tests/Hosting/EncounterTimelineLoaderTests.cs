using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// EncounterTimelineLoader相关测试。
//
// 时间轴数据归主工程（插件配置目录下的 Timelines/），不再放在 ACR 包里。挑选顺序是
// 场景 → 按顶层 acrId 过滤 → 仍有多份时由用户临时选。这几条测试盯的就是"按场景与 acrId 找到候选"。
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

    // 文件名不再参与识别——候选是扫目录 + 按 acrId 过滤找出来的。这条同时钉住"没找到就静默"这个
    // 老问题的反面：以前文件名必须逐字等于 rotation id，拼错只得到 NotFound、不报错也不告警，
    // demo 的 timeline 就因此从没被加载过。现在名字随便起，acrId 对上就能用。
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

    // `action` 条件引用的也是 catalog 键，以前不在白名单里：写错不报错，运行期查不到就当条件为假，
    // 表现为"这条 trigger 静默永不触发"。这条盯住它现在会在加载期被拒。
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
    // 这条以前完全没有——变量写得进去但任何一个条件都读不出来。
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

    // 量谱条件从 `bardGauge` 扩展成 `jobGauge` + 不透明字段名：宿主不再认识具体职业的字段，
    // 字段名由职业包解释（`IJobClient.TryReadTimelineField`）。旧的 `bardGauge` 作为冻结的兼容面保留。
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

        // `jobGauge` 是通用形状（字段名不透明）；`bardGauge` 保留成独立的冻结类型，求值时映射到同一路径，
        // 这样已发出去的轴文件不必改写，而解析结果仍然能一眼看出"这是旧写法"。
        if (kind == "jobGauge")
            Assert.Equal("SoulVoice", Assert.IsType<TimelineJobGaugeCondition>(wait.Condition).Field);
        else
            Assert.Equal(TimelineBardGaugeFact.SoulVoice, Assert.IsType<TimelineBardGaugeCondition>(wait.Condition).Fact);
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
        var result = LoadJson("""{"schemaVersion":3,"variables":[],"root":{"kind":"action","actions":[{"kind":"plan","name":"start.opener.3g100"}]}}""");

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
        Assert.Contains("acrId", result.Diagnostic);
    }

    // v2 起顶层是统一文档；schema 1 的扁平 trigger 表不再被接受——不做兼容层。
    [Fact]
    public void RejectsLegacyFlatTriggerTable()
    {
        var result = LoadJson("""{"schemaVersion":1,"acrId":"bard","timelineSessionId":1,"triggers":[],"variables":[]}""");

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
        Assert.Contains("schemaVersion", result.Diagnostic);
    }

    [Fact]
    public void RejectsUnknownNodeKind()
    {
        var result = LoadJson("""{"schemaVersion":3,"acrId":"bard","variables":[],"root":{"kind":"branch","children":[]}}""");

        Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
        Assert.Contains("Unknown node kind", result.Diagnostic);
    }

    // JSON 语法合法但字段写错（枚举拼错、字段缺失、类型不对）时，解析器抛的不是 FormatException，
    // 而是 ArgumentException / KeyNotFoundException / InvalidOperationException。这些必须在加载层
    // 被收成 InvalidJson，否则会从 RunFrame 一路炸到框架线程——"文件写坏"不该拖垮职业循环。
    [Theory]
    [InlineData("{\"schemaVersion\":3,\"acrId\":\"bard\",\"root\":{\"kind\":\"parallel\",\"mode\":\"Bogus\",\"children\":[{\"kind\":\"action\",\"actions\":[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]}]}}")]
    [InlineData("{\"schemaVersion\":3,\"acrId\":\"bard\",\"root\":{\"kind\":\"loop\",\"children\":[{\"kind\":\"action\",\"actions\":[{\"kind\":\"hotkey\",\"hotkeyKey\":\"hotkey.opener\"}]}]}}")]
    [InlineData("{\"schemaVersion\":3,\"acrId\":\"bard\",\"root\":{\"kind\":\"delay\",\"durationMs\":\"soon\"}}")]
    [InlineData("{\"schemaVersion\":3,\"acrId\":\"bard\",\"root\":{\"kind\":\"wait\",\"condition\":{\"kind\":\"encounter\",\"fact\":\"Nope\",\"op\":\"Equal\",\"value\":1}}}")]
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
            Write(dir.Path, "default", "bard.json", "{\"schemaVersion\":\"2\",\"acrId\":\"bard\"}");
            Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1, "bard"));
        }
        finally { dir.Dispose(); }
    }

    [Fact]
    public void AcceptsScheduleOnlyDocument()
    {
        var result = LoadJson("""{"schemaVersion":3,"acrId":"bard","schedule":{"lengthMs":1000,"segments":[]}}""");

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
            var hash = BardResponseHash.Of(new TimelineSchedule(1_000, [], [], [], []));
            var response =
                $$"""{"schemaVersion":1,"fightId":"synthetic","scheduleHash":"{{hash}}","lengthMs":1000,"burstWindows":[{"startMs":100,"endMs":900}]}""";
            Write(dir.Path, "default", "bard.json", """{"schemaVersion":3,"acrId":"bard","schedule":{"lengthMs":1000,"segments":[]}}""");
            Write(dir.Path, Path.Combine("default", "responses"), "bard.json", response);

            var result = LoadFrom(dir.Path, Path.Combine(dir.Path, "Timelines", "default", "bard.json"));

            Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
            var schedule = Assert.IsType<TimelineSchedule>(result.Publication?.Schedule);
            Assert.Single(schedule.BurstWindows);
            Assert.Equal(100, schedule.BurstWindows[0].StartMs);
            Assert.Equal("synthetic", schedule.Response?.FightId);
            Assert.Equal(hash, schedule.Response?.ScheduleHash);
        }
        finally { dir.Dispose(); }
    }

    [Fact]
    public void RejectsAResponseAxisSolvedForAnotherSchedule()
    {
        var dir = new TemporaryDirectory();
        try
        {
            Write(dir.Path, "default", "bard.json", """{"schemaVersion":3,"acrId":"bard","schedule":{"lengthMs":1000,"segments":[]}}""");
            Write(dir.Path, Path.Combine("default", "responses"), "bard.json",
                """{"schemaVersion":1,"fightId":"synthetic","scheduleHash":"0000000000000000","lengthMs":1000,"burstWindows":[]}""");

            var result = LoadFrom(dir.Path, Path.Combine(dir.Path, "Timelines", "default", "bard.json"));

            Assert.Equal(EncounterTimelineLoadOutcome.InvalidJson, result.Outcome);
            Assert.Contains("was solved for schedule", result.Diagnostic);
        }
        finally { dir.Dispose(); }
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
        return "{\"schemaVersion\":3,\"acrId\":\"" + acrId + "\",\"variables\":" + variables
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

}
