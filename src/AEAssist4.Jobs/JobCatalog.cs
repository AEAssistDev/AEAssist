using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs;

/// <summary>宿主内置的职业事实。两种查找共享同一份定义，不随策略加载或卸载而变化。</summary>
public static class JobCatalog
{
    /// <summary>全部内置职业，按名称排列。</summary>
    public static IReadOnlyList<IJobDefinition> All { get; } = Array.AsReadOnly<IJobDefinition>(
    [
        new Astrologian.AstrologianJobDefinition(),
        new Bard.BardJobDefinition(),
        new Beastmaster.BeastmasterJobDefinition(),
        new BlackMage.BlackMageJobDefinition(),
        new BlueMage.BlueMageJobDefinition(),
        new Dancer.DancerJobDefinition(),
        new DarkKnight.DarkKnightJobDefinition(),
        new Dragoon.DragoonJobDefinition(),
        new Gunbreaker.GunbreakerJobDefinition(),
        new Machinist.MachinistJobDefinition(),
        new Monk.MonkJobDefinition(),
        new Ninja.NinjaJobDefinition(),
        new Paladin.PaladinJobDefinition(),
        new Pictomancer.PictomancerJobDefinition(),
        new Reaper.ReaperJobDefinition(),
        new RedMage.RedMageJobDefinition(),
        new Sage.SageJobDefinition(),
        new Samurai.SamuraiJobDefinition(),
        new Scholar.ScholarJobDefinition(),
        new Summoner.SummonerJobDefinition(),
        new Viper.ViperJobDefinition(),
        new Warrior.WarriorJobDefinition(),
        new WhiteMage.WhiteMageJobDefinition(),
    ]);

    private static readonly IJobDefinition?[] ByJob = Index(job => (int)job.Job);
    private static readonly IJobDefinition?[] ByGauge = Index(job => (int)job.GaugeKind);

    /// <summary>按游戏职业查询，未支持的职业返回 null。</summary>
    public static IJobDefinition? For(JobId job) => (uint)job < ByJob.Length ? ByJob[(int)job] : null;

    /// <summary>是否有该职业的内置定义。</summary>
    public static bool Has(JobId job) => For(job) is not null;

    /// <summary>按量谱类型查询，未知类型返回 null。</summary>
    public static IJobDefinition? ForGauge(JobGaugeKind kind) => (uint)kind < ByGauge.Length ? ByGauge[(int)kind] : null;

    private static IJobDefinition?[] Index(Func<IJobDefinition, int> key)
    {
        var entries = new IJobDefinition?[All.Max(key) + 1];
        foreach (var job in All)
        {
            var index = key(job);
            if (entries[index] is { } other)
                throw new InvalidOperationException($"Duplicate job index {index}: {other.Id}, {job.Id}");
            entries[index] = job;
        }
        return entries;
    }
}
