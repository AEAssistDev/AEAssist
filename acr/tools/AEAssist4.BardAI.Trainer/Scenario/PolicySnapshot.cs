using System.Text;
using System.Text.Json;

using AEAssist.ACR.BardAI.Policy;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// 策略装配的**快照文件**：把 <see cref="PolicyAssembly"/> 的三个可调面（排班表、两个容差、扣留规则）
/// 写成可编辑、可 diff、可粘进报告的 JSON。
///
/// <para>
/// 配对评估要回答"两侧只差被判定的那一项吗"，而 `scenario-v1` 报告只带 `scheduleHash` 这一个指纹：
/// 它覆盖排班表与两个容差，覆盖不了扣留规则，也不带排班表的原值。所以快照是**输入**，
/// 报告只是**旁证**——`--baseline=&lt;报告&gt;` 只用来确认那份报告的排班就是 `SchedulePlan.Default`，
/// 指纹不符就报错并让人改给快照，而不是猜。
/// </para>
/// <para>
/// 快照里的 `scheduleHash` / `assemblyHash` 是派生值：写出去是为了人能一眼比对；
/// 读回来一律**重算并核对**（对不上就说明内容被改过而指纹没跟着改，必须重导出）。
/// </para>
/// </summary>
internal static class PolicySnapshot
{
    /// <summary>快照文件的 schema。</summary>
    public const string Schema = "paired-assembly-v1";

    /// <summary>`eval scenario` 报告的 schema（`--baseline` 也可以指向它）。</summary>
    private const string ReportSchema = "scenario-v1";

    /// <summary>把装配写成 JSON 文本（缩进、不变文化、行尾 `\n`）。</summary>
    /// <param name="assembly">要写的装配。</param>
    public static string Serialize(PolicyAssembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("schema", Schema);
            writer.WriteString("label", assembly.Label);

            writer.WriteStartObject("plan");
            writer.WriteStartArray("songAxis");
            foreach (var step in assembly.Plan.SongAxis)
            {
                writer.WriteStartObject();
                writer.WriteNumber("action", step.ActionId);
                writer.WriteNumber("cutLeadMs", step.CutLeadMs);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("burstHead");
            foreach (var step in assembly.Plan.BurstHead)
            {
                writer.WriteStartObject();
                writer.WriteNumber("action", step.ActionId);
                writer.WriteNumber("gcdOffset", step.GcdOffset);
                if (step.GcdOffsetWhenHeadUnweavable is { } unweavableOffset)
                    writer.WriteNumber("gcdOffsetWhenHeadUnweavable", unweavableOffset);
                // 织入格默认 0（本 GCD 第一格），不写出来——旧快照读进来仍然逐位相同。
                if (step.WeaveSlot != 0)
                    writer.WriteNumber("weaveSlot", step.WeaveSlot);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            if (assembly.Plan.ApexHold is { } apex)
            {
                writer.WriteStartObject("apexHold");
                writer.WriteNumber("action", apex.ActionId);
                writer.WriteNumber("ragingRemainingAtLeastMs", apex.RagingRemainingAtLeastMs);
                writer.WriteNumber("ragingCooldownBelowMs", apex.RagingCooldownBelowMs);
                if (apex.RagingRemainingAtLeastMsWhenHeadUnweavable is { } unweavableRemaining)
                    writer.WriteNumber("ragingRemainingAtLeastMsWhenHeadUnweavable", unweavableRemaining);
                if (apex.RagingCooldownBelowMsWhenHeadUnweavable is { } unweavableCooldown)
                    writer.WriteNumber("ragingCooldownBelowMsWhenHeadUnweavable", unweavableCooldown);
                writer.WriteEndObject();
            }
            else
            {
                writer.WriteNull("apexHold");
            }

            writer.WriteStartArray("burstHeadHold");
            foreach (var step in assembly.Plan.BurstHeadHold)
                writer.WriteNumberValue(step.ActionId);
            writer.WriteEndArray();

            writer.WriteEndObject();

            writer.WriteStartObject("parameters");
            writer.WriteNumber("songCutWeaveLeadMs", assembly.Parameters.SongCutWeaveLeadMs);
            writer.WriteNumber("burstStepSkipGraceMs", assembly.Parameters.BurstStepSkipGraceMs);
            writer.WriteEndObject();

            writer.WriteStartObject("hold");
            writer.WriteStartArray("actions");
            foreach (var actionId in assembly.Hold.Actions)
                writer.WriteNumberValue(actionId);
            writer.WriteEndArray();
            writer.WriteString("mode", assembly.Hold.Mode == HoldMode.Always ? "always" : "burst-head");
            writer.WriteEndObject();

            // 派生值：只为人读与 diff，读回时重算核对。
            writer.WriteString("scheduleHash", assembly.ScheduleHash);
            writer.WriteString("assemblyHash", assembly.Hash);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>把装配写到 `path`（相对路径按仓库根解析），返回写到的绝对路径。</summary>
    /// <param name="assembly">要写的装配。</param>
    /// <param name="path">目标路径。</param>
    public static string Write(PolicyAssembly assembly, string path)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var target = RepositoryPath.Resolve(path);
        var directory = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(target, Serialize(assembly));
        return target;
    }

    /// <summary>读一份装配快照，或从一份 `scenario-v1` 报告反推装配。</summary>
    /// <param name="path">快照或报告路径（相对路径按仓库根解析）。</param>
    public static PolicyAssembly Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var target = RepositoryPath.Resolve(path);
        if (!File.Exists(target))
            throw new InvalidDataException($"assembly file not found: '{path}'.");

        return Parse(File.ReadAllText(target), path);
    }

    /// <summary>
    /// 从一段 JSON 文本读装配。
    ///
    /// <para>
    /// 独立于 <see cref="Load"/> 是为了让"装配被嵌在别人的 JSON 里"也能复用同一个解析器
    /// （联赛快照的 `policy` 段就是这种形状）；不落盘，也不接受第二种 schema。
    /// </para>
    /// </summary>
    /// <param name="json">JSON 文本。</param>
    /// <param name="origin">出错信息里的来源名（路径或标签）。</param>
    public static PolicyAssembly Parse(string json, string origin)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"'{origin}' is not valid JSON: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"'{origin}': expected a JSON object at the root.");

            var schema = RequireString(root, "schema", origin);
            if (string.Equals(schema, Schema, StringComparison.Ordinal))
                return FromSnapshot(root, origin);
            if (string.Equals(schema, ReportSchema, StringComparison.Ordinal))
                return FromReport(root, origin);
            throw new InvalidDataException(
                $"'{origin}': unknown schema '{schema}' (expected '{Schema}' or '{ReportSchema}').");
        }
    }

    /// <summary>读 `paired-assembly-v1` 快照。</summary>
    private static PolicyAssembly FromSnapshot(JsonElement root, string path)
    {
        var label = OptionalString(root, "label") ?? "snapshot";

        var planElement = RequireProperty(root, "plan", path);
        if (planElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"'{path}': 'plan' must be an object.");

        var songs = new List<SongAxisStep>();
        foreach (var item in RequireArray(planElement, "songAxis", path))
        {
            songs.Add(new SongAxisStep(
                RequireUInt32(item, "action", path),
                RequireNonNegative(RequireInt64(item, "cutLeadMs", path), "cutLeadMs", path)));
        }

        var bursts = new List<BurstHeadStep>();
        foreach (var item in RequireArray(planElement, "burstHead", path))
        {
            bursts.Add(new BurstHeadStep(
                RequireUInt32(item, "action", path),
                (int)RequireNonNegative(RequireInt64(item, "gcdOffset", path), "gcdOffset", path),
                OptionalInt64(item, "gcdOffsetWhenHeadUnweavable") is { } unweavableOffset
                    ? (int)RequireNonNegative(unweavableOffset, "gcdOffsetWhenHeadUnweavable", path)
                    : null,
                (int)RequireNonNegative(OptionalInt64(item, "weaveSlot") ?? 0, "weaveSlot", path)));
        }

        var heldHead = new List<BurstHeadHoldStep>();
        if (TryGet(planElement, "burstHeadHold", out var heldHeadElement) && heldHeadElement.ValueKind != JsonValueKind.Null)
        {
            if (heldHeadElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"'{path}': 'plan.burstHeadHold' must be an array.");
            foreach (var item in heldHeadElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetUInt32(out var actionId))
                    throw new InvalidDataException($"'{path}': 'plan.burstHeadHold' must hold unsigned integers.");
                heldHead.Add(new BurstHeadHoldStep(actionId));
            }
        }

        ApexHoldStep? apex = null;
        if (TryGet(planElement, "apexHold", out var apexElement) && apexElement.ValueKind != JsonValueKind.Null)
        {
            if (apexElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"'{path}': 'plan.apexHold' must be an object or null.");
            apex = new ApexHoldStep(
                RequireUInt32(apexElement, "action", path),
                RequireInt64(apexElement, "ragingRemainingAtLeastMs", path),
                RequireInt64(apexElement, "ragingCooldownBelowMs", path),
                OptionalInt64(apexElement, "ragingRemainingAtLeastMsWhenHeadUnweavable"),
                OptionalInt64(apexElement, "ragingCooldownBelowMsWhenHeadUnweavable"));
        }

        var parameters = BardPolicyParameters.Default;
        if (TryGet(root, "parameters", out var parametersElement) && parametersElement.ValueKind != JsonValueKind.Null)
        {
            if (parametersElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"'{path}': 'parameters' must be an object.");
            parameters = new BardPolicyParameters
            {
                SongCutWeaveLeadMs = OptionalInt64(parametersElement, "songCutWeaveLeadMs")
                    ?? BardPolicyParameters.Default.SongCutWeaveLeadMs,
                BurstStepSkipGraceMs = OptionalInt64(parametersElement, "burstStepSkipGraceMs")
                    ?? BardPolicyParameters.Default.BurstStepSkipGraceMs,
            };
        }

        var hold = HoldRule.None;
        if (TryGet(root, "hold", out var holdElement) && holdElement.ValueKind != JsonValueKind.Null)
        {
            if (holdElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"'{path}': 'hold' must be an object or null.");

            var actions = new List<uint>();
            foreach (var item in RequireArray(holdElement, "actions", path))
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetUInt32(out var actionId))
                    throw new InvalidDataException($"'{path}': 'hold.actions' must hold unsigned integers.");
                actions.Add(actionId);
            }

            var mode = OptionalString(holdElement, "mode") switch
            {
                null or "burst-head" => HoldMode.BurstHead,
                "always" => HoldMode.Always,
                var other => throw new InvalidDataException(
                    $"'{path}': 'hold.mode' must be 'burst-head' or 'always', got '{other}'."),
            };
            hold = new HoldRule(actions, mode);
        }

        var assembly = new PolicyAssembly(label, new SchedulePlan { SongAxis = songs, BurstHead = bursts, ApexHold = apex, BurstHeadHold = heldHead }, parameters, hold);

        if (hold.IsActive && hold.Mode == HoldMode.BurstHead && bursts.Count == 0)
        {
            throw new InvalidDataException(
                $"'{path}': hold mode 'burst-head' needs a non-empty burst head, otherwise the rule never fires.");
        }

        VerifyHashes(root, assembly, path);
        return assembly;
    }

    /// <summary>
    /// 从 `scenario-v1` 报告反推装配：报告只带 `scheduleHash` 与两个容差，排班表只能当作出厂值。
    /// 指纹对不上说明那份报告用的不是 `SchedulePlan.Default`，此时必须改给快照。
    /// </summary>
    private static PolicyAssembly FromReport(JsonElement root, string path)
    {
        var parameters = new BardPolicyParameters
        {
            SongCutWeaveLeadMs = OptionalInt64(root, "songCutWeaveLeadMs")
                ?? BardPolicyParameters.Default.SongCutWeaveLeadMs,
            BurstStepSkipGraceMs = OptionalInt64(root, "burstStepSkipGraceMs")
                ?? BardPolicyParameters.Default.BurstStepSkipGraceMs,
        };
        var assembly = new PolicyAssembly(
            "report:" + Path.GetFileNameWithoutExtension(path),
            SchedulePlan.Default,
            parameters,
            HoldRule.None);

        var reported = OptionalString(root, "scheduleHash");
        if (!string.IsNullOrEmpty(reported) && !string.Equals(reported, assembly.ScheduleHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"'{path}': report scheduleHash {reported} is not the production schedule "
                + $"({assembly.ScheduleHash}); a report cannot reconstruct a changed plan. Pass a '--snapshot-out' file instead.");
        }

        return assembly;
    }

    /// <summary>核对快照里带出来的派生指纹（有就核对，没有就跳过）。</summary>
    private static void VerifyHashes(JsonElement root, PolicyAssembly assembly, string path)
    {
        var scheduleHash = OptionalString(root, "scheduleHash");
        if (!string.IsNullOrEmpty(scheduleHash) && !string.Equals(scheduleHash, assembly.ScheduleHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"'{path}': scheduleHash {scheduleHash} does not match the plan in the file ({assembly.ScheduleHash}); "
                + "re-export the snapshot after editing.");
        }

        var assemblyHash = OptionalString(root, "assemblyHash");
        if (!string.IsNullOrEmpty(assemblyHash) && !string.Equals(assemblyHash, assembly.Hash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"'{path}': assemblyHash {assemblyHash} does not match the content ({assembly.Hash}); "
                + "delete the field to hand-edit, or re-export the snapshot.");
        }
    }

    /// <summary>必需的对象属性。</summary>
    private static JsonElement RequireProperty(JsonElement parent, string name, string path) =>
        TryGet(parent, name, out var value)
            ? value
            : throw new InvalidDataException($"'{path}': missing '{name}'.");

    /// <summary>
    /// 取属性：先按快照写出的名字（camelCase）找，再按 `scenario-v1` 报告的名字（PascalCase）找。
    /// 报告是 `JsonSerializer` 用默认命名选项写的，与手写的快照不是一个写法；两处都要认。
    /// </summary>
    private static bool TryGet(JsonElement parent, string name, out JsonElement value)
    {
        if (parent.TryGetProperty(name, out value))
            return true;
        var pascal = char.ToUpperInvariant(name[0]) + name[1..];
        return parent.TryGetProperty(pascal, out value);
    }

    /// <summary>必需的字符串属性。</summary>
    private static string RequireString(JsonElement parent, string name, string path) =>
        OptionalString(parent, name) ?? throw new InvalidDataException($"'{path}': missing '{name}'.");

    /// <summary>可选的字符串属性（缺失或 null 返回 null）。</summary>
    private static string? OptionalString(JsonElement parent, string name)
    {
        if (!TryGet(parent, name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new InvalidDataException($"'{name}' must be a string.");
    }

    /// <summary>必需的数组属性（返回可直接 <c>foreach</c> 的枚举器）。</summary>
    private static JsonElement.ArrayEnumerator RequireArray(JsonElement parent, string name, string path)
    {
        var value = RequireProperty(parent, name, path);
        return value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : throw new InvalidDataException($"'{path}': '{name}' must be an array.");
    }

    /// <summary>必需的 32 位无符号属性。</summary>
    private static uint RequireUInt32(JsonElement parent, string name, string path)
    {
        var value = RequireProperty(parent, name, path);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetUInt32(out var result))
            throw new InvalidDataException($"'{path}': '{name}' must be an unsigned 32-bit integer.");
        return result;
    }

    /// <summary>必需的 64 位整数属性。</summary>
    private static long RequireInt64(JsonElement parent, string name, string path)
    {
        var value = RequireProperty(parent, name, path);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var result))
            throw new InvalidDataException($"'{path}': '{name}' must be an integer.");
        return result;
    }

    /// <summary>可选的 64 位整数属性（缺失或 null 返回 null）。</summary>
    private static long? OptionalInt64(JsonElement parent, string name)
    {
        if (!TryGet(parent, name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var result))
            throw new InvalidDataException($"'{name}' must be an integer.");
        return result;
    }

    /// <summary>排班项里的偏移与提前量不许为负（负值不是"更早"，是符号写反了）。</summary>
    private static long RequireNonNegative(long value, string name, string path) =>
        value >= 0 ? value : throw new InvalidDataException($"'{path}': '{name}' must not be negative.");
}
