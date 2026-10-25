
namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `ogcd-loss` 的一条 boss 读数：一个 boss × 目标数跑一场默认臂之后的 `SecondOgcd` 报告，
/// 外加同一场的提交计数与目标值（只作上下文，不参与判定）。
/// </summary>
internal sealed class OgcdLossRow
{
    /// <summary>boss 轴 id（`Schedules/*.json` 的 id，顺序 = 命令行给定顺序）。</summary>
    internal required string Boss { get; init; }

    /// <summary>这一场的目标数（1 或 2）。</summary>
    internal required int TargetCount { get; init; }

    /// <summary>推演时长（毫秒，与 `eval --schedule=<boss>` 同一条推算）。</summary>
    internal required long DurationMs { get; init; }

    /// <summary>这一场的 GCD 成功提交数（上下文）。</summary>
    internal required int GcdSubmissions { get; init; }

    /// <summary>这一场的 oGCD 成功提交数（上下文）。</summary>
    internal required int OgcdSubmissions { get; init; }

    /// <summary>这一场的目标值 `ExpectedDamage + PartyBuffDamage`（上下文）。</summary>
    internal required double ObjectiveValue { get; init; }

    /// <summary>策略给出的只读 `SecondOgcd` 报告。</summary>
    internal required BardOgcdCommitReport Report { get; init; }
}
