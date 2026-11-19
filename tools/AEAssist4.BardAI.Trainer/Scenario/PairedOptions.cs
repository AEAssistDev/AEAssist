namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>
/// `eval scenario` 里配对模式的开关集合：两侧装配从哪来、报告写到哪、允不允许自比。
///
/// <para>
/// 它是 <see cref="ScenarioEvalCommand.SplitArgs"/> 的产物：这些开关在交给
/// <see cref="CliOptions.Parse"/> 之前就被吃掉，否则会被当成未知开关拒掉
/// （`CliOptions` 只认自己那张表）。
/// </para>
/// </summary>
internal sealed class PairedRequest
{
    /// <summary>`--snapshot-out=`：把当前装配导出成快照后退出（不跑）。</summary>
    public string? SnapshotPath { get; set; }

    /// <summary>`--paired=a,b` 的第一项，或 `--baseline=`。</summary>
    public string? BaselinePath { get; set; }

    /// <summary>`--paired=a,b` 的第二项；缺省 = 当前出厂装配。</summary>
    public string? CandidatePath { get; set; }

    /// <summary>`--paired-out=`：报告路径。</summary>
    public string? OutputPath { get; set; }

    /// <summary>`--paired-allow-same`：允许两侧同指纹（只用于自检确定性）。</summary>
    public bool AllowSame { get; set; }

    /// <summary>是否真的请求了配对模式。</summary>
    public bool Requested => SnapshotPath is not null || BaselinePath is not null || CandidatePath is not null;

    /// <summary>逐项校验：互相矛盾的组合一律拒掉，不猜意图。</summary>
    public void Validate()
    {
        if (SnapshotPath is not null && (BaselinePath is not null || CandidatePath is not null))
        {
            throw new ArgumentException(
                "--snapshot-out only exports the current assembly; do not combine it with --paired or --baseline.");
        }

        if (AllowSame && SnapshotPath is not null)
            throw new ArgumentException("--paired-allow-same only applies to a paired run.");

        if (SnapshotPath is null && BaselinePath is null && CandidatePath is null)
            throw new ArgumentException("paired mode needs --paired=<base>,<cand>, --baseline=<file> or --snapshot-out=<file>.");
    }
}

/// <summary>
/// 配对模式准备的产物：两侧装配 + 报告路径 + 是否只是导出快照。
///
/// <para>
/// `ScenarioEvalCommand` 先 <see cref="PairedScenarioCommand.Prepare"/>（不碰世界与数据），
/// 装配与指纹都对上了才允许往下走：指纹守卫不允许藏在"跑完才发现"里。
/// </para>
/// </summary>
/// <param name="SnapshotOnly">只导出了快照，不跑。</param>
/// <param name="Baseline">基线装配。</param>
/// <param name="Candidate">候选装配。</param>
/// <param name="OutputPath">报告路径（相对路径按仓库根解析）。</param>
/// <param name="AllowSame">两侧同指纹也放行（自检确定性用）。</param>
internal sealed record PairedPlan(
    bool SnapshotOnly,
    PolicyAssembly Baseline,
    PolicyAssembly Candidate,
    string OutputPath,
    bool AllowSame);
