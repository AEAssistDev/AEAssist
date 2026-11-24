namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个集里的一场：来源标签（集名 / 探针 / 场景名）加这一场的账本。
/// 副本数 &gt; 1 时放的是同一场的 N 份账本（episode 副本，或 fflogs 集里同一份 parse）；逐位相同与否由调用方核对。
/// 三个标签是读数的一部分——丢了它们，两个命令的读数就没法并排看。
/// </summary>
internal sealed record InventorySetGroup(
    string Set,
    string Probe,
    string Scenario,
    List<WindowInventoryLedger> Ledgers);
