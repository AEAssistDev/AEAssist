using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 内置职业的双向查询、切换与世界间的量谱隔离。
public sealed class JobCatalogTests
{
    [Fact]
    public void EveryCombatJobResolvesByBothKeys()
    {
        var kinds = Enum.GetValues<JobGaugeKind>();
        Assert.Equal(kinds.Order(), JobCatalog.All.Select(job => job.GaugeKind).Order());
        foreach (var kind in kinds)
        {
            var job = Enum.Parse<JobId>(kind.ToString());
            Assert.True(JobCatalog.Has(job));
            var definition = JobCatalog.For(job);
            Assert.NotNull(definition);
            Assert.Equal(job, definition.Job);
            Assert.Equal(kind, definition.GaugeKind);
            Assert.Same(definition, JobCatalog.ForGauge(kind));
            Assert.Contains(definition, JobCatalog.All);
            Assert.Equal(kind, definition.World.CreateGaugeModel().Kind);
        }
    }

    [Fact]
    public void UnknownKeysDoNotResolve()
    {
        Assert.False(JobCatalog.Has(JobId.Pugilist));
        Assert.Null(JobCatalog.For(JobId.Pugilist));
        Assert.Null(JobCatalog.For((JobId)240));
        Assert.Null(JobCatalog.ForGauge((JobGaugeKind)240));
    }

    [Fact]
    public void SwitchingJobsRebuildsTheGaugeModel()
    {
        var world = new SimulatedCombatWorld();
        Assert.True(world.TryReadGauge(out var before));
        Assert.NotNull(before.Bard);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Machinist });
        Assert.True(world.TryReadGauge(out var after));
        Assert.Equal(JobGaugeKind.Machinist, after.Kind);
        Assert.NotNull(after.Machinist);
        Assert.Null(after.Bard);
        Assert.False(world.TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out _));
    }

    [Fact]
    public void SwitchingToABaseClassClearsOnlyTheCurrentWorld()
    {
        var world = new SimulatedCombatWorld();
        var other = new SimulatedCombatWorld();
        Assert.True(world.TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out _));
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Pugilist });
        Assert.True(world.TryReadGauge(out var empty));
        Assert.Null(empty.Bard);
        Assert.False(world.TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out _));
        Assert.True(other.TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out _));
        world.Reset();
        Assert.True(world.TryReadGaugeField(SimulatedGaugeFieldId.Repertoire, out _));
    }
}
