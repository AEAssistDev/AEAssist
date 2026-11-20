using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// "换掉进程级 `CoreLogger` 的 Dalamud 双写目标"与"往进程级注册表里装职业包"这两族测试的
// 共用独占集合。
//
// 为什么两者合成一个：撞的是同一批进程静态——`CoreLogger` 的 Dalamud 双写目标、
// `JobPackRegistry`、`PackageAssemblyLoadContext.HostSharedAssemblies`。分成两个
// `DisableParallelization` 集合时，它们的先后由调度器决定，而"我在换 sink 时别人在装包"
// 与"我在装包时别人在读日志"是同一种故障；合成一个才不会留下两个独占区互相穿插的缝。
//
// 为什么必须有 `CollectionDefinition`：只写 `[Collection("名字")]` 时 xUnit 会给一个默认
// （可并行）的集合，`DisableParallelization` 是 false。之前的偶发（`WorldProbeBardLinesTests`
// 的 `Assert.Single()` 空集合，只在机器重载时出现）就是这个默认值造成的：
// `CoreLogger.SetDalamudLog` 被并行的类换掉，录到的日志流进了别人的录制器。
//
// `DisableParallelization = true` 的含义是"本集合不与任何其它集合并行"，所以这也是 ACR 半边
// 唯一允许改动全进程状态的地方：
//   * 换 sink：`SimulatorBardScenarioTests`、`OverlaySimulatorWiringTests`、
//     `OverlayHotkeyInvocationTests`、`WorldProbeBardLinesTests`、`MachinistCombatRunTests`；
//   * 装包：`ProductionAcceptanceTests`、`PackageSessionTests`（`ProcScriptDerivationTests`
//     的读数会随注册表状态漂 5349 → 5343，所以它们也不许与其并行的重放测试同时跑）。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CoreLoggerSinkCollection
{
    public const string Name = "CoreLogger Dalamud sink";
}
