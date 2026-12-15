using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.DarkKnight;

public sealed class P01_P1Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 140000);
        plan.AllowBurstWindow("p1", 185000, 193000);

        plan.OnMechanic("p1_50179_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("恶狠狠毁荡 (死刑/魔法) · 奉献")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50179_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("恶狠狠毁荡 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p1_50401_1", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("恶狠狠毁荡 (死刑/魔法) · 铁壁覆盖顺劈与死刑")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50401_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("恶狠狠毁荡 (死刑/魔法) · 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_49746_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p1_47786_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("爆炸 (多段/魔法) · 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_50722_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("制裁之光 (全屏AOE/魔法) · 暗黑布道")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_49739_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("超驱动 (死刑/魔法) · 暗影墙")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49739_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("超驱动 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p1_50179_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("恶狠狠毁荡 (死刑/魔法) · 奉献")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50179_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("恶狠狠毁荡 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p1_50401_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("恶狠狠毁荡 (死刑/魔法) · 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_50401_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("恶狠狠毁荡 (死刑/魔法) · 行尸走肉")
            .UseCommand("mit.self.living_dead");

        plan.OnMechanic("p1_50722_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("制裁之光 (全屏AOE/魔法) · 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p1_49739_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("超驱动 (死刑/魔法) · 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_49739_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("超驱动 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p1_49746_16", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);
    }

    private static bool TryBlackestNight(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.Player.CurrentMp < 3000 || !FrameQuery.ActionReady(in frame, TbnKey))
            return false;

        ctx.InvokeCommand("mit.self.blackest_night");
        return true;
    }
}
