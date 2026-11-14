using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士面板只控制起爆相关能力技；工具技和日常资源消耗继续运行。</summary>
internal static class MachinistSettings
{
    public const string Burst = "burst";

    public static readonly RotationUi Ui = new(
        Controls: [new(Burst, "ai.mch.burst", UiControlKind.Toggle, SettingValue.FromBool(true)) // 启用爆发
        {
            DescriptionKey = "ai.mch.burst_hint", // 暂缓野火、枪管加热和整备
        }],
        Settings: [],
        Hotkeys: [],
        Mutations: []);
}
