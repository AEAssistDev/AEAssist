using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.DarkKnight;

public sealed class P03_P2Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p2");

        plan.AllowBurstWindow("p2", 46417, 61417);
        plan.AllowBurstWindow("p2", 106417, 114417);
        plan.AllowBurstWindow("p2", 166417, 168746);

        plan.OnMechanic("p2_49740_1", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("终末双腕 (死刑/物理) · 奉献")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49740_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("终末双腕 (死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p2_47804_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("遗弃末世 (全屏AOE/魔法) · 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_49746_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p2_47809_1", TimelineAnchor.Impact, leadMs: 6000, windowMs: 2000)
            .Note("咏唱危机·散碎 (死刑/魔法) · 铁壁覆盖散碎与波动")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47810_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("咏唱危机·波动 (死刑/魔法) · 暗影墙")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47808_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("咏唱危机·驱动 (全屏AOE/魔法) · 暗黑布道兼顾后续过去终结")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_47831_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("过去终结 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p2_47810_4", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("咏唱危机·波动 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p2_47809_5", TimelineAnchor.Impact, leadMs: 4500, windowMs: 2000)
            .Note("咏唱危机·散碎 (死刑/魔法) · 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47810_5", TimelineAnchor.Impact, leadMs: 1500, windowMs: 2000)
            .Note("咏唱危机·波动 (死刑/魔法) · 奉献")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_47809_6", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("咏唱危机·散碎 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p2_47806_7", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("光之波动 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p2_47805_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("制裁之光 (全屏AOE/魔法) · 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p2_49746_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 6500, windowMs: 2000)
            .Note("破坏之翼 (死刑/魔法) · 奉献兼顾终末双腕")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_49740_2", TimelineAnchor.Impact, leadMs: 5500, windowMs: 2000)
            .Note("终末双腕 (死刑/物理) · 铁壁覆盖破坏之翼与终末双腕")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("破坏之翼 (死刑/魔法) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p2_47823_1", TimelineAnchor.Impact, leadMs: 500, windowMs: 2000)
            .Note("破坏之翼 (死刑/魔法) · 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
    }

    private static bool TryBlackestNight(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.Player.CurrentMp < 3000 || !FrameQuery.ActionReady(in frame, TbnKey))
            return false;

        ctx.InvokeCommand("mit.self.blackest_night");
        return true;
    }
}
