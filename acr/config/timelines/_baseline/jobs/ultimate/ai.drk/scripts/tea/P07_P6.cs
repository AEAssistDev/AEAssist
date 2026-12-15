using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.DarkKnight;

public sealed class P07_P6Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p6");

        plan.HoldBurstWindow("p6", 6670, 77913);
        plan.AllowBurstWindow("p6", 77913, 92913);
        plan.AllowBurstWindow("p6", 134579, 142579);
        plan.AllowBurstWindow("p6", 197913, 212913);
        plan.AllowBurstWindow("p6", 317913, 332913);
        plan.AllowBurstWindow("p6", 374579, 382579);

        plan.OnMechanic("p6_19083_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P6 攻击（开场平A开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_19083_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 攻击（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p6_19083_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 攻击（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p6_18530_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P6 未来观测α 连带神判（上天高伤魔法AOE交暗黑布道）")
            .UseCommand("mit.party.dark_missionary");
        plan.OnMechanic("p6_18528_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 未来观测α 污名神判（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p6_18579_1", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("P6 加重诛罚（第1次双T魔法死刑提前开弃明投暗）")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_18577_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P6 诛罚（第1次死刑后段开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_18577_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P6 诛罚（魔力充足时叠加黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p6_19083_5", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 攻击（死刑后平A开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_18530_2", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P6 未来观测β 连带神判（高伤魔法AOE交暗黑布道）")
            .UseCommand("mit.party.dark_missionary");
        plan.OnMechanic("p6_18579_2", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("P6 加重诛罚（第2次死刑开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_18579_2", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P6 加重诛罚（魔力充足时叠加黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p6_18577_2", TimelineAnchor.Impact, leadMs: 7000, windowMs: 2000)
            .Note("P6 诛罚（第2次死刑提前开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_18577_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 诛罚（魔法死刑叠加弃明投暗）")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_19083_8", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 攻击（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p6_18580_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 株连（第1次大AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_18579_3", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 加重诛罚（第3次死刑开暗影墙）")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_18579_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 加重诛罚（魔力充足时叠加黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p6_18577_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 诛罚（第3次死刑交行尸走肉）")
            .UseCommand("mit.self.living_dead");
        plan.OnMechanic("p6_18580_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P6 株连（第2次大AOE交暗黑布道）")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p6_19083_10", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P6 攻击（死刑后平A魔力充足时开启黑盾）")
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
