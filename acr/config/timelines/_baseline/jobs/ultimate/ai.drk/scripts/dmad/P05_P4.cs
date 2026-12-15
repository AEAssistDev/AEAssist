using AEAssist4.CombatRoutine.Contracts;

namespace TimelineScripts.Dmad.DarkKnight;

public sealed class P05_P4Script : ITimelineJobScript
{
    private static readonly ActionCatalogKey TbnKey = new("the-blackest-night");

    public void Configure(ITimelineJobPlan plan)
    {
        plan.Phases("p4");

        plan.AllowBurstWindow("p4", 73898, 88898);
        plan.AllowBurstWindow("p4", 133898, 141898);
        plan.AllowBurstWindow("p4", 193898, 208898);
        plan.AllowBurstWindow("p4", 253898, 261898);

        plan.OnMechanic("p4_49744_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_47858_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("双Boss全屏AOE (魔法) · 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49744_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p4_47884_1", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("死刑1 (魔法) · 奉献")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47884_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("死刑1 (魔法) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_47884_2", TimelineAnchor.Impact, leadMs: 3500, windowMs: 2000)
            .Note("死刑2 (魔法) · 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47884_2", TimelineAnchor.Impact, leadMs: 1000, windowMs: 2000)
            .Note("死刑2 (魔法) · 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47861_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("强化死刑 (魔法) · 暗影墙")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47861_1", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("强化死刑 (魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p4_49746_9", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_47864_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("多段AOE (魔法) · 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47884_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("死刑3 (魔法) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_47884_3", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("死刑3 (魔法) · 行尸走肉")
            .UseCommand("mit.self.living_dead");
        plan.OnMechanic("p4_47884_4", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("死刑4 (魔法) · 奉献")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_49744_10", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_47850_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("双Boss全屏大AOE (魔法) · 暗黑布道")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_49746_15", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p4_47884_7", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("死刑7 (魔法) · 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47884_7", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("死刑7 (魔法) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_47884_8", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("死刑8 (魔法) · 铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47868_2", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("多段AOE (魔法) · 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_47884_9", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("死刑9 (魔法) · 奉献")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47884_9", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("死刑9 (魔法) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_47884_10", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("死刑10 (魔法) · 暗影墙")
            .UseCommand("mit.self.shadow_wall")
            .Confirm("shadow-wall", timeoutMs: 4000, phaseBound: true);

        plan.OnMechanic("p4_49744_17", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("攻击 (平A死刑/物理) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p4_47868_5", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("强化魔法死刑 (魔法) · 弃明投暗")
            .UseCommand("mit.self.dark_mind")
            .Confirm("dark-mind", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47868_5", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("强化魔法死刑 (魔法) · 至黑之夜")
            .Poll(TryBlackestNight);

        plan.OnMechanic("p4_47856_1", TimelineAnchor.Impact, leadMs: 9000, windowMs: 2000)
            .Note("终盘连击死刑 (魔法) · 提前开启铁壁")
            .UseCommand("mit.self.rampart")
            .Confirm("rampart", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47856_1", TimelineAnchor.Impact, leadMs: 6000, windowMs: 2000)
            .Note("终盘连击死刑 (魔法) · 奉献")
            .UseCommand("mit.self.oblation")
            .Confirm("oblation", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47875_1", TimelineAnchor.Impact, leadMs: 3000, windowMs: 2000)
            .Note("终盘全屏AOE (魔法) · 雪仇")
            .UseCommand("mit.party.reprisal")
            .Confirm("reprisal", timeoutMs: 4000, phaseBound: true);
        plan.OnMechanic("p4_47856_2", TimelineAnchor.Impact, leadMs: 2000, windowMs: 2000)
            .Note("终盘连击死刑2 (魔法) · 至黑之夜")
            .Poll(TryBlackestNight);
        plan.OnMechanic("p4_47856_3", TimelineAnchor.Impact, leadMs: 2500, windowMs: 2000)
            .Note("终盘连击全屏AOE (魔法) · 暗黑布道兼顾后续AOE")
            .UseCommand("mit.party.dark_missionary")
            .Confirm("dark-missionary", timeoutMs: 4000, phaseBound: true);
    }

    private static bool TryBlackestNight(in CombatFrame frame, ITimelineJobContext ctx)
    {
        if (frame.Player.CurrentMp < 3000 || !FrameQuery.ActionReady(in frame, TbnKey))
            return false;

        ctx.InvokeCommand("mit.self.blackest_night");
        return true;
    }
}
