using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 访问进程级 `JobPackRegistry` 的独占测试集合（`DisableParallelization = true` 禁止与所有集合并行）。
// 避免 `JobPackCatalogTests` 扫描注册合成包与 `JobGaugeMappingTests` 遍历 21 个职业量谱并发竞争。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class JobPackRegistryCollection
{
    public const string Name = "Job pack registry";
}
