using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 修改进程级静态状态（`CoreLogger.SetDalamudLog`、`JobPackRegistry`、`PackageAssemblyLoadContext`）的独占测试集合。
// 必须声明 `CollectionDefinition(DisableParallelization = true)` 才能禁止与其他集合并行，避免测试相互污染。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CoreLoggerSinkCollection
{
    public const string Name = "CoreLogger Dalamud sink";
}
