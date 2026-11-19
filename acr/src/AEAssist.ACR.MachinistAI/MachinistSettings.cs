using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士面板控制爆发能力技与自动群攻切换。</summary>
internal static class MachinistSettings
{
    public const string Burst = "burst";
    public const string Aoe = "aoe";

    public static readonly RotationUi Ui = new(
        Controls: [new(Burst, "ai.mch.burst", UiControlKind.Toggle, SettingValue.FromBool(true)) // 启用爆发
        {
            DescriptionKey = "ai.mch.burst_hint", // 暂缓野火、枪管加热和整备
        }, new(Aoe, "ai.mch.aoe", UiControlKind.Toggle, SettingValue.FromBool(true)) // 启用群攻
        {
            DescriptionKey = "ai.mch.aoe_hint", // 命中至少三个目标时自动使用群攻战技
        }],
        Settings: [],
        Hotkeys: [],
        Mutations: []);
}
