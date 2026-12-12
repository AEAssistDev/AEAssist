using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 动全进程状态的测试共用的独占集合：换 `CoreLogger` 的 Dalamud 双写目标与往 `JobCatalog`
// 加载 ACR 包与读写职业事实撞的是同一批进程静态，分成两个集合时两族仍会互相穿插。
// 只写 `[Collection("名字")]` 而没有 `CollectionDefinition` 时 xUnit 给的是可并行的默认集合，
// 并行的类换掉 sink 后，录到的日志会流进别人的录制器。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CoreLoggerSinkCollection
{
    public const string Name = "CoreLogger Dalamud sink";
}
