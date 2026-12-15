using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.DarkKnight;

public sealed class P01_P1Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 135645);

        plan.OnMechanic("p1_9896_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 垂直下落（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_9900_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球（致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 死刑（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_9901_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 液体地狱（引导期间开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9903_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P1 魔力爆散（魔法分摊/自保开弃明投暗）")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9901_2", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("P1 液体地狱（提前开铁壁覆盖后续死刑）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 死刑（换T前魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_9901_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 液体地狱（魔力充足时开黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_9901_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 液体地狱（开暗影墙覆盖后续火球与死刑）")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9900_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 火球（致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 死刑（致命死刑交奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_9897_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 死刑（致命死刑叠加黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_9896_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 垂直下落（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_9897_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 死刑（拖延击杀时魔力充足开启黑盾）")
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
