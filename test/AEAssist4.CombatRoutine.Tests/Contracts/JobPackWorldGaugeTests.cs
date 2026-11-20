using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.HostTestKit;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `SetPlayer` 换的是"世界现在是谁在打"，量谱模型必须同一批换掉：只换时间口径会留下
// "机工玩家 + 诗人量谱"的世界——`TryReadGauge` 仍报 `Kind=Bard`，而没注册包的新职业还会被
// 上一个职业的模型继续回答字段。这两条都是"世界不认识职业"这条不变量的反面。
//
// 归 `JobPackRegistryCollection`：装的是进程级注册表里的合成包，扫完/测完都要复位。
[Collection(JobPackRegistryCollection.Name)]
public sealed class JobPackWorldGaugeTests : IDisposable
{
    public void Dispose() => JobPackRegistry.Clear();

    // 换到一个有包（合成包 = Pugilist/Monk）的职业：量谱模型跟着换，载荷种类不再是默认的诗人。
    [Fact]
    public void SwitchingToAJobWithAPackRebuildsTheGaugeModel()
    {
        JobPackRegistry.Register(new TestJobPack());
        var world = new SimulatedCombatWorld();

        // 默认玩家是诗人，宿主这边没有诗人包，所以一开始没有模型管得着这份载荷。
        Assert.True(world.TryReadGauge(out var before));
        Assert.Null(before.Bard);

        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Pugilist });

        Assert.True(world.TryReadGauge(out var after));
        Assert.Equal(JobGaugeKind.Monk, after.Kind);
    }

    // 换到一个没有包的职业：量谱必须回到"没人管"，不能继续由上一个职业的模型回答字段。
    [Fact]
    public void SwitchingToAJobWithoutAPackLeavesTheGaugeEmpty()
    {
        JobPackRegistry.Register(new TestJobPack());
        var world = new SimulatedCombatWorld();
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Pugilist });
        Assert.True(world.TryReadGauge(out var withPack));
        Assert.Equal(JobGaugeKind.Monk, withPack.Kind);

        world.SetPlayer(SimulatedPlayer.Default);

        Assert.True(world.TryReadGauge(out var withoutPack));
        Assert.Null(withoutPack.Bard);
        // 上一个职业的模型还在的话，这里会拿僧量谱回答诗人的字段。
        Assert.False(world.TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out _));
    }
}
