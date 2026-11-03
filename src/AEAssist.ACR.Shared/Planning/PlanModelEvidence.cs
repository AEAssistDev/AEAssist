using System.Text;
using System.Text.Json;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一次训练留下的证据**：`train-model` 写、`certify-model` 读。
///
/// <para>
/// 计划 §7b 的退出判据末句要求"dev 与 cert 的报告、目录、hash 和主张分开"。分开的形态是：
/// 训练只产出**开发证据**（<c>dev/plan-model.report.json</c> + <c>dev/plan-model.bundle.json</c>），
/// 认证是另一条命令读这两份再加一份端到端读数，才把产物升级到 <c>cert/</c> 下并写凭据。
/// 于是"训练"这件事**结构上不能**顺手把产物标成认证——那需要另一次被审阅的调用。
/// </para>
/// <para>
/// 本类型只搬数字，不判定；判定在 <see cref="PlanModelCertificateGate"/>。
/// </para>
/// </summary>
public sealed class PlanModelReport
{
    /// <summary>报告格式版本。字段含义变化时加一。</summary>
    public const int CurrentVersion = 1;

    /// <summary>按字段原样构造。</summary>
    /// <param name="version">报告格式版本。</param>
    /// <param name="bundleHash">这份证据对应的产物内容哈希。</param>
    /// <param name="factsHash">训练时的事实表哈希。</param>
    /// <param name="mechanicsHash">训练时的机制表哈希。</param>
    /// <param name="loss">产出版本的损失臂。</param>
    /// <param name="examples">完整回报样本数。</param>
    /// <param name="truncated">被截断的样本数。</param>
    /// <param name="validationRows">留出验证行数。</param>
    /// <param name="rankingAgreement">MLP 在留出集上的排序一致率。</param>
    /// <param name="linearAgreement">线性臂在同一批留出集上的排序一致率。</param>
    /// <param name="rankingPairs">参与比较的有序对数（一致率的分母）。</param>
    /// <param name="targetScale">标签尺度（折进输出层的那个数）。</param>
    public PlanModelReport(
        int version,
        string? bundleHash,
        string? factsHash,
        string? mechanicsHash,
        PlanTrainingLoss loss,
        int examples,
        int truncated,
        int validationRows,
        float rankingAgreement,
        float linearAgreement,
        int rankingPairs,
        float targetScale)
    {
        Version = version;
        BundleHash = bundleHash;
        FactsHash = factsHash;
        MechanicsHash = mechanicsHash;
        Loss = loss;
        Examples = examples;
        Truncated = truncated;
        ValidationRows = validationRows;
        RankingAgreement = rankingAgreement;
        LinearAgreement = linearAgreement;
        RankingPairs = rankingPairs;
        TargetScale = targetScale;
    }

    /// <summary>报告格式版本。</summary>
    public int Version { get; }

    /// <summary>证据对应的产物内容哈希（认证时必须与产物逐字相同）。</summary>
    public string? BundleHash { get; }

    /// <summary>训练时的事实表哈希。</summary>
    public string? FactsHash { get; }

    /// <summary>训练时的机制表哈希。</summary>
    public string? MechanicsHash { get; }

    /// <summary>产出版本的损失臂。</summary>
    public PlanTrainingLoss Loss { get; }

    /// <summary>完整回报样本数。</summary>
    public int Examples { get; }

    /// <summary>被截断的样本数。</summary>
    public int Truncated { get; }

    /// <summary>留出验证行数。</summary>
    public int ValidationRows { get; }

    /// <summary>MLP 在留出集上的排序一致率。</summary>
    public float RankingAgreement { get; }

    /// <summary>线性臂在同一批留出集上的排序一致率。</summary>
    public float LinearAgreement { get; }

    /// <summary>参与比较的有序对数（一致率的分母，必须与一致率一起读）。</summary>
    public int RankingPairs { get; }

    /// <summary>标签尺度。</summary>
    public float TargetScale { get; }

    /// <summary>一行可读摘要。</summary>
    public string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"bundle={BundleHash ?? "<null>"} loss={Loss} examples={Examples} truncated={Truncated} "
        + $"validation={ValidationRows} ranking={RankingAgreement:G4} linear={LinearAgreement:G4} "
        + $"pairs={RankingPairs} targetScale={TargetScale:G6}");
}

/// <summary>
/// **端到端生产读数**：模型接进生产装配之后打出来的数，以及同一场景下闭式估值基线的数。
///
/// <para>
/// 它是 <see cref="PlanModelCertificateGate.WorseThanBaseline"/> 那一档的输入。
/// 拆成单独一份文件而不是塞进训练报告，理由是**产地不同**：训练在离线 CLI 里跑，
/// 端到端必须在生产装配（ALC + 真服务链 + 真调度器）里跑。两份读数来自两个进程，
/// 谁都不该替对方填数。
/// </para>
/// </summary>
public sealed class PlanProductionReading
{
    /// <summary>
    /// 读数格式版本。
    ///
    /// <para>
    /// **2 起判据换了ledger。** 版本 1 只记总威力（<see cref="Potency"/>），而那是
    /// "不含增伤与暴击/直击的原始威力"（`SimulatedCombatWorld.TotalPotency` 的注释写得很清楚）。
    /// 五原则第 1 条要求的"高威力对齐爆发"、第 3 条要求的"DoT 快照收益"，在那一本账上
    /// **一分都读不出来**：把三个 GCD 挪进猛者 + 战斗之声窗口，真实伤害涨 5~6 %，
    /// 原始威力一点不动。于是"接模型"与"接模型之后打得多不多"是两件互不相干的事。
    /// 版本 2 把判据换成 <see cref="Gain"/>，原始威力降级成诊断读数。
    /// </para>
    /// </summary>
    public const int CurrentVersion = 2;

    /// <summary>
    /// **这份读数是用哪台仪器量出来的。**
    ///
    /// <para>
    /// 必须记下来，因为"端到端"至少有三种：Dalamud 里的真插件、模拟器进程（`--ai-run`）、
    /// 训练器里的生产调度链（`BardEpisodeRunner`：`CombatFramePublisher` → `CombatScheduler`
    /// → `WorldExecutionHost`，只是帧来源是模拟世界）。三者的读数不该互相比，
    /// 而一份不写仪器的读数过一个月就分不清是哪一种了。
    /// </para>
    /// </summary>
    public const string TrainerInstrument = "trainer:bard-episode-runner";

    /// <summary>按字段原样构造。</summary>
    /// <param name="version">读数格式版本。</param>
    /// <param name="instrument">量出这份读数的仪器（见 <see cref="TrainerInstrument"/>）。</param>
    /// <param name="bundleHash">被测量的候选产物哈希；空串表示"没装模型，测的是闭式基线"。</param>
    /// <param name="frames">端到端跑的帧数（0 = 没测）。</param>
    /// <param name="gain">候选配置的**总贡献增益**（见 <see cref="GainExplain"/>）；判据就是它。</param>
    /// <param name="baselineGain">闭式估值基线的总贡献增益。</param>
    /// <param name="gcdCount">候选配置的 GCD 发数。</param>
    /// <param name="baselineGcdCount">基线的 GCD 发数。</param>
    /// <param name="potency">候选配置的原始威力（诊断，不参与判据）。</param>
    /// <param name="baselinePotency">基线的原始威力（诊断）。</param>
    /// <param name="dotPotency">候选配置的 DoT 威力（诊断）。</param>
    /// <param name="baselineDotPotency">基线的 DoT 威力（诊断）。</param>
    public PlanProductionReading(
        int version,
        string? instrument,
        string? bundleHash,
        int frames,
        double gain,
        double baselineGain,
        int gcdCount,
        int baselineGcdCount,
        float potency,
        float baselinePotency,
        float dotPotency,
        float baselineDotPotency)
    {
        Version = version;
        Instrument = instrument;
        BundleHash = bundleHash;
        Frames = frames;
        Gain = gain;
        BaselineGain = baselineGain;
        GcdCount = gcdCount;
        BaselineGcdCount = baselineGcdCount;
        Potency = potency;
        BaselinePotency = baselinePotency;
        DotPotency = dotPotency;
        BaselineDotPotency = baselineDotPotency;
    }

    /// <summary>读数格式版本。</summary>
    public int Version { get; }

    /// <summary>量出这份读数的仪器。凭据要求它属于已知的一档。</summary>
    public string? Instrument { get; }

    /// <summary>被测量的候选产物哈希。</summary>
    public string? BundleHash { get; }

    /// <summary>端到端帧数；<c>0</c> 表示没测。</summary>
    public int Frames { get; }

    /// <summary>候选配置的总贡献增益（判据）。</summary>
    public double Gain { get; }

    /// <summary>闭式估值基线的总贡献增益。</summary>
    public double BaselineGain { get; }

    /// <summary>候选配置 GCD 发数。</summary>
    public int GcdCount { get; }

    /// <summary>基线 GCD 发数。</summary>
    public int BaselineGcdCount { get; }

    /// <summary>候选配置原始威力。**诊断读数，不参与判据**（版本 1 曾被当成判据，见 <see cref="CurrentVersion"/>）。</summary>
    public float Potency { get; }

    /// <summary>基线原始威力。诊断读数。</summary>
    public float BaselinePotency { get; }

    /// <summary>候选配置 DoT 威力。诊断读数。</summary>
    public float DotPotency { get; }

    /// <summary>基线 DoT 威力。诊断读数。</summary>
    public float BaselineDotPotency { get; }

    /// <summary>
    /// <see cref="Gain"/> 到底是什么，以及为什么它必须是判据。
    ///
    /// <para>
    /// 它是 <b>`ExpectedDamage + PartyBuffDamage`</b>——前者把每一发/每一跳乘上
    /// 当时的增伤、发动率期望、信念与 DoT 速度，后者是玩家团辅给队友带来的<b>增量</b>
    /// 伤害（不含队友的基础 DPS，那与策略无关）。
    /// </para>
    /// <para>
    /// 三本账必须分清，否则"提升了"会变成一句读不出数字的话：
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>TotalPotency</c>（本类的 <see cref="Potency"/>）：原始威力，不含增伤/暴击/直击。
    /// 与真机 ACT 的 potency 同口径，所以它适合**对照 FFLogs**，不适合当优化判据。</description></item>
    /// <item><description><c>TotalAdjustedPotency</c>：加了暴击/直击的实测倍率，仍不含增伤。</description></item>
    /// <item><description><c>TotalExpectedDamage</c>：把暴击/直击换成**期望**（对相位不敏感），再乘增伤与信念。
    /// 期望而非实测是刻意的：本环境里暴击/直击是确定性节拍，换一个动作就能把相位整体错位，
    /// 实测值因此会刷出 +6~8 % 的假收益（设计文档 §17）。</description></item>
    /// </list>
    /// </summary>
    public static string GainExplain =>
        "gain = ExpectedDamage + PartyBuffDamage: each hit/tick multiplied by its own damage "
        + "modifiers, expected crit/direct (phase-insensitive), plus the party's *incremental* "
        + "damage from the player's buffs. Raw potency is a diagnostic, not the criterion.";

    /// <summary>一行可读摘要。</summary>
    public string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"instrument={Instrument ?? "<null>"} frames={Frames} "
        + $"gain={Gain:F1}/{BaselineGain:F1} delta={Gain - BaselineGain:+0.0;-0.0;0.0} "
        + $"gcd={GcdCount}/{BaselineGcdCount} "
        + $"potency={Potency:G6}/{BaselinePotency:G6} dot={DotPotency:G6}/{BaselineDotPotency:G6}");
}

/// <summary>
/// 两份证据文件的读写。与产物序列化同样的手写 <see cref="Utf8JsonWriter"/> 理由：
/// 反射序列化会把类型元数据缓存进默认 `AssemblyLoadContext`，包因此回收不掉。
/// </summary>
public static class PlanModelEvidenceSerializer
{
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true };

    /// <summary>把训练报告写成 JSON。</summary>
    public static string ToJson(PlanModelReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        using var buffer = new MemoryStream(capacity: 1024);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", report.Version);
            WriteNullableString(writer, "bundleHash", report.BundleHash);
            WriteNullableString(writer, "factsHash", report.FactsHash);
            WriteNullableString(writer, "mechanicsHash", report.MechanicsHash);
            writer.WriteNumber("loss", (byte)report.Loss);
            writer.WriteNumber("examples", report.Examples);
            writer.WriteNumber("truncated", report.Truncated);
            writer.WriteNumber("validationRows", report.ValidationRows);
            WriteFinite(writer, "rankingAgreement", report.RankingAgreement);
            WriteFinite(writer, "linearAgreement", report.LinearAgreement);
            writer.WriteNumber("rankingPairs", report.RankingPairs);
            WriteFinite(writer, "targetScale", report.TargetScale);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>把端到端读数写成 JSON。</summary>
    public static string ToJson(PlanProductionReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        using var buffer = new MemoryStream(capacity: 512);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", reading.Version);
            WriteNullableString(writer, "instrument", reading.Instrument);
            WriteNullableString(writer, "bundleHash", reading.BundleHash);
            writer.WriteNumber("frames", reading.Frames);
            WriteFinite(writer, "gain", reading.Gain);
            WriteFinite(writer, "baselineGain", reading.BaselineGain);
            writer.WriteNumber("gcdCount", reading.GcdCount);
            writer.WriteNumber("baselineGcdCount", reading.BaselineGcdCount);
            WriteFinite(writer, "potency", reading.Potency);
            WriteFinite(writer, "baselinePotency", reading.BaselinePotency);
            WriteFinite(writer, "dotPotency", reading.DotPotency);
            WriteFinite(writer, "baselineDotPotency", reading.BaselineDotPotency);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>读训练报告。</summary>
    public static PlanModelReport ReadReport(string json)
    {
        var root = Root(json, "report");
        return new PlanModelReport(
            GetInt(root, "version") ?? 0,
            GetString(root, "bundleHash"),
            GetString(root, "factsHash"),
            GetString(root, "mechanicsHash"),
            (PlanTrainingLoss)unchecked((byte)(GetInt(root, "loss") ?? 0)),
            GetInt(root, "examples") ?? 0,
            GetInt(root, "truncated") ?? 0,
            GetInt(root, "validationRows") ?? 0,
            GetFloat(root, "rankingAgreement") ?? float.NaN,
            GetFloat(root, "linearAgreement") ?? float.NaN,
            GetInt(root, "rankingPairs") ?? 0,
            GetFloat(root, "targetScale") ?? float.NaN);
    }

    /// <summary>读端到端读数。</summary>
    /// <remarks>
    /// **缺 <c>gain</c> 的旧文件读成 NaN，读成 0 会让凭据门把"没量过增益"当成"增益为零"**
    /// 并通过 <c>WorseThanBaseline</c> 之后的所有档。版本的拒绝交给凭据门（它先比版本号）。
    /// </remarks>
    public static PlanProductionReading ReadReading(string json)
    {
        var root = Root(json, "production reading");
        return new PlanProductionReading(
            GetInt(root, "version") ?? 0,
            GetString(root, "instrument"),
            GetString(root, "bundleHash"),
            GetInt(root, "frames") ?? 0,
            GetFloat(root, "gain") ?? double.NaN,
            GetDouble(root, "baselineGain") ?? double.NaN,
            GetInt(root, "gcdCount") ?? 0,
            GetInt(root, "baselineGcdCount") ?? 0,
            GetFloat(root, "potency") ?? float.NaN,
            GetFloat(root, "baselinePotency") ?? float.NaN,
            GetFloat(root, "dotPotency") ?? float.NaN,
            GetFloat(root, "baselineDotPotency") ?? float.NaN);
    }

    /// <summary>写一个文件（UTF-8，无 BOM）。目录必须已经存在。</summary>
    public static void Save(string json, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        File.WriteAllText(path, json, Encoding.UTF8);
    }

    private static JsonElement Root(string json, string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The plan model {what} is not readable JSON: " + exception.Message, exception);
        }

        // 这里不方便 `using` 到调用方作用域之外，所以先复制根元素再释放。
        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"The plan model {what} JSON is not an object.");
            return document.RootElement.Clone();
        }
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
            writer.WriteNull(name);
        else
            writer.WriteString(name, value);
    }

    private static void WriteFinite(Utf8JsonWriter writer, string name, float value)
    {
        if (!float.IsFinite(value))
        {
            throw new ArgumentException(
                $"the plan model evidence field '{name}' is not finite; evidence records measurements only",
                nameof(name));
        }

        writer.WriteNumber(name, value);
    }

    private static void WriteFinite(Utf8JsonWriter writer, string name, double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentException(
                $"the plan model evidence field '{name}' is not finite; evidence records measurements only",
                nameof(name));
        }

        writer.WriteNumber(name, value);
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static int? GetInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out var value)
            ? value
            : null;

    private static float? GetFloat(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetSingle(out var value)
            ? value
            : null;

    // 读双精度：`gain` 是伤害量级（几万到几十万），float 的 7 位有效数字够用但两份读数
    // 相减时会把"差 0.3 %"这种结论的精度吃掉一半。
    private static double? GetDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetDouble(out var value)
            ? value
            : null;
}

/// <summary>
/// **把一份开发产物升格成认证产物**：改声明、换身份、签凭据，全部由一次调用完成。
///
/// <para>
/// 顺序不能变：先换声明再算哈希，然后拿**新哈希**去签凭据。反过来会让凭据永远对不上
/// （那正是 <see cref="PlanModelCertificateGate"/> 的 <c>BundleMismatch</c> 档）。
/// </para>
/// <para>
/// 它<b>不做判定</b>：升格之后的接受与否仍由 <see cref="PlanModelCertificateGate.Evaluate"/> 回答。
/// 把"升格"和"批准"分成两步，是因为前者是机械变换、后者是判断——合在一起时，
/// 一次判断失败会静默退化成"那就别升格"，而读数上看不出到底卡在哪一档。
/// </para>
/// </summary>
public static class PlanModelPromotion
{
    /// <summary>认证产物的 <c>source</c> 串。进哈希，所以与开发产物的身份不同。</summary>
    public const string CertifiedSource = "certified";

    /// <summary>把产物的声明改成认证档。其余字段原样保留。</summary>
    public static PlanModelBundle ToCertified(PlanModelBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        return new PlanModelBundle(
            bundle.Version,
            bundle.CreatedUtc,
            CertifiedSource,
            bundle.DirtySnapshot,
            bundle.HiddenCount,
            bundle.Activation,
            bundle.Weights,
            bundle.Normalization,
            bundle.InputLowerBound,
            bundle.InputUpperBound,
            bundle.LabelUnit,
            bundle.ComputeBudgetMicroseconds,
            bundle.NodeBudget,
            bundle.FactsHash,
            bundle.MechanicsHash,
            bundle.GoldenTolerance,
            bundle.Golden,
            PlanModelCertification.Certified);
    }

    /// <summary>
    /// 对着**已经升格过**的产物签一份凭据。
    /// </summary>
    /// <param name="certified">升格后的产物（哈希从这里取）。</param>
    /// <param name="report">训练证据。</param>
    /// <param name="reading">端到端读数。</param>
    /// <param name="certifiedOn">环境冻结日期（<c>YYYY-MM-DD</c>）。</param>
    /// <param name="profileId">使用的机制档 id。</param>
    public static PlanModelCertificate Issue(
        PlanModelBundle certified,
        PlanModelReport report,
        PlanProductionReading reading,
        string certifiedOn,
        string? profileId)
    {
        ArgumentNullException.ThrowIfNull(certified);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentException.ThrowIfNullOrWhiteSpace(certifiedOn);

        return new PlanModelCertificate(
            PlanModelCertificate.CurrentVersion,
            certifiedOn,
            certified.Hash,
            certified.FactsHash,
            certified.MechanicsHash,
            profileId,
            report.Loss,
            report.Examples,
            report.Truncated,
            report.ValidationRows,
            report.RankingAgreement,
            report.LinearAgreement,
            reading.Frames,
            reading.Gain,
            reading.BaselineGain,
            reading.GcdCount);
    }
}
