namespace AEAssist4.Simulation;

/// <summary>
/// profile 里的一条依据。**证据有类别**：真机探针、仓库代码、外部资料、owner 裁决、缓存日志复核——五者的可信度不同，
/// 下游（训练报告、校准清单）要能按类别筛，而不是把"网上抄的"和"真机测的"混成一句话。
/// </summary>
/// <param name="Kind">`probe`（真机 WORLD 探针）/ `code`（本仓库代码）/ `external`（外部资料，仅为假设）/
/// `owner`（项目 owner 的机制裁决，约束力高于 external）/ `log`（缓存日志复核，样本数写在 reference 的 `n=` 里）。</param>
/// <param name="Reference">可追溯的引用：`docs/world-probe.md`、`文件:行号`、URL，或缓存路径 + `n=<样本数>`。</param>
/// <param name="Claim">这条依据支撑的具体主张（一句话，可核对）；`owner` 的 claim 必须以 `owner:` 开头。</param>
public sealed record MechanicsEvidence(string Kind, string Reference, string Claim);
