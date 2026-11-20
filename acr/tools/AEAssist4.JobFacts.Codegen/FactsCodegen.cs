using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AEAssist4.JobFacts.Codegen;

/// <summary>把 `facts.json` 生成 `Facts.g.cs`；只认 JSON，不引用业务/世界程序集。</summary>
public static class FactsCodegen
{
    /// <summary>ACR 仓库根标记：默认路径只相对它解析，不认宿主的 `AEAssist4.sln`。</summary>
    public const string RootMarker = "AEAssist.ACR.sln";

    /// <summary>默认输入 `<artifacts>/codegen/facts.json`（由 Trainer 的 `facts-export` 写出）。</summary>
    public static string DefaultInput => Path.Combine(ArtifactsRoot, "artifacts", "codegen", "facts.json");

    /// <summary>默认输出 `<acr>/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`。</summary>
    public static string DefaultOutput => Path.Combine(Root(), "src", "AEAssist4.JobPack.Bard", "Generated", "Facts.g.cs");

    /// <summary>
    /// 含 `artifacts/` 的根：单仓双根开发时是宿主仓根（ACR 工具与 CI 都把产物写回那里），
    /// 独立成仓后就是 ACR 根。规则与 `RepositoryRoot.ArtifactParent` 一致，改一处要同改两处。
    /// </summary>
    public static string ArtifactsRoot
    {
        get
        {
            var root = Root();
            var parent = Path.GetDirectoryName(root);
            return parent is not null && File.Exists(Path.Combine(parent, "AEAssist4.sln")) ? parent : root;
        }
    }

    /// <summary>
    /// 找 ACR 仓库根：先从程序目录向上找，再从当前目录向上找；都没有就回退当前目录，
    /// 让后续的"文件不存在"报错带上使用者实际所在的位置。
    /// </summary>
    public static string Root()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, RootMarker)))
                {
                    return directory.FullName;
                }

                // 单仓双根的开发形态：宿主 sln 旁有 acr/ 子目录（与 `RepositoryRoot.Find` 同一规则）。
                var nested = Path.Combine(directory.FullName, "acr", RootMarker);
                if (File.Exists(nested))
                {
                    return Path.GetDirectoryName(nested)!;
                }
            }
        }

        return Directory.GetCurrentDirectory();
    }

    /// <summary>日志/报错里只给 ACR 仓内相对路径（正斜杠），不在 CI 输出里写死绝对路径。</summary>
    private static string Display(string path)
    {
        var relative = Path.GetRelativePath(Root(), path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? Path.GetFileName(path)
            : relative.Replace('\\', '/');
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static int Generate(string input, string output)
    {
        if (!File.Exists(input))
        {
            Console.Error.WriteLine($"facts input not found: {Display(input)}");
            return 2;
        }

        FactsFile facts;
        try
        {
            facts = JsonSerializer.Deserialize<FactsFile>(File.ReadAllText(input), JsonOptions)
                    ?? throw new InvalidDataException("facts JSON is null");
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            Console.Error.WriteLine($"facts JSON is invalid: {exception.Message}");
            return 2;
        }

        var source = Render(facts);
        var directory = Path.GetDirectoryName(Path.GetFullPath(output));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(output, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"codegen: {Display(output)} actions={facts.Actions.Length} statuses={facts.Statuses.Length} hash={facts.FactsHash}");
        return 0;
    }

    public static int Verify(string input, string output)
    {
        if (!File.Exists(input))
        {
            Console.WriteLine("nothing to verify");
            return 0;
        }

        if (!File.Exists(output))
        {
            Console.Error.WriteLine($"generated file not found: {Display(output)}");
            return 1;
        }

        FactsFile facts;
        try
        {
            facts = JsonSerializer.Deserialize<FactsFile>(File.ReadAllText(input), JsonOptions)
                    ?? throw new InvalidDataException("facts JSON is null");
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            Console.Error.WriteLine($"facts JSON is invalid: {exception.Message}");
            return 2;
        }

        var expected = Render(facts);
        var actual = File.ReadAllText(output);
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            var line = FirstDifference(expected, actual);
            Console.Error.WriteLine($"generated file is stale at line {line}: {Display(output)}");
            return 1;
        }

        Console.WriteLine($"codegen verify: {Display(output)} matches ({facts.FactsHash})");
        return 0;
    }

    private static int FirstDifference(string expected, string actual)
    {
        var expectedLines = expected.Split('\n');
        var actualLines = actual.Split('\n');
        var limit = Math.Max(expectedLines.Length, actualLines.Length);
        for (var index = 0; index < limit; index++)
        {
            var left = index < expectedLines.Length ? expectedLines[index] : "<missing>";
            var right = index < actualLines.Length ? actualLines[index] : "<missing>";
            if (!string.Equals(left, right, StringComparison.Ordinal))
                return index + 1;
        }

        return 1;
    }

    private static string Render(FactsFile facts)
    {
        var gcd = facts.Actions.FirstOrDefault(action => action.Key == "heavy-shot")?.RecastMs ?? 2_500f;
        var ironJaws = facts.Actions.FirstOrDefault(action => action.Key == "iron-jaws")?.Potency ?? 100f;
        var caustic = facts.Actions.FirstOrDefault(action => action.Key == "caustic-bite")?.Potency ?? 150f;
        var stormbite = facts.Actions.FirstOrDefault(action => action.Key == "stormbite")?.Potency ?? 100f;
        var causticTick = facts.Statuses.FirstOrDefault(status => status.Id == 1_200)?.PotencyPerTick ?? 20f;
        var stormTick = facts.Statuses.FirstOrDefault(status => status.Id == 1_201)?.PotencyPerTick ?? 25f;
        var fullTicks = facts.Gauge.DotTickMs == 0 ? 0 : (int)(facts.Gauge.DotDurationMs / facts.Gauge.DotTickMs);

        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated />");
        builder.AppendLine("// 由 Codegen 从 facts.json 生成，勿手改。");
        builder.AppendLine($"// factsHash: {facts.FactsHash}");
        builder.AppendLine($"// schema: {facts.Schema} v{facts.Version}");
        builder.AppendLine("#nullable enable");
        builder.AppendLine();
        builder.AppendLine("namespace AEAssist4.JobPack.Bard;");
        builder.AppendLine();
        builder.AppendLine("public sealed record GeneratedFactCondition(string Kind, uint StatusId, string Field, int Value);");
        builder.AppendLine();
        builder.AppendLine("public sealed record GeneratedFactAppliedStatus(uint StatusId, long DurationMs, int Stacks, bool CanDispel, float PotencyPerTick, long TickIntervalMs, int ProcPermille, string Side, string StacksFromGauge, bool RefreshOnly, string Proc, GeneratedFactCondition? Condition);");
        builder.AppendLine();
        builder.AppendLine("public sealed record GeneratedFactGaugeEffect(string Kind, string Field, int Value, int Delta, long DurationMs, GeneratedFactCondition? Condition);");
        builder.AppendLine();
        builder.AppendLine("public sealed record GeneratedFactAction(uint Id, uint CanonicalId, string Key, string Kind, float Potency, float RecastMs, int Charges, float RangeYalms, uint ResourceCost, uint ReplacementInto, int ReplacementMinLevel, long CastMs, float AnimationLockMs, int RecastGroup, int Level, GeneratedFactCondition[] Preconditions, GeneratedFactAppliedStatus[] AppliedStatuses, GeneratedFactGaugeEffect[] GaugeEffects, uint[] ConsumedStatuses, bool ConsumeOnlyFirstAvailableStatus);");
        builder.AppendLine();
        builder.AppendLine("public sealed record GeneratedFactStatus(uint Id, string Key, long DurationMs, float PotencyPerTick, long TickIntervalMs);");
        builder.AppendLine();
        builder.AppendLine("public sealed record GeneratedGauge(long SongDurationMs, long SongCycleMs, long DotTickMs, long DotDurationMs, int SoulVoiceMax, int RepertoireMaxMagesBallad, int RepertoireMaxArmysPaeon, int RepertoireMaxWanderersMinuet, double SongProcPerTick, long SongProcIntervalMs, int ProcCycleLength, int ProcSuccessesPerCycle, int SoulVoicePerRepertoire, long MuseDurationMs, int MuseMaxStacks, int[] MuseSpeedPercentByStack, long EthosDurationMs, int BalladRecastGroup, long BalladRecastReductionMs);");
        builder.AppendLine();
        builder.AppendLine("public static class GeneratedFacts");
        builder.AppendLine("{");
        builder.AppendLine($"    public const long GcdSlotMs = {F(gcd)}L;");
        builder.AppendLine($"    public const long SongDurationMs = {facts.Gauge.SongDurationMs}L;");
        builder.AppendLine($"    public const long SongCycleMs = {facts.Gauge.SongCycleMs}L;");
        builder.AppendLine($"    public const long DotTickMs = {facts.Gauge.DotTickMs}L;");
        builder.AppendLine($"    public const long DotDurationMs = {facts.Gauge.DotDurationMs}L;");
        builder.AppendLine($"    public const int DotFullTicks = {fullTicks};");
        builder.AppendLine($"    public const float CausticTickPotency = {F(causticTick)}f;");
        builder.AppendLine($"    public const float StormTickPotency = {F(stormTick)}f;");
        builder.AppendLine($"    public const float IronJawsBasePotency = {F(ironJaws)}f;");
        builder.AppendLine($"    public const float CausticBiteBasePotency = {F(caustic)}f;");
        builder.AppendLine($"    public const float StormbiteBasePotency = {F(stormbite)}f;");
        builder.AppendLine($"    public const string FactsHash = \"{facts.FactsHash}\";");
        builder.AppendLine();
        builder.AppendLine("    public static readonly GeneratedFactAction[] Actions =");
        builder.AppendLine("    [");
        foreach (var action in facts.Actions)
        {
            builder.AppendLine("        new(");
            builder.AppendLine($"            {action.Id}u, {action.CanonicalId}u, \"{Escape(action.Key)}\", \"{action.Kind}\", {F(action.Potency)}f, {F(action.RecastMs)}f, {action.Charges}, {F(action.RangeYalms)}f, {action.ResourceCost}u, {action.ReplacementInto}u, {action.ReplacementMinLevel}, {action.CastMs}L, {F(action.AnimationLockMs)}f, {action.RecastGroup}, {action.Level},");
            builder.AppendLine($"            [{string.Join(",", action.Preconditions.Select(RenderCondition))}],");
            builder.AppendLine($"            [{string.Join(",", action.AppliedStatuses.Select(RenderAppliedStatus))}],");
            builder.AppendLine($"            [{string.Join(",", action.GaugeEffects.Select(RenderGaugeEffect))}],");
            builder.AppendLine($"            [{string.Join(",", action.ConsumedStatuses.Select(id => id + "u"))}], {Bool(action.ConsumeOnlyFirstAvailableStatus)}),");
        }

        builder.AppendLine("    ];");
        builder.AppendLine();
        builder.AppendLine("    public static readonly GeneratedFactStatus[] Statuses =");
        builder.AppendLine("    [");
        foreach (var status in facts.Statuses)
            builder.AppendLine($"        new({status.Id}u, \"{Escape(status.Key)}\", {status.DurationMs}L, {F(status.PotencyPerTick)}f, {status.TickIntervalMs}L),");
        builder.AppendLine("    ];");
        builder.AppendLine();
        builder.AppendLine($"    public static readonly GeneratedGauge Gauge = new({facts.Gauge.SongDurationMs}L, {facts.Gauge.SongCycleMs}L, {facts.Gauge.DotTickMs}L, {facts.Gauge.DotDurationMs}L, {facts.Gauge.SoulVoiceMax}, {facts.Gauge.RepertoireMax.MagesBallad}, {facts.Gauge.RepertoireMax.ArmysPaeon}, {facts.Gauge.RepertoireMax.WanderersMinuet}, {D(facts.Gauge.SongProcPerTick)}d, {facts.Gauge.SongProcIntervalMs}L, {facts.Gauge.ProcCycleLength}, {facts.Gauge.ProcSuccessesPerCycle}, {facts.Gauge.SoulVoicePerRepertoire}, {facts.Gauge.MuseDurationMs}L, {facts.Gauge.MuseMaxStacks}, [{string.Join(", ", facts.Gauge.MuseSpeedPercentByStack)}], {facts.Gauge.EthosDurationMs}L, {facts.Gauge.BalladRecastGroup}, {facts.Gauge.BalladRecastReductionMs}L);");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string RenderCondition(FactsCondition condition) =>
        $"new GeneratedFactCondition(\"{Escape(condition.Kind)}\", {condition.StatusId}u, \"{Escape(condition.Field)}\", {condition.Value})";

    private static string RenderAppliedStatus(FactsAppliedStatus status) =>
        "new GeneratedFactAppliedStatus("
        + $"{status.StatusId}u, {status.DurationMs}L, {status.Stacks}, {Bool(status.CanDispel)}, {F(status.PotencyPerTick)}f, {status.TickIntervalMs}L, {status.ProcPermille}, \"{status.Side}\", \"{status.StacksFromGauge}\", {Bool(status.RefreshOnly)}, \"{status.Proc}\", "
        + (status.Condition is { } condition ? RenderCondition(condition) : "null") + ")";

    private static string RenderGaugeEffect(FactsGaugeEffect effect) =>
        "new GeneratedFactGaugeEffect("
        + $"\"{effect.Kind}\", \"{effect.Field}\", {effect.Value}, {effect.Delta}, {effect.DurationMs}L, "
        + (effect.Condition is { } condition ? RenderCondition(condition) : "null") + ")";

    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string D(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string Bool(bool value) => value ? "true" : "false";
    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}

/// <summary>facts.json 的整体结构：动作表、状态表与量谱常量。</summary>
public sealed record FactsFile(
    string Schema,
    int Version,
    string GameVersion,
    string FactsHash,
    FactsAction[] Actions,
    FactsStatus[] Statuses,
    FactsGauge Gauge);

/// <summary>一条动作声明：键、id、数值口径与它带来的状态、量谱效果。</summary>
public sealed record FactsAction(
    uint Id,
    uint CanonicalId,
    string Key,
    string Kind,
    float Potency,
    float RecastMs,
    int Charges,
    float RangeYalms,
    uint ResourceCost,
    uint ReplacementInto,
    int ReplacementMinLevel,
    long CastMs,
    float AnimationLockMs,
    int RecastGroup,
    int Level,
    FactsCondition[] Preconditions,
    FactsAppliedStatus[] AppliedStatuses,
    FactsGaugeEffect[] GaugeEffects,
    uint[] ConsumedStatuses,
    bool ConsumeOnlyFirstAvailableStatus = false);

/// <summary>一条状态声明：时长、每跳威力与跳伤间隔。</summary>
public sealed record FactsStatus(uint Id, string Key, long DurationMs, float PotencyPerTick, long TickIntervalMs);

/// <summary>动作事实的前置条件：字段名、状态 id 与比较值。</summary>
public sealed record FactsCondition(string Kind, uint StatusId, string Field, int Value);

/// <summary>动作施加的状态：时长、层数、proc 概率与可选的触发条件。</summary>
public sealed record FactsAppliedStatus(
    uint StatusId,
    long DurationMs,
    int Stacks,
    bool CanDispel,
    float PotencyPerTick,
    long TickIntervalMs,
    int ProcPermille,
    string Side,
    string StacksFromGauge,
    bool RefreshOnly,
    string Proc,
    FactsCondition? Condition);

/// <summary>动作对量谱的一次改变：字段、数值、增量与时长。</summary>
public sealed record FactsGaugeEffect(string Kind, string Field, int Value, int Delta, long DurationMs, FactsCondition? Condition);

/// <summary>量谱常量与战歌 / DoT 节拍；缺的项用 -1 或空数组表示没写。</summary>
public sealed record FactsGauge(
    long SongDurationMs,
    long SongCycleMs,
    long DotTickMs,
    long DotDurationMs,
    int SoulVoiceMax,
    FactsRepertoireMax RepertoireMax,
    double SongProcPerTick)
{
    // 以下字段都是可选的具名 init：facts.json 缺一块时生成表必须能表达"缺"，
    // 不能落成 0（0 在量谱里是合法值）。负值物理上不可能，用它当哨兵。

    /// <summary>战歌自身的判定节拍（毫秒）。-1 = 没写。</summary>
    public long SongProcIntervalMs { get; init; } = -1;

    /// <summary>诗心确定性网格的长度（每几拍一轮）。-1 = 没写。</summary>
    public int ProcCycleLength { get; init; } = -1;

    /// <summary>上面那轮网格里给诗心的拍数。-1 = 没写。</summary>
    public int ProcSuccessesPerCycle { get; init; } = -1;

    /// <summary>每获得一次诗心加多少灵魂之声。-1 = 没写。</summary>
    public int SoulVoicePerRepertoire { get; init; } = -1;

    /// <summary>军神的加护持续时长（毫秒）。-1 = 没写。</summary>
    public long MuseDurationMs { get; init; } = -1;

    /// <summary>军神的加护层数上限。-1 = 没写。</summary>
    public int MuseMaxStacks { get; init; } = -1;

    /// <summary>军神的加护速度曲线（整数百分数，下标 0 = 1 层）。空 = 没写。</summary>
    public int[] MuseSpeedPercentByStack { get; init; } = [];

    /// <summary>军神的遗志持续时长（毫秒），只存层数不给速度。-1 = 没写。</summary>
    public long EthosDurationMs { get; init; } = -1;

    /// <summary>贤者歌的诗心提前哪个复唱组。-1 = 没写。</summary>
    public int BalladRecastGroup { get; init; } = -1;

    /// <summary>上面那条提前多少毫秒。-1 = 没写。</summary>
    public long BalladRecastReductionMs { get; init; } = -1;
}

/// <summary>三首战歌各自的诗心层数上限。</summary>
public sealed record FactsRepertoireMax(int MagesBallad, int ArmysPaeon, int WanderersMinuet);
