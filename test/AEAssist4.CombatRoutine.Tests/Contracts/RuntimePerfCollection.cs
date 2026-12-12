using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 性能门禁会清空共享缓存并触发 GC，不能与其他测试并行。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RuntimePerfCollection
{
    public const string Name = "Runtime performance";
}
