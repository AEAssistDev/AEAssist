using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 碰 `JobPackRegistry` 的测试放这一个集合，且**不与别的集合并行**。
//
// `JobPackRegistry` 是进程级的：`JobPackCatalogTests` 会把 HostTestKit 整个程序集当成
// `<目录名>.jobpack.dll` 装载，扫描到几个 `IJobPack` 就注册几个——其中 `GaugeBoundsJobPack`
// 占的正是 `JobId.Bard` / `JobGaugeKind.Bard`。`JobGaugeMappingTests` 同时也在按职业遍历
// 21 个量谱，两条并行时"Bard 归谁"取决于赛跑：撞上就报 `TryBuild(Bard)` 失败（Bard 落到
// `GaugeBoundsJobPack` 那个只答钳位的 Client 上），而两条单独跑都绿。
//
// `DisableParallelization = true` 让这个集合与其余所有集合串行：只把它们排进同一个集合还不够，
// 撞的就是集合外的人。测试之间要共享"注册表里有谁"，只能靠这一条保证。
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class JobPackRegistryCollection
{
    public const string Name = "Job pack registry";
}
