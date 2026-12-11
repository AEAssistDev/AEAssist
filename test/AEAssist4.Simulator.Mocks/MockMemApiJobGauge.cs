using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;

namespace AEAssist4.Simulator.DalamudMock;

// `IMemApiJobGauge` 模拟实现：返回模拟世界当前的单份量谱，其余职业返回 `default`（真实 `MemApiJobGauge` 依赖 `MockJobGauges`，不可构造）。
public sealed class MockMemApiJobGauge(SimulatedCombatWorld world) : IMemApiJobGauge
{
    private bool TryGet(JobGaugeKind kind, out JobGaugePayload gauge)
    {
        if (world.TryReadGauge(out gauge) && gauge.Kind == kind && gauge.SchemaVersion == 1)
            return true;

        gauge = default;
        return false;
    }

    public PaladinGauge Paladin => TryGet(JobGaugeKind.Paladin, out var g) ? g.Paladin ?? default : default;
    public WarriorGauge Warrior => TryGet(JobGaugeKind.Warrior, out var g) ? g.Warrior ?? default : default;
    public DarkKnightGauge DarkKnight => TryGet(JobGaugeKind.DarkKnight, out var g) ? g.DarkKnight ?? default : default;
    public GunbreakerGauge Gunbreaker => TryGet(JobGaugeKind.Gunbreaker, out var g) ? g.Gunbreaker ?? default : default;
    public MonkGauge Monk => TryGet(JobGaugeKind.Monk, out var g) ? g.Monk ?? default : default;
    public DragoonGauge Dragoon => TryGet(JobGaugeKind.Dragoon, out var g) ? g.Dragoon ?? default : default;
    public NinjaGauge Ninja => TryGet(JobGaugeKind.Ninja, out var g) ? g.Ninja ?? default : default;
    public SamuraiGauge Samurai => TryGet(JobGaugeKind.Samurai, out var g) ? g.Samurai ?? default : default;
    public ReaperGauge Reaper => TryGet(JobGaugeKind.Reaper, out var g) ? g.Reaper ?? default : default;
    public ViperGauge Viper => TryGet(JobGaugeKind.Viper, out var g) ? g.Viper ?? default : default;
    public BardGauge Bard => TryGet(JobGaugeKind.Bard, out var g) ? g.Bard ?? default : default;
    public MachinistGauge Machinist => TryGet(JobGaugeKind.Machinist, out var g) ? g.Machinist ?? default : default;
    public DancerGauge Dancer => TryGet(JobGaugeKind.Dancer, out var g) ? g.Dancer ?? default : default;
    public BlackMageGauge BlackMage => TryGet(JobGaugeKind.BlackMage, out var g) ? g.BlackMage ?? default : default;
    public SummonerGauge Summoner => TryGet(JobGaugeKind.Summoner, out var g) ? g.Summoner ?? default : default;
    public RedMageGauge RedMage => TryGet(JobGaugeKind.RedMage, out var g) ? g.RedMage ?? default : default;
    public WhiteMageGauge WhiteMage => TryGet(JobGaugeKind.WhiteMage, out var g) ? g.WhiteMage ?? default : default;
    public ScholarGauge Scholar => TryGet(JobGaugeKind.Scholar, out var g) ? g.Scholar ?? default : default;
    public AstrologianGauge Astrologian => TryGet(JobGaugeKind.Astrologian, out var g) ? g.Astrologian ?? default : default;
    public SageGauge Sage => TryGet(JobGaugeKind.Sage, out var g) ? g.Sage ?? default : default;
    public PictomancerGauge Pictomancer => TryGet(JobGaugeKind.Pictomancer, out var g) ? g.Pictomancer ?? default : default;
    public BeastmasterGauge Beastmaster => TryGet(JobGaugeKind.Beastmaster, out var g) ? g.Beastmaster ?? default : default;

    // 世界不模拟宠物（`IBuddyList` 是空表），所以这里如实报"没有"。
    public bool HasPet => false;
}
