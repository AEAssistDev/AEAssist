namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一份认证产物的凭据**：把"这份产物被授权当生产估值来源"这句话落成一条可核对的事实。
///
/// <para>
/// 计划 §7b.1 把 W4 分成 <c>W4-dev</c> 与 <c>W4-cert</c> 两层，§7b 的退出判据末句要求
/// "dev 与 cert 的报告、目录、hash 和主张分开"。前三条（报告、目录、hash）都是文件布局，
/// 只有"主张"需要一条机制：**认证必须能被别人核对，而不是产物自己说自己认证过**。
/// </para>
/// <para>
/// 所以 <see cref="PlanModelCertification.Certified"/> 这个字段单独出现时不构成主张——
/// 它只是"我声称"。主张由本类型承载：它记下被认证的那份 bundle 的哈希、它所在的
/// 事实表与机制表身份、冻结日期，以及做这个决定时看到的**两组读数**
/// （离线排序一致率、生产场景端到端威力）。三者对不上就叫骗。
/// </para>
/// <para>
/// <b>它挡得住什么、挡不住什么。</b>挡得住：拿一份 dev 产物把 JSON 里的
/// <c>certification</c> 从 0 改成 1（那会改变产物哈希，于是旧凭据立刻对不上）、
/// 拿一份在这个环境上没采过样的产物、拿一份没跑过端到端评估的产物。
/// 挡不住：有人手工再写一份与改后产物一致的凭据——那需要同时改两个文件、编一组读数
/// 并在评审里写下冻结日期，属于**刻意伪造**而不是"忘了"。本仓没有签名密钥，
/// 能做到的上限就是让伪造从"改一个字节"变成"编造一份记录"。
/// </para>
/// <para>
/// <b>它是载体不是判据</b>（同 <see cref="PlanModelBundle"/> 的分工）：本类型只保存字段，
/// 一致性判定在 <see cref="PlanModelCertificateGate"/>。
/// </para>
/// </summary>
public sealed class PlanModelCertificate
{
    /// <summary>凭据格式版本。字段含义变化时加一；版本不符一律视为对不上。</summary>
    public const int CurrentVersion = 1;

    /// <summary>按字段原样构造。**不做任何校验**（见类注释）。</summary>
    /// <param name="version">凭据格式版本。</param>
    /// <param name="certifiedOn">环境冻结日期（<c>YYYY-MM-DD</c>），由签发者给定。</param>
    /// <param name="bundleHash">被认证的产物内容哈希。</param>
    /// <param name="factsHash">签发时的事实表哈希。</param>
    /// <param name="mechanicsHash">签发时的机制表哈希。</param>
    /// <param name="profileId">使用的机制档 id（空串表示没有档）。</param>
    /// <param name="loss">产出这份权重的损失臂。</param>
    /// <param name="examples">参与训练的完整回报样本数。</param>
    /// <param name="truncated">同一批采集里被截断的样本数。</param>
    /// <param name="validationRows">留出验证行数。</param>
    /// <param name="rankingAgreement">被认证模型在留出集上的排序一致率。</param>
    /// <param name="linearAgreement">线性对照臂在同一批留出集上的排序一致率。</param>
    /// <param name="productionFrames">端到端生产场景的帧数；0 表示没测。</param>
    /// <param name="productionPotency">端到端生产场景的总威力。</param>
    /// <param name="baselinePotency">同一场景下**闭式估值基线**的总威力。</param>
    /// <param name="productionGcdCount">端到端生产场景的 GCD 数。</param>
    public PlanModelCertificate(
        int version,
        string? certifiedOn,
        string? bundleHash,
        string? factsHash,
        string? mechanicsHash,
        string? profileId,
        PlanTrainingLoss loss,
        int examples,
        int truncated,
        int validationRows,
        float rankingAgreement,
        float linearAgreement,
        int productionFrames,
        float productionPotency,
        float baselinePotency,
        int productionGcdCount)
    {
        Version = version;
        CertifiedOn = certifiedOn;
        BundleHash = bundleHash;
        FactsHash = factsHash;
        MechanicsHash = mechanicsHash;
        ProfileId = profileId;
        Loss = loss;
        Examples = examples;
        Truncated = truncated;
        ValidationRows = validationRows;
        RankingAgreement = rankingAgreement;
        LinearAgreement = linearAgreement;
        ProductionFrames = productionFrames;
        ProductionPotency = productionPotency;
        BaselinePotency = baselinePotency;
        ProductionGcdCount = productionGcdCount;
    }

    /// <summary>凭据格式版本。</summary>
    public int Version { get; }

    /// <summary>环境冻结日期。认证的意义就是"对着哪一天的世界签的"。</summary>
    public string? CertifiedOn { get; }

    /// <summary>被认证的产物内容哈希（与 <see cref="PlanModelBundle.Hash"/> 比）。</summary>
    public string? BundleHash { get; }

    /// <summary>签发时的事实表哈希。</summary>
    public string? FactsHash { get; }

    /// <summary>签发时的机制表哈希。</summary>
    public string? MechanicsHash { get; }

    /// <summary>使用的机制档 id。</summary>
    public string? ProfileId { get; }

    /// <summary>产出这份权重的损失臂。</summary>
    public PlanTrainingLoss Loss { get; }

    /// <summary>完整回报样本数。</summary>
    public int Examples { get; }

    /// <summary>被截断的样本数（它们不进训练，但必须在凭据里可数）。</summary>
    public int Truncated { get; }

    /// <summary>留出验证行数。</summary>
    public int ValidationRows { get; }

    /// <summary>被认证模型在留出集上的排序一致率。</summary>
    public float RankingAgreement { get; }

    /// <summary>线性对照臂在同一批留出集上的排序一致率。</summary>
    public float LinearAgreement { get; }

    /// <summary>端到端生产场景的帧数；<c>0</c> 表示**没测**。</summary>
    public int ProductionFrames { get; }

    /// <summary>端到端生产场景的总威力。</summary>
    public float ProductionPotency { get; }

    /// <summary>同一场景下闭式估值基线的总威力。</summary>
    public float BaselinePotency { get; }

    /// <summary>端到端生产场景的 GCD 数。</summary>
    public int ProductionGcdCount { get; }

    /// <summary>一行可读摘要，供 CLI 与测试共用。</summary>
    public string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"certified-on={CertifiedOn ?? "<null>"} bundle={BundleHash ?? "<null>"} "
        + $"examples={Examples} truncated={Truncated} validation={ValidationRows} loss={Loss} "
        + $"ranking={RankingAgreement:G4} linear={LinearAgreement:G4} "
        + $"production={ProductionPotency:G6}/{BaselinePotency:G6} "
        + $"frames={ProductionFrames} gcd={ProductionGcdCount}");
}
