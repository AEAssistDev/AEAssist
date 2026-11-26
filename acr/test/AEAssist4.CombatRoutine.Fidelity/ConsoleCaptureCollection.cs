using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// 「换掉进程级 `Console.Out` / `Console.Error` / 凭据环境变量」这一族测试的独占集合。
//
// 为什么必须有这个定义类：`[Collection("...")]` 只写字符串时 xUnit 仍会建集合，但**没有
// `CollectionDefinition`**，`DisableParallelization` 就取默认值 false——集合照样与别人并行。
//
// 实测症状（2026-11-26，40 次全量单跑里 3 次红）：
// A 类存下 `E0` 并把 `Console.Error` 换成自己的 `StringWriter`，B 类接着存下**A 的 writer**
// 再换成自己的；A 的 `finally` 还原 `E0`，B 的 `finally` 却把**已经 Dispose 的 A writer**
// 还原进 `Console.Error`。之后任何一次 `Console.Error.WriteLine` 都抛
// `System.ObjectDisposedException: Cannot write to a closed TextWriter.`，而恰好此时在跑的是
// 别的类（`SearchSpaceTests` / `PartyBuffsTests` / `FidelityGateTests` / `AxesConsensusTests`
// 都见过），于是红在完全无关的用例上；反过来也会把别人的 stderr 写进某个 capture，
// 让 `Assert.DoesNotContain` 或 `Assert.Contains` 被污染。这类红只在机器空闲、执行顺序变化时出现。
//
// `DisableParallelization = true` 的含义是「本集合不与任何其它集合并行」，所以这里是
// 进程级输出重定向的独占区。碰 `Console.SetOut/SetError/SetIn` 或
// `Environment.SetEnvironmentVariable` 的测试请一律挂进这个集合。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleCaptureCollection
{
    public const string Name = "Process console capture";
}
