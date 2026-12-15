using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ex75.Scholar;

public sealed class P01_P1Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey ExcogitationKey = new("excogitation");
    private static readonly ActionCatalogKey SacredSoilKey = new("sacred-soil");
    private static readonly ActionCatalogKey SummonSeraphKey = new("summon-seraph");
    private static readonly ActionCatalogKey SeraphismKey = new("seraphism");
    private static readonly ActionCatalogKey FeyIlluminationKey = new("fey-illumination");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 125000, 140000);

        plan.OnMechanic("p1_49937_1", TimelineAnchor.Impact, leadMs: 760, windowMs: 2000)
            .Note("攻击 · 开场高伤换T死刑（4段），视资源挂深谋远虑之策兜底")
            .Run(TryExcogitation);
        plan.OnMechanic("p1_49937_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 · 换T死刑，生命回生法抬高最大HP并强化受疗")
            .UseCommand("mit.ally.protraction")
            .Confirm("protraction", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49984_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("回归重波动 · 致命魔法全屏AOE，视豆子余量放野战治疗阵-10%减伤并覆HoT")
            .Run(TrySacredSoil);
        plan.OnMechanic("p1_50042_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("核心熔毁 · 高压魔法8段连续分摊，召唤炽天铺双层慰藉盾")
            .Run(TrySeraph);
        plan.OnMechanic("p1_50006_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("爆炸 · 魔法多段AOE（3段），视豆子余量放野战治疗阵-10%减伤并覆HoT")
            .Run(TrySacredSoil);
        plan.OnMechanic("p1_50007_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("强爆炸 · 高压魔法死刑，视资源挂深谋远虑之策兜底")
            .Run(TryExcogitation);
        plan.OnMechanic("p1_50007_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("强爆炸 · 高压魔法死刑，生命回生法抬高最大HP并强化受疗")
            .UseCommand("mit.ally.protraction")
            .Confirm("protraction", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50035_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("集束波动 · 高压魔法全屏AOE（2段），炽天附体瞬发群盾与20s持续HoT")
            .Run(TrySeraphism);
        plan.OnMechanic("p1_50044_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("深度冻结 · 致命魔法全屏AOE（2段），视豆子余量放野战治疗阵-10%减伤并覆HoT")
            .Run(TrySacredSoil);
        plan.OnMechanic("p1_50049_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("流星雨 · 致命魔法全屏AOE，异想的幻光-5%魔伤并+10%群疗")
            .Run(TryFeyIllumination);
        plan.OnMechanic("p1_49937_8", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("攻击 · 魔法死刑（2段），视资源挂深谋远虑之策兜底")
            .Run(TryExcogitation);
    }

    private static void TryExcogitation(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { Aetherflow: > 0 } && IsActionReady(in frame, ExcogitationKey))
            ctx.InvokeCommand("mit.ally.excogitation");
    }

    private static void TrySacredSoil(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { Aetherflow: > 0 } && IsActionReady(in frame, SacredSoilKey))
            ctx.InvokeCommand("mit.party.sacred_soil");
    }

    private static void TrySeraph(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { HasPet: true } && IsActionReady(in frame, SummonSeraphKey))
            ctx.InvokeCommand("mit.party.seraph");
    }

    private static void TrySeraphism(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { HasPet: true } && IsActionReady(in frame, SeraphismKey))
            ctx.InvokeCommand("mit.party.seraphism");
    }

    private static void TryFeyIllumination(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.JobGauge?.Scholar is { HasPet: true } && IsActionReady(in frame, FeyIlluminationKey))
            ctx.InvokeCommand("mit.party.fey_illumination");
    }

    private static bool IsActionReady(in CombatFrame frame, ActionCatalogKey key) =>
        FrameQuery.Action(in frame, key) is { Availability: Availability.Available, IsUnlocked: true, ResolvedId: > 0, IsUsable: true } state
        && (state.CooldownRemainingMs ?? 0) <= 0;
}
