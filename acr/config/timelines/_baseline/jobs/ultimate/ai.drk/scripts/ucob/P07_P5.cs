using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Ucob.DarkKnight;

public sealed class P07_P5Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p5");

        plan.AllowBurstWindow("p5", 10606, 18606);
        plan.AllowBurstWindow("p5", 70606, 85606);
        plan.AllowBurstWindow("p5", 130606, 138606);
        plan.AllowBurstWindow("p5", 190606, 205606);
        plan.AllowBurstWindow("p5", 250606, 258606);

        plan.OnMechanic("p5_9964_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第1次无尽顿悟（致命AOE交暗黑布道）")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9962_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 第1次死亡轮回（五连死刑开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9962_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 第1次死亡轮回（魔力充足时叠加黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p5_9963_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 第1次死亡轮回·后段（开行尸走肉）")
            .UseCommand("mit.self.living_dead");
        plan.OnMechanic("p5_9962_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 第2次死亡轮回（魔法死刑开弃明投暗）")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9962_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 第2次死亡轮回（魔力充足时叠加黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p5_9963_2", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("P5 第2次死亡轮回·后段（提前开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9963_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 第2次死亡轮回·后段（叠加暗影墙）")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9964_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第2次无尽顿悟（致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9962_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 第3次死亡轮回（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p5_9963_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 第3次死亡轮回·后段（开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9964_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P5 第4次无尽顿悟（致命AOE交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9962_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P5 第4次死亡轮回（魔法死刑开弃明投暗）")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p5_9963_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P5 第4次死亡轮回·后段（魔力充足时开启黑盾）")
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
