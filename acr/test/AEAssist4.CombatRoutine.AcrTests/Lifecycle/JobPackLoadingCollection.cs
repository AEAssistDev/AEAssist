using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 会往进程级注册表里装职业包的测试（`JobPackCatalog.RegisterFromDirectory` / `RotationManager`
// 的重载链）全部放进这一个"独占"集合：装载 dll 会改 `JobPackRegistry` 与
// `PackageAssemblyLoadContext.HostSharedAssemblies` 这两份进程静态，而并行的重放测试恰好经
// `JobPackRegistry` 取量谱模型。两者撞上时读数会漂移——`ProcScriptDerivationTests` 的
// `OffReproducesThePreP2Summary` 就从 5349 变成 5343（不是判据变化，是跑在了另一份注册表状态上）。
//
// `DisableParallelization = true` 让这个集合与**其余所有集合**串行；只管集合内部的顺序不够，
// 撞的就是集合外的人。`CoreLogger` 的 Dalamud 双写目标也归这里：`ProductionAcceptanceTests`
// 与 `SimulatorBardScenarioTests` 会替换它，替换期间不许别的集合跑。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class JobPackLoadingCollection
{
    public const string Name = "JobPack loading";
}
