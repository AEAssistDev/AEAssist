using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.DarkKnight;

public sealed class P01_P1Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p1");

        plan.AllowBurstWindow("p1", 5000, 20000);
        plan.AllowBurstWindow("p1", 65000, 73000);
        plan.AllowBurstWindow("p1", 125000, 140000);

        plan.OnMechanic("p1_18808_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击（开场平A魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_18864_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 流体摆动（顺劈死刑开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18470_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 倾泻（高伤魔法AOE开弃明投暗自保）")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18808_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击（高伤平A魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_18809_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 攻击（手怪期平A开铁壁）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18809_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 攻击（手怪期平A开暗影墙）")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18870_1", TimelineAnchor.Impact, leadMs: 4500, windowMs: 2000)
            .Note("P1 万变水波（致命连击提前交雪仇）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18864_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 流体摆动（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_18809_3", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P1 攻击（高压平A交行尸走肉）")
            .UseCommand("mit.self.living_dead");
        plan.OnMechanic("p1_18864_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 流体摆动（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_18809_8", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_18471_1", TimelineAnchor.Impact, leadMs: 4000, windowMs: 2000)
            .Note("P1 排水（传毒前开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18470_2", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 倾泻（二次致命AOE交暗黑布道）")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18484_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P1 阿尔法之剑（麻将期开亲疏自行防击退）")
            .UseCommand("util.anti_kb")
            .Confirm("arms-length", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_19279_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 超级摧毁者冲击（麻将期魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p1_19279_4", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 超级摧毁者冲击（提前开铁壁覆盖双体落地）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18810_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P1 攻击（双体落地平A开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p1_18811_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P1 攻击（双体落地平A魔力充足时开启黑盾）")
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
