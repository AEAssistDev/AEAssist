using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Tea.DarkKnight;

public sealed class P04_P4Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.HoldBurstWindow("p4", 8833, 68430);
        plan.AllowBurstWindow("p4", 68430, 83430);

        plan.OnMechanic("p4_19080_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 结晶破碎（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_18531_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 誓约神判（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_19072_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 神罚射线（魔法死刑开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_19072_1", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("P4 神罚射线（魔力充足时叠加黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_19074_1", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("P4 圣炎（提前开铁壁覆盖后续平A）")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_19074_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 圣炎（魔法死刑叠加弃明投暗）")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_18517_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 激光战轮（断绝击退前开亲疏自行）")
            .UseCommand("util.anti_kb");
        plan.OnMechanic("p4_18506_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 超级跳跃（上天阶段开暗影墙）")
            .UseCommand("mit.self.shadow_wall");
        plan.OnMechanic("p4_18535_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 罪恶感（魔力充足时开启黑盾）")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_19025_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 净化射线（断绝结束魔法AOE交暗黑布道）")
            .UseCommand("mit.party.dark_missionary");
        plan.OnMechanic("p4_18812_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("P4 攻击（平A开奉献）")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_19075_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("P4 百万神圣（连续致命AOE交雪仇覆盖两波）")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_18812_6", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("P4 攻击（魔力充足时开启黑盾）")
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
