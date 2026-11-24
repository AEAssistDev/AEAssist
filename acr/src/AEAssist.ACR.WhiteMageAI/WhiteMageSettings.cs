using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>在循环面板保留治疗、驱散和输出的独立控制权。</summary>
internal static class WhiteMageSettings
{
    public const string Heal = "heal";
    public const string Esuna = "esuna";
    public const string Burst = "burst";
    public const string Aoe = "aoe";

    public static readonly RotationUi Ui = new(
        Controls:
        [
            new(Heal, "ai.whm.heal", UiControlKind.Toggle, SettingValue.FromBool(true)), // 自动治疗与减伤
            new(Esuna, "ai.whm.esuna", UiControlKind.Toggle, SettingValue.FromBool(true)), // 自动康复
            new(Burst, "ai.whm.burst", UiControlKind.Toggle, SettingValue.FromBool(true)), // 自动神速咏唱
            new(Aoe, "ai.whm.aoe", UiControlKind.Toggle, SettingValue.FromBool(true)) // 自动选择AoE填充
        ],
        Settings: [],
        Hotkeys: [],
        Mutations: []);
}
