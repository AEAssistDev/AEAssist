using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 外部 encounter timeline 加载结果。
/// 没有 "NotFound"：<see cref="Load"/> 收的是显式路径、自己不再找文件，"这个场景下没有候选"
/// 在选择阶段就返回 null 了，到不了这一层。
/// <see cref="None"/> 留着当零值是有意的——默认构造的结果必须落在"没加载"上，不能落在 <see cref="Loaded"/> 上。
/// </summary>
public enum EncounterTimelineLoadOutcome
{
    /// <summary>没有结果（默认值）。</summary>
    None,
    /// <summary>解析与引用校验都通过。</summary>
    Loaded,
    /// <summary>文件读不了，或 JSON 不合 schema。</summary>
    InvalidJson,
    /// <summary>JSON 合法，但引用了 rotation 没声明的东西。</summary>
    InvalidReference
}

/// <summary>外部 encounter timeline 加载结果。</summary>
public sealed record EncounterTimelineLoadResult(
    EncounterTimelineLoadOutcome Outcome,
    TimelinePublication? Publication,
    string? FilePath,
    string Diagnostic);

/// <summary>
/// 某个场景下的一份候选时间轴：文件路径 + 它自己声明的 <c>acrId</c> + 显示名（文件名去扩展名）。
/// 显示名同时是用户临时选择用的稳定键。
/// </summary>
public sealed record TimelineCandidate(
    // 时间轴 JSON 的完整路径。
    string FilePath,
    // 该文件声明的适用 ACR（rotation id）。
    string AcrId,
    // 文件名去扩展名，用于界面显示与用户选择。
    string Name);

/// <summary>
/// 从宿主配置目录下的 <c>Timelines/{territoryId}/*.json</c> 加载外部 timeline，回退 <c>Timelines/default/</c>。
///
/// 时间轴数据归主工程所有（由专门的编辑器产出），**不在 ACR 包里**——ACR 与时间轴是两个松耦合的东西：
/// 时间轴声明自己适用于哪个 ACR（顶层 <c>acrId</c>），ACR 只注册"可被时间轴拉动的行为"（named mutation /
/// named command / hotkey / 变量），完全不知道时间轴的存在。
///
/// 一个场景下可以有多份候选（同一个 <c>acrId</c> 也可以有多份）。挑选顺序是：场景 → 按 acrId 过滤 →
/// 仍有多份时用用户的临时选择，没选过就取第一份。见 <see cref="CombatRoutineService.ResolveActiveTimeline"/>。
///
/// 读盘只发生在 rotation 或 territory 变化这些边界上，不在每帧热路径里。
/// </summary>
[Service]
public sealed class EncounterTimelineLoader
{
    /// <summary>时间轴数据在插件配置目录下的子目录名。</summary>
    public const string TimelinesFolderName = "Timelines";

    // 已经为哪份文件报过"顶层身份读不出来"。换场景/换 rotation 都会重扫一遍目录，
    // 按路径去重，免得同一份坏文件每次重载都刷一条。
    private readonly HashSet<string> _identityWarnings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 列出某个场景下属于该 rotation 的候选时间轴。只读 JSON 顶层的身份字段，不解析条件与动作——
    /// 候选可能有多份，没必要为"列出"付整份解析的钱。
    /// 场景目录不存在时回退 <c>default/</c>；都不存在就是没有候选。
    /// </summary>
    public IReadOnlyList<TimelineCandidate> FindCandidates(string configDirectory, uint territoryId, string rotationId)
    {
        var timelinesRoot = Path.Combine(configDirectory, TimelinesFolderName);
        var directory = Path.Combine(timelinesRoot, territoryId.ToString());
        if (!Directory.Exists(directory))
            directory = Path.Combine(timelinesRoot, "default");
        if (!Directory.Exists(directory))
            return [];

        var candidates = new List<TimelineCandidate>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
            {
                if (!TryReadIdentity(file, out var acrId, out var diagnostic))
                {
                    WarnIdentityOnce(file, diagnostic);
                    continue;
                }
                // 身份读得出来但不是当前 ACR 的，是本来的用法，不是问题，静默跳过。
                if (!string.Equals(acrId, rotationId, StringComparison.Ordinal))
                    continue;
                candidates.Add(new(file, acrId, Path.GetFileNameWithoutExtension(file)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WarnIdentityOnce(directory, $"directory scan failed: {ex.Message}");
            return [];
        }
        // 按名字排一遍，让"没选过就取第一份"是确定的——文件系统的枚举顺序不保证稳定。
        candidates.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
        return candidates;
    }

    /// <summary>
    /// 加载一份指定的时间轴文件，校验声明名单引用后返回 <see cref="TimelinePublication"/>。
    /// </summary>
    public EncounterTimelineLoadResult Load(
        string filePath,
        PackageSessionKey sessionKey,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> factNames)
    {
        string json;
        try { json = File.ReadAllText(filePath); }
        catch (Exception ex) { return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"File read failed: {ex.Message}"); }

        TimelinePublication publication;
        // 只认一种异常：TimelineJsonReader 把"这份文件读不了"的全都收成 FormatException 了
        // （JSON 语法错、字段缺失或类型不对、枚举拼错都算）。漏掉任何一种都会从 RunFrame 炸到框架线程。
        try { publication = TimelineJsonReader.Parse(json, sessionKey); }
        catch (FormatException ex) { return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Schema error: {ex.Message}"); }

        // 副本轴 schema 3 不带爆发时段：同目录 `responses/<文件名>.json` 存在就贴回。
        // 没有应对轴也能跑（不爆发），有但对不上这张轴则整份拒——按错的窗开爆发比不爆发更糟。
        if (publication.Schedule is { } schedule)
        {
            var responsePath = Path.Combine(
                Path.GetDirectoryName(filePath) ?? string.Empty,
                "responses",
                Path.GetFileNameWithoutExtension(filePath) + ".json");
            if (File.Exists(responsePath))
            {
                try
                {
                    publication = publication with
                    {
                        Schedule = TimelineResponseWindows.Bind(schedule, File.ReadAllText(responsePath), responsePath),
                    };
                }
                catch (FormatException ex)
                {
                    return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Response error: {ex.Message}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new(EncounterTimelineLoadOutcome.InvalidJson, null, filePath, $"Response file read failed: {ex.Message}");
                }
            }
        }

        if (!ValidateReferences(publication, mutationKeys, commandNames, hotkeyKeys, actionKeys, factNames, out var diagnostic))
            return new(EncounterTimelineLoadOutcome.InvalidReference, null, filePath, diagnostic);

        return new(EncounterTimelineLoadOutcome.Loaded, publication, filePath, "Loaded.");
    }

    /// <summary>校验外部 timeline 全部 action 与 condition 引用命中 rotation 声明的声明名单。</summary>
    internal static bool ValidateReferences(
        TimelinePublication timeline,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> factNames,
        out string diagnostic)
    {
        var variableNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in timeline.Variables)
            variableNames.Add(definition.Name);

        return ValidateNode(timeline.Root, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);
    }

    // 节点树是递归结构，校验要跟着递归走：动作节点查动作引用，等待节点查条件引用。
    private static bool ValidateNode(
        TimelineNode node,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> variableNames,
        IReadOnlySet<string> factNames,
        out string diagnostic)
    {
        switch (node)
        {
            case TimelineActionNode action:
                for (var index = 0; index < action.Actions.Length; index++)
                    if (!ValidateAction(action.Actions[index], mutationKeys, commandNames, hotkeyKeys, variableNames, out diagnostic))
                        return false;
                diagnostic = string.Empty;
                return true;

            case TimelineWaitNode wait:
                // `action` 条件引用的也是 ACR 的 catalog 键。它若不在白名单里：写错不报错，
                // 运行期在动作表里查不到就当条件为假，表现为"这条 wait 静默永不通过"。
                return ValidateCondition(wait.Condition, actionKeys, variableNames, factNames, out diagnostic);

            case TimelineSequenceNode sequence:
                return ValidateNodes(sequence.Children, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);

            case TimelineParallelNode parallel:
                return ValidateNodes(parallel.Children, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);

            case TimelineLoopNode loop:
                return ValidateNodes(loop.Children, mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic);

            default:
                // 延迟节点没有可校验的引用。
                diagnostic = string.Empty;
                return true;
        }
    }

    private static bool ValidateNodes(
        TimelineNode[] nodes,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> actionKeys,
        IReadOnlySet<string> variableNames,
        IReadOnlySet<string> factNames,
        out string diagnostic)
    {
        for (var index = 0; index < nodes.Length; index++)
            if (!ValidateNode(nodes[index], mutationKeys, commandNames, hotkeyKeys, actionKeys, variableNames, factNames, out diagnostic))
                return false;
        diagnostic = string.Empty;
        return true;
    }

    private static bool ValidateAction(
        TimelineTriggerAction action,
        IReadOnlySet<string> mutationKeys,
        IReadOnlySet<string> commandNames,
        IReadOnlySet<string> hotkeyKeys,
        IReadOnlySet<string> variableNames,
        out string diagnostic)
    {
        switch (action)
        {
            case SettingMutationAction mutation when !mutationKeys.Contains(mutation.MutationKey):
                diagnostic = $"Timeline action references undeclared mutation '{mutation.MutationKey}'.";
                return false;
            case NamedCommandInvocationAction command when !commandNames.Contains(command.Name):
                diagnostic = $"Timeline action references undeclared command '{command.Name}'.";
                return false;
            case HotkeyInvocationAction hotkey when !hotkeyKeys.Contains(hotkey.HotkeyKey):
                diagnostic = $"Timeline action references undeclared hotkey '{hotkey.HotkeyKey}'.";
                return false;
            case TimelineVariableMutationAction variable when !variableNames.Contains(variable.Name):
                diagnostic = $"Timeline action references undeclared timeline variable '{variable.Name}'.";
                return false;
            default:
                diagnostic = string.Empty;
                return true;
        }
    }

    // 条件是一棵树（not / all / any 带子条件），逐层走下去找 action 条件与变量引用。
    private static bool ValidateCondition(TimelineCondition condition, IReadOnlySet<string> actionKeys, IReadOnlySet<string> variableNames, IReadOnlySet<string> factNames, out string diagnostic)
    {
        switch (condition)
        {
            case TimelineActionCondition action when !actionKeys.Contains(action.ActionKey.Value):
                diagnostic = $"Timeline condition references undeclared action '{action.ActionKey.Value}'.";
                return false;
            case TimelineVariableCondition variable when !variableNames.Contains(variable.Name):
                diagnostic = $"Timeline condition references undeclared timeline variable '{variable.Name}'.";
                return false;
            case TimelineFactCondition fact when !factNames.Contains(fact.Name):
                diagnostic = $"Timeline condition references undeclared rotation fact '{fact.Name}'.";
                return false;
            case TimelineNotCondition not:
                return ValidateCondition(not.Operand, actionKeys, variableNames, factNames, out diagnostic);
            case TimelineAllCondition all:
                return ValidateConditions(all.Operands, actionKeys, variableNames, factNames, out diagnostic);
            case TimelineAnyCondition any:
                return ValidateConditions(any.Operands, actionKeys, variableNames, factNames, out diagnostic);
            default:
                diagnostic = string.Empty;
                return true;
        }
    }

    private static bool ValidateConditions(TimelineCondition[] conditions, IReadOnlySet<string> actionKeys, IReadOnlySet<string> variableNames, IReadOnlySet<string> factNames, out string diagnostic)
    {
        for (var index = 0; index < conditions.Length; index++)
        {
            if (!ValidateCondition(conditions[index], actionKeys, variableNames, factNames, out diagnostic))
                return false;
        }
        diagnostic = string.Empty;
        return true;
    }

    // 只读顶层身份字段。读不出来（文件坏了 / schema 版本不认识 / 没写 acrId）的不列进候选，
    // 但要给出行之有效的诊断：数据从包里搬到配置目录之后，"放错地方 / 忘写 acrId / 还是旧 schema"
    // 会变成常态，静默跳过等于让"时间轴没生效"无从查起。
    private static bool TryReadIdentity(string filePath, out string acrId, out string diagnostic)
    {
        acrId = string.Empty;
        diagnostic = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(filePath));
            var root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out var version))
            {
                diagnostic = "top-level schemaVersion is missing";
                return false;
            }
            if (version.GetInt32() != TimelineJsonReader.SupportedSchemaVersion)
            {
                diagnostic = $"unsupported schemaVersion (expected {TimelineJsonReader.SupportedSchemaVersion})";
                return false;
            }
            if (!root.TryGetProperty("acrId", out var identity) || identity.ValueKind != JsonValueKind.String)
            {
                diagnostic = "top-level acrId is missing or not a string";
                return false;
            }
            acrId = identity.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(acrId))
            {
                diagnostic = "top-level acrId is blank";
                return false;
            }
            return true;
        }
        // 和 TimelineJsonReader.Parse 收同一族异常：`"schemaVersion": "3"` 这种引号包起来的写法
        // 抛的是 InvalidOperationException，漏掉它会让扫目录整个抛出去。
        catch (Exception ex) when (TimelineJsonReader.IsShapeError(ex)) { diagnostic = $"JSON parse failed: {ex.Message}"; return false; }
        catch (IOException ex) { diagnostic = $"file read failed: {ex.Message}"; return false; }
        catch (UnauthorizedAccessException ex) { diagnostic = $"file read failed: {ex.Message}"; return false; }
    }

    // 同一份文件只报一次。
    private void WarnIdentityOnce(string filePath, string diagnostic)
    {
        if (_identityWarnings.Add(filePath))
            CoreLogger.Warning($"Timeline '{Path.GetFileName(filePath)}' was skipped while listing candidates: {diagnostic} [{filePath}]");
    }
}
