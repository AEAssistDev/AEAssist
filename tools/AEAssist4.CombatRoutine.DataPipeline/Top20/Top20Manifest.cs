namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// `brd-top20-manifest` v1 的根：一份离线冻结清单。它记录「哪些 parse 被纳入、每个值来自哪、哪些值不知道、
/// 哪些候选被排除、report/player 怎么聚类、dev 内怎么切分、各道门禁的判定」。它是审计产物，
/// 不是训练输入——训练读数必须能指回这里的 `parseId` 与 `environmentHash`。
/// </summary>
public sealed record Top20Manifest(
    string Schema,
    int Version,
    string GeneratedOn,
    Top20Generator Generator,
    Top20SourceSection Source,
    IReadOnlyList<Top20SetSection> Sets,
    IReadOnlyList<Top20ManifestRow> Rows,
    IReadOnlyList<Top20Exclusion> Exclusions,
    Top20ClusterSection Clusters,
    Top20SplitSection Splits,
    IReadOnlyList<Top20Gate> Gates,
    Top20Counts Counts,
    Top20Boundary Boundary,
    string DatasetHash);

/// <summary>产出者身份：只记程序集名与子命令，不记机器路径（报告要能脱离本机复查）。</summary>
public sealed record Top20Generator(string Assembly, string Command);

/// <summary>来源段：语料根、源码快照（commit + 工作区状态）、被消费文件的 SHA256、以及没被任何参考集用到的缓存。</summary>
public sealed record Top20SourceSection(
    string CorpusRoot,
    Top20DeclaredText SourceCommit,
    string SourceWorktree,
    IReadOnlyList<Top20SourceFile> Files,
    int CacheDirectories,
    IReadOnlyList<Top20IncompleteCache> IncompleteCacheDirectories,
    IReadOnlyList<Top20UnusedCache> UnusedCacheKeys);

/// <summary>一个被读取的文件：相对语料根的路径、字节数、SHA256。`.token.json` 永不进入这个清单。</summary>
public sealed record Top20SourceFile(string Path, long Bytes, string Sha256);

/// <summary>有 `meta.json` 但缺 `events.jsonl` / `actors.json` 的缓存目录——缺件必须点名，不能静默跳过。</summary>
public sealed record Top20IncompleteCache(string Path, IReadOnlyList<string> Missing);

/// <summary>语料里存在、但没有被任何参考集引用的缓存键；列出它是为了让「候选全集」可复核。</summary>
public sealed record Top20UnusedCache(string Report, int FightId, IReadOnlyList<string> Paths);

/// <summary>一个参考集（一套 20 份 parse）的身份声明与纳入计数。</summary>
public sealed record Top20SetSection(
    string Set,
    string Fight,
    string ReferenceFile,
    int SequencesSeen,
    int RowsIncluded,
    int RowsExcluded,
    int IndependentReports,
    Top20DeclaredInt Encounter,
    Top20DeclaredInt Zone,
    Top20DeclaredText Patch);

/// <summary>声明型整数（encounter / zone）：`knownness` 为 declared 时必须带 `source`，为 unknown 时必须带 `reason`。</summary>
public sealed record Top20DeclaredInt(string Knownness, int? Value, string? Source, string? Reason);

/// <summary>声明型文本（patch / 源码 commit）：语义同上。</summary>
public sealed record Top20DeclaredText(string Knownness, string? Value, string? Source, string? Reason);

/// <summary>一个候选 parse 被排除的理由。排除行的 `detail` 必须写清证据（例如命中率、缺失文件）。</summary>
public sealed record Top20Exclusion(
    string ParseId,
    string Set,
    int Rank,
    string Report,
    int FightId,
    string Reason,
    string Detail);

/// <summary>聚类段：report 是外层簇；同一 report 的多个 actor 不是多份独立样本；玩家名只按声明分组。</summary>
public sealed record Top20ClusterSection(
    IReadOnlyList<Top20ReportCluster> Reports,
    IReadOnlyList<Top20PlayerCluster> Players,
    Top20ClusterFloor Floor);

/// <summary>一个 report 簇：覆盖哪些 set / fight、包含几行。</summary>
public sealed record Top20ReportCluster(string Id, int Rows, IReadOnlyList<string> Sets, IReadOnlyList<string> Fights);

/// <summary>一个玩家簇：只按参考序列声明的名字合并，`knownness` 说明证据强度（名字可能重名）。</summary>
public sealed record Top20PlayerCluster(string Id, int Rows, string Knownness, IReadOnlyList<string> Reports);

/// <summary>最低独立簇数这一维必须先冻结再判定；本清单只报 UNTESTED 与原因，不自行发明阈值。</summary>
public sealed record Top20ClusterFloor(string Status, int? MinimumRequired, string Detail);

/// <summary>切分段：dev 内按 report 切 train/validation/calibration，报告级不跨 split；封存集不可用。</summary>
public sealed record Top20SplitSection(
    string Rule,
    int Modulus,
    bool SealedAvailable,
    IReadOnlyList<Top20SplitAssignment> Assignments,
    IReadOnlyList<Top20SplitCount> RowsBySplit,
    IReadOnlyList<Top20SplitCoverage> CoverageBySet,
    IReadOnlyList<string> Leakage);

/// <summary>一个 report 的切分结果：桶号与 split，可逐条复核。</summary>
public sealed record Top20SplitAssignment(string Report, int Bucket, string Split);

/// <summary>一个 split 的行数。</summary>
public sealed record Top20SplitCount(string Split, int Rows);

/// <summary>一个 set 在各 split 的行数——「unseen report / player / 环境族」要分开报覆盖。</summary>
public sealed record Top20SplitCoverage(string Set, int Train, int Validation, int Calibration);

/// <summary>一道门禁：`status` 取 PASS / FAIL / UNTESTED / NOT-APPLICABLE；`required` 为真时非 PASS 即退出码 1。</summary>
public sealed record Top20Gate(string Id, bool Required, string Status, string Detail);

/// <summary>汇总计数：候选、纳入、排除、report 簇、player 簇。</summary>
public sealed record Top20Counts(
    int SequencesSeen,
    int RowsIncluded,
    int RowsExcluded,
    int ReportClusters,
    int PlayerClusters);

/// <summary>离线边界声明：本命令零网络、零凭据、不写语料；读取的文件种类是封闭清单。</summary>
public sealed record Top20Boundary(
    string NetworkAccess,
    string CredentialsRead,
    string CorpusWrites,
    IReadOnlyList<string> ReadFileKinds);

/// <summary>门禁状态的四个取值。只有 PASS 能当通过；UNTESTED 表示证据缺失，NOT-APPLICABLE 只能来自冻结的适用性规则。</summary>
public static class Top20GateStatus
{
    /// <summary>声明的检查通过。</summary>
    public const string Pass = "PASS";

    /// <summary>声明的检查失败。</summary>
    public const string Fail = "FAIL";

    /// <summary>检查可定义但证据/阈值尚未冻结，不能当通过。</summary>
    public const string Untested = "UNTESTED";

    /// <summary>冻结的适用性规则判定本清单不适用该检查。</summary>
    public const string NotApplicable = "NOT-APPLICABLE";
}

/// <summary>knownness 的取值：已知、仅按声明已知、部分已知、未知。未知一律不填数值。</summary>
public static class Top20Knownness
{
    /// <summary>缓存/事件里直接读到。</summary>
    public const string Known = "known";

    /// <summary>只由 schedule / 参考集声明，未在原始缓存中复核。</summary>
    public const string Declared = "declared";

    /// <summary>只有一部分证据。</summary>
    public const string Partial = "partial";

    /// <summary>没有证据；必须带 reason，且不得携带数值。</summary>
    public const string Unknown = "unknown";
}
