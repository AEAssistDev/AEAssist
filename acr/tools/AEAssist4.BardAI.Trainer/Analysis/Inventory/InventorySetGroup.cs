namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个集里的一场：来源标签（集名 / 探针 / 场景名）加这一场的账本。
///
/// <para>
/// 副本数 &gt; 1 时这里放的是同一场的 N 份账本（episode 副本，或 fflogs 集里同一份 parse ——
/// 后者现在每份 parse 只放一份账本，重放本身就确定性）。逐位相同与否由调用方核对，
/// 这里只负责把口径一起搬过去：<c>Set</c> / <c>Probe</c> / <c>Scenario</c> 是读数的一部分，
/// 丢了它们，两个命令的读数就没法并排看。
/// </para>
/// </summary>
internal sealed record InventorySetGroup(
    string Set,
    string Probe,
    string Scenario,
    List<WindowInventoryLedger> Ledgers);
