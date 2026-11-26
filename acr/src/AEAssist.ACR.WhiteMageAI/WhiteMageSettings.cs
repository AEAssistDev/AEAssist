using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>在循环面板保留治疗、驱散和输出的独立控制权。</summary>
internal static class WhiteMageSettings
{
    public const string Heal = "heal";
    public const string Esuna = "esuna";

    public static readonly RotationUi Ui = new(
        Controls:
        [
            new(Heal, "ai.whm.heal", UiControlKind.Toggle, SettingValue.FromBool(true)), // 自动治疗
            new(Esuna, "ai.whm.esuna", UiControlKind.Toggle, SettingValue.FromBool(true)) // 自动康复
        ],
        Settings: [],
        Hotkeys: [],
        Mutations: []);
}
