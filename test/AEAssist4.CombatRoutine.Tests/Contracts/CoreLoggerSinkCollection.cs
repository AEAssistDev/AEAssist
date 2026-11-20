using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// "换掉进程级 `CoreLogger` 的 Dalamud 双写目标"这一族测试的独占集合。
//
// 为什么必须有这个定义类：`[Collection("...")]` 只写字符串时，xUnit 仍会建一个集合，
// 但**没有任何 `CollectionDefinition`**，于是 `DisableParallelization` 取默认值 false——
// 这个集合会与其它集合并行跑。而这些类换的是进程级静态 sink（`CoreLogger.SetDalamudLog`），
// 一旦与别人并行，"我录到的日志"就可能是别人写入的、或者我写进了别人的录制器，
// 症状是 `Assert.Single()` 拿到空集合。它只在机器重载、执行顺序变化时出现。
//
// `DisableParallelization = true` 的含义是"本集合不与任何其它集合并行"——所以这里既是
// 日志 sink 的独占区，也是职业包装载（`JobPackRegistry` / `PackageAssemblyLoadContext`
// 两份进程静态）的独占区：两件事都是"改了全进程状态"，不能同时发生，也不需要分成两个集合
// （分成两个时它们彼此的先后由调度器决定，而它们撞的其实是同一批进程静态）。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CoreLoggerSinkCollection
{
    public const string Name = "CoreLogger Dalamud sink";
}
